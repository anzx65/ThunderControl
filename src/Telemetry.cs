using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ThunderControl
{
    public sealed class TelemetrySnapshot
    {
        public int CpuTempC;
        public int GpuTempC;
        public int SysTempC;
        public int CpuFanRpm;
        public int GpuFanRpm;
        public int SysFanRpm;
        public double CpuUsagePct;
        public double RamUsagePct;
        public double RamUsedGb;
        public double RamTotalGb;
        public bool NvmlAvailable;
        public double GpuUsagePct;
        public double GpuVramUsedMb;
        public double GpuVramTotalMb;
        public double GpuPowerWatts;
        public int GpuClockMhz;
        public string GpuName = "";
        public bool OnAcPower;
        public int BatteryPercent;
        public bool HasBattery;
        public string ActivePowerPlanName = "";
    }

    /// <summary>
    /// Ultra-lightweight, zero-sleep telemetry collector:
    /// - CPU% via Win32 GetSystemTimes (no PerformanceCounter / no Thread.Sleep)
    /// - RAM% via GlobalMemoryStatusEx
    /// - GPU via System32\nvml.dll (fixes official app's broken hardcoded NVSMI path!)
    /// </summary>
    public sealed class TelemetryCollector : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME { public uint Low; public uint High; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        // Dynamic NVML loading so missing/AMD GPUs never throw DllNotFoundException
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlUtilization { public uint gpu; public uint memory; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlMemory { public ulong total; public ulong free; public ulong used; }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DInit();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DShutdown();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DGetHandle(uint index, out IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DGetName(IntPtr device, byte[] name, uint len);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DGetTemp(IntPtr device, int sensor, out uint temp);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DGetUtil(IntPtr device, out NvmlUtilization util);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DGetMem(IntPtr device, out NvmlMemory mem);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DGetPower(IntPtr device, out uint mw);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DGetClock(IntPtr device, int type, out uint mhz);

        private ulong _prevIdle, _prevKernel, _prevUser;
        private bool _hasPrevCpu;

        private IntPtr _nvmlHandle;
        private IntPtr _gpuDevice;
        private bool _nvmlReady;
        private DShutdown _nvmlShutdown;
        private DGetTemp _nvmlTemp;
        private DGetUtil _nvmlUtil;
        private DGetMem _nvmlMem;
        private DGetPower _nvmlPower;
        private DGetClock _nvmlClock;
        public string GpuName { get; private set; }

        public TelemetryCollector()
        {
            GpuName = "";
            InitCpuBaseline();
            TryInitNvml();
        }

        private static ulong ToU64(FILETIME ft)
        {
            return ((ulong)ft.High << 32) | ft.Low;
        }

        private void InitCpuBaseline()
        {
            FILETIME idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                _prevIdle = ToU64(idle);
                _prevKernel = ToU64(kernel);
                _prevUser = ToU64(user);
                _hasPrevCpu = true;
            }
        }

        private T LoadFn<T>(string name) where T : class
        {
            IntPtr p = GetProcAddress(_nvmlHandle, name);
            if (p == IntPtr.Zero) return null;
            return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        private void TryInitNvml()
        {
            try
            {
                string[] paths =
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvml.dll"),
                    @"C:\Program Files\NVIDIA Corporation\NVSMI\nvml.dll"
                };
                foreach (var p in paths)
                {
                    if (File.Exists(p))
                    {
                        _nvmlHandle = LoadLibrary(p);
                        if (_nvmlHandle != IntPtr.Zero) break;
                    }
                }
                if (_nvmlHandle == IntPtr.Zero) return;

                var init = LoadFn<DInit>("nvmlInit_v2") ?? LoadFn<DInit>("nvmlInit");
                _nvmlShutdown = LoadFn<DShutdown>("nvmlShutdown");
                var getHandle = LoadFn<DGetHandle>("nvmlDeviceGetHandleByIndex_v2") ?? LoadFn<DGetHandle>("nvmlDeviceGetHandleByIndex");
                var getName = LoadFn<DGetName>("nvmlDeviceGetName");
                _nvmlTemp = LoadFn<DGetTemp>("nvmlDeviceGetTemperature");
                _nvmlUtil = LoadFn<DGetUtil>("nvmlDeviceGetUtilizationRates");
                _nvmlMem = LoadFn<DGetMem>("nvmlDeviceGetMemoryInfo");
                _nvmlPower = LoadFn<DGetPower>("nvmlDeviceGetPowerUsage");
                _nvmlClock = LoadFn<DGetClock>("nvmlDeviceGetClockInfo");

                if (init == null || getHandle == null || init() != 0) return;
                if (getHandle(0, out _gpuDevice) != 0 || _gpuDevice == IntPtr.Zero) return;

                if (getName != null)
                {
                    var nameBuf = new byte[96];
                    if (getName(_gpuDevice, nameBuf, (uint)nameBuf.Length) == 0)
                        GpuName = System.Text.Encoding.UTF8.GetString(nameBuf).TrimEnd('\0');
                }
                _nvmlReady = true;
            }
            catch
            {
                _nvmlReady = false;
            }
        }

        public double SampleCpuUsage()
        {
            FILETIME idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user)) return 0;
            ulong i = ToU64(idle), k = ToU64(kernel), u = ToU64(user);
            if (!_hasPrevCpu)
            {
                _prevIdle = i; _prevKernel = k; _prevUser = u;
                _hasPrevCpu = true;
                return 0;
            }
            ulong di = i - _prevIdle;
            ulong dt = (k - _prevKernel) + (u - _prevUser);
            _prevIdle = i; _prevKernel = k; _prevUser = u;
            if (dt == 0) return 0;
            double pct = (1.0 - (double)di / dt) * 100.0;
            if (pct < 0) pct = 0;
            if (pct > 100) pct = 100;
            return pct;
        }

        public TelemetrySnapshot Sample(WmiHardware wmi)
        {
            var s = new TelemetrySnapshot();
            s.CpuUsagePct = SampleCpuUsage();

            var mem = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(mem) && mem.ullTotalPhys > 0)
            {
                s.RamTotalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                s.RamUsedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
                s.RamUsagePct = mem.dwMemoryLoad;
            }

            // Battery & AC line status (zero-cost WinForms SystemInformation)
            var ps = System.Windows.Forms.SystemInformation.PowerStatus;
            s.OnAcPower = (ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online);
            s.HasBattery = (ps.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.NoSystemBattery);
            s.BatteryPercent = (int)Math.Round(Math.Max(0f, Math.Min(1f, ps.BatteryLifePercent)) * 100f);

            // Active Windows power scheme name
            Guid active = PowerManager.GetActiveSchemeGuid();
            s.ActivePowerPlanName = active != Guid.Empty ? PowerManager.ReadSchemeName(active) : "未知";

            // WMI temperatures + Fan RPM (0xFA00/0x0200 + 0x0207)
            if (wmi != null && wmi.IsConnected)
            {
                int ct, gt, cr, gr, st, sr;
                if (wmi.ReadThermal(out ct, out gt, out cr, out gr, out st, out sr))
                {
                    s.CpuTempC = ct;
                    s.GpuTempC = gt;
                    s.CpuFanRpm = cr;
                    s.GpuFanRpm = gr;
                    s.SysTempC = st;
                    s.SysFanRpm = sr;
                }
            }

            // Optional NVML GPU telemetry
            if (_nvmlReady)
            {
                s.NvmlAvailable = true;
                s.GpuName = GpuName;
                try
                {
                    uint t;
                    if (_nvmlTemp != null && _nvmlTemp(_gpuDevice, 0, out t) == 0 && t > 0 && t < 130)
                        if (s.GpuTempC == 0) s.GpuTempC = (int)t;

                    NvmlUtilization util;
                    if (_nvmlUtil != null && _nvmlUtil(_gpuDevice, out util) == 0)
                        s.GpuUsagePct = util.gpu;

                    NvmlMemory m;
                    if (_nvmlMem != null && _nvmlMem(_gpuDevice, out m) == 0 && m.total > 0)
                    {
                        s.GpuVramUsedMb = m.used / (1024.0 * 1024.0);
                        s.GpuVramTotalMb = m.total / (1024.0 * 1024.0);
                    }

                    uint mw;
                    if (_nvmlPower != null && _nvmlPower(_gpuDevice, out mw) == 0)
                        s.GpuPowerWatts = mw / 1000.0;

                    uint mhz;
                    if (_nvmlClock != null && _nvmlClock(_gpuDevice, 0, out mhz) == 0)
                        s.GpuClockMhz = (int)mhz;
                }
                catch { }
            }

            return s;
        }

        public void Dispose()
        {
            if (_nvmlReady && _nvmlShutdown != null)
            {
                try { _nvmlShutdown(); } catch { }
            }
            if (_nvmlHandle != IntPtr.Zero)
            {
                try { FreeLibrary(_nvmlHandle); } catch { }
                _nvmlHandle = IntPtr.Zero;
            }
            _nvmlReady = false;
        }
    }
}
