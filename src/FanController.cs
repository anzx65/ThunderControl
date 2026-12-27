using System;

namespace ThunderControl
{
    /// <summary>
    /// Smooth 8-point fan curve engine with hysteresis and EC-friendly write throttling:
    /// - Only writes 0xFB00/0x0205 when duty cycle changes, plus 300s keep-alive
    ///   (prevents starving EC hotkey tasks — real-hardware fix learned from huangzhuoyue/LeishenCC)
    /// - Uses 255 for SYS fan when machine has only 2 fans
    /// - 20-minute safety timeout on 100% Max Boost
    /// - Auto handback to BIOS after 5 consecutive SMI write failures
    /// </summary>
    public sealed class FanController
    {
        private const int KeepAliveSeconds = 300;
        private const int BoostMaxMinutes = 20;
        private const int MaxConsecutiveFailures = 5;

        private int _sentCpu = -1;
        private int _sentGpu = -1;
        private int _sentSys = -1;
        private DateTime _sentAt = DateTime.MinValue;
        private int _lastCpuTemp;
        private int _lastGpuTemp;
        private int _lastSysTemp;
        private bool _manualOpen;
        private bool _maxBoostActive;
        private bool _boostOpenedManual;
        private DateTime _boostStart;
        private int _failCount;

        public int TargetCpuPercent { get; private set; }
        public int TargetGpuPercent { get; private set; }
        public int TargetSysPercent { get; private set; }
        public bool IsMaxBoostActive { get { return _maxBoostActive; } }
        public event Action<string> StatusMessage;

        private void Notify(string msg)
        {
            var h = StatusMessage;
            if (h != null) h(msg);
        }

        public void SetMaxBoost(bool enabled, WmiHardware wmi)
        {
            if (enabled)
            {
                _boostOpenedManual = !_manualOpen;
                _maxBoostActive = true;
                _boostStart = DateTime.Now;
                int sysVal = (wmi != null && wmi.Capabilities.Support3Fan) ? 100 : 255;
                TargetCpuPercent = 100;
                TargetGpuPercent = 100;
                TargetSysPercent = sysVal == 255 ? 0 : 100;
                if (wmi != null && wmi.IsConnected)
                {
                    if (!_manualOpen)
                    {
                        wmi.SetFanControlStatus(true);
                        _manualOpen = true;
                    }
                    if (wmi.SetFanSpeed(100, 100, sysVal))
                    {
                        _sentCpu = 100; _sentGpu = 100; _sentSys = sysVal;
                        _sentAt = DateTime.Now;
                    }
                }
                Notify("强冷模式已开启（20 分钟安全上限）");
            }
            else
            {
                _maxBoostActive = false;
                InvalidateDelivery();
                if (_boostOpenedManual)
                {
                    _boostOpenedManual = false;
                    HandBackToEc(wmi);
                }
                Notify("强冷模式已退出");
            }
        }

        public void InvalidateDelivery()
        {
            _sentCpu = -1;
            _sentGpu = -1;
            _sentSys = -1;
            _sentAt = DateTime.MinValue;
            _failCount = 0;
        }

        public void Reset()
        {
            InvalidateDelivery();
        }

        public void HandBackToEc(WmiHardware wmi)
        {
            _maxBoostActive = false;
            _boostOpenedManual = false;
            InvalidateDelivery();
            if (_manualOpen && wmi != null && wmi.IsConnected)
            {
                wmi.SetFanControlStatus(false);
            }
            _manualOpen = false;
            TargetCpuPercent = 0;
            TargetGpuPercent = 0;
            TargetSysPercent = 0;
        }

        public void ApplyTick(AppConfig cfg, WmiHardware wmi, int cpuTemp, int gpuTemp, int sysTemp)
        {
            if (cfg == null) return;

            if (_maxBoostActive)
            {
                if ((DateTime.Now - _boostStart).TotalMinutes >= BoostMaxMinutes)
                {
                    SetMaxBoost(false, wmi);
                    Notify("强冷已达 20 分钟安全上限，已自动退出");
                }
                return;
            }

            if (!cfg.CustomFanEnabled)
            {
                if (_manualOpen) HandBackToEc(wmi);
                TargetCpuPercent = 0;
                TargetGpuPercent = 0;
                TargetSysPercent = 0;
                return;
            }

            bool has3Fan = (wmi != null && wmi.Capabilities.Support3Fan);
            int cpuTarget, gpuTarget, sysTarget;
            if (cfg.FixedFanMode)
            {
                cpuTarget = cfg.FixedCpuFanSpeed;
                gpuTarget = cfg.FixedGpuFanSpeed;
                sysTarget = has3Fan ? cfg.FixedSysFanSpeed : 255;
            }
            else
            {
                var curve = cfg.FanCurve;
                cpuTarget = EvaluateWithHysteresis(cpuTemp, ref _lastCpuTemp, curve.Temperatures, curve.CpuSpeeds, cfg.FanHysteresisC);
                gpuTarget = EvaluateWithHysteresis(gpuTemp, ref _lastGpuTemp, curve.Temperatures, curve.GpuSpeeds, cfg.FanHysteresisC);
                sysTarget = has3Fan
                    ? EvaluateWithHysteresis(sysTemp, ref _lastSysTemp, curve.Temperatures, curve.SysSpeeds, cfg.FanHysteresisC)
                    : 255;
            }

            TargetCpuPercent = cpuTarget;
            TargetGpuPercent = gpuTarget;
            TargetSysPercent = (sysTarget == 255) ? 0 : sysTarget;

            bool changed = (cpuTarget != _sentCpu || gpuTarget != _sentGpu || sysTarget != _sentSys);
            bool keepAliveDue = (DateTime.Now - _sentAt).TotalSeconds >= KeepAliveSeconds;
            if (!changed && !keepAliveDue) return;

            if (wmi != null && wmi.IsConnected)
            {
                if (!_manualOpen)
                {
                    if (!wmi.SetFanControlStatus(true))
                    {
                        _failCount++;
                        CheckFailLimit(cfg, wmi);
                        return;
                    }
                    _manualOpen = true;
                }

                if (wmi.SetFanSpeed(cpuTarget, gpuTarget, sysTarget))
                {
                    _sentCpu = cpuTarget;
                    _sentGpu = gpuTarget;
                    _sentSys = sysTarget;
                    _sentAt = DateTime.Now;
                    _failCount = 0;
                }
                else
                {
                    _failCount++;
                    CheckFailLimit(cfg, wmi);
                }
            }
            else
            {
                _sentCpu = cpuTarget;
                _sentGpu = gpuTarget;
                _sentSys = sysTarget;
                _sentAt = DateTime.Now;
            }
        }

        private void CheckFailLimit(AppConfig cfg, WmiHardware wmi)
        {
            if (_failCount < MaxConsecutiveFailures) return;
            cfg.CustomFanEnabled = false;
            cfg.Save();
            HandBackToEc(wmi);
            Notify("风扇连续 5 次下发失败，已自动交还 EC 控制");
        }

        private static int EvaluateWithHysteresis(int currentTemp, ref int latchedTemp, int[] temps, int[] speeds, int hyst)
        {
            if (currentTemp <= 0) currentTemp = 30;
            if (latchedTemp == 0 || currentTemp > latchedTemp || (latchedTemp - currentTemp) >= hyst)
            {
                latchedTemp = currentTemp;
            }
            return Interpolate(latchedTemp, temps, speeds);
        }

        public static int Interpolate(int temp, int[] temps, int[] speeds)
        {
            if (temps == null || speeds == null || temps.Length == 0 || speeds.Length == 0)
                return 40;
            if (temp <= temps[0]) return ClampPct(speeds[0]);
            int last = temps.Length - 1;
            if (temp >= temps[last]) return ClampPct(speeds[last]);

            for (int i = 0; i < last; i++)
            {
                if (temp >= temps[i] && temp <= temps[i + 1])
                {
                    int span = temps[i + 1] - temps[i];
                    if (span <= 0) return ClampPct(speeds[i + 1]);
                    double t = (double)(temp - temps[i]) / span;
                    return ClampPct((int)Math.Round(speeds[i] + (speeds[i + 1] - speeds[i]) * t));
                }
            }
            return ClampPct(speeds[last]);
        }

        private static int ClampPct(int v)
        {
            if (v < 0) return 0;
            if (v > 100) return 100;
            return v;
        }
    }
}
