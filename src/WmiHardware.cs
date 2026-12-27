using System;
using System.Management;
using System.Runtime.InteropServices;

namespace ThunderControl
{
    /// <summary>
    /// Exact 32-byte ACPI-WMI command structure matching Quanta/Leishen RW_GMWMI.BufferBytes (little-endian).
    /// Layout: a0(2) a1(2) a2(4) a3(4) a4(4) a5(4) a6(4) rev0(4) rev1(4)
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct SmiPacket
    {
        public ushort A0;   // 0xFA00 = Get, 0xFB00 = Set
        public ushort A1;   // Sub-command code
        public uint A2;
        public uint A3;
        public uint A4;
        public uint A5;
        public uint A6;
        public uint Rev0;
        public uint Rev1;

        public byte[] ToBytes()
        {
            var buf = new byte[32];
            Buffer.BlockCopy(BitConverter.GetBytes(A0), 0, buf, 0, 2);
            Buffer.BlockCopy(BitConverter.GetBytes(A1), 0, buf, 2, 2);
            Buffer.BlockCopy(BitConverter.GetBytes(A2), 0, buf, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(A3), 0, buf, 8, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(A4), 0, buf, 12, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(A5), 0, buf, 16, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(A6), 0, buf, 20, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(Rev0), 0, buf, 24, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(Rev1), 0, buf, 28, 4);
            return buf;
        }

        public static SmiPacket FromBytes(byte[] buf)
        {
            var p = new SmiPacket();
            if (buf == null || buf.Length < 32) return p;
            p.A0   = BitConverter.ToUInt16(buf, 0);
            p.A1   = BitConverter.ToUInt16(buf, 2);
            p.A2   = BitConverter.ToUInt32(buf, 4);
            p.A3   = BitConverter.ToUInt32(buf, 8);
            p.A4   = BitConverter.ToUInt32(buf, 12);
            p.A5   = BitConverter.ToUInt32(buf, 16);
            p.A6   = BitConverter.ToUInt32(buf, 20);
            p.Rev0 = BitConverter.ToUInt32(buf, 24);
            p.Rev1 = BitConverter.ToUInt32(buf, 28);
            return p;
        }

        public override string ToString()
        {
            return string.Format("a0=0x{0:X4} a1=0x{1:X4} | {2:X8} {3:X8} {4:X8} {5:X8} {6:X8}",
                A0, A1, A2, A3, A4, A5, A6);
        }
    }

    public sealed class HardwareCapabilities
    {
        public bool Connected;
        public string InstanceName = "";
        public bool SupportNewPowerMode;
        public bool SupportUserFan;
        public bool Support3Fan;
        public bool SupportHsr;
        public bool SupportDds;
        public bool SupportCamera;
        public uint RawSupportA0;
        public uint RawSupportA2;
        public bool LedKeyboardExist;
        public bool LedLogoExist;
        public bool LedTrunkExist;
        public bool LedSingleZone;
        public uint AdapterStatus;
        public bool IsTypeCAdapter;
        public int DisplayStatus;       // 1=Hybrid, 2=Discrete, 3=UMA
        public int InitDisplayStatus;   // Pending/boot mode reported in a4
        public int HdmiStatus;
        public int HsrStatus;
        public int FanControlStatus;
    }

    public sealed class WmiEventArgs : EventArgs
    {
        public byte[] EventBytes { get; private set; }
        public WmiEventArgs(byte[] bytes) { EventBytes = bytes; }
    }

    /// <summary>
    /// Thread-safe ACPI-WMI client for root\wmi:RW_GMWMI and GMC_WMIEvent.
    /// Incorporates real-hardware verification fixes from huangzhuoyue/LeishenCC:
    /// - Fresh SELECT BufferBytes readback after Put() to avoid stale WMI cache
    /// - Full CPU/GPU/SYS temperature AND Fan RPM readback (a4/a5/a3)
    /// - Accurate SKU {52, 53} 3-fan detection & SMI version >= 0x200 user-fan check
    /// - Proper Display/DDS modes (1=Hybrid, 2=Discrete, 3=UMA)
    /// - Proper GMC_WMIEvent EventDetail payload & single-field ClearEvent(2/3/4) ack
    /// </summary>
    public sealed class WmiHardware : IDisposable
    {
        private const string NamespacePath = @"root\wmi";
        private const string ClassName = "RW_GMWMI";
        private const string EventClassName = "GMC_WMIEvent";

        public const ushort CMD_GET = 0xFA00;
        public const ushort CMD_SET = 0xFB00;

        public const ushort SUB_LED         = 0x0100;
        public const ushort SUB_HW_INFO     = 0x0200; // GET: CPU/GPU temp + RPM, SET: WinKey (a6)
        public const ushort SUB_SUPPORT     = 0x0201; // GET: SMI version (a0) & SKU (a2)
        public const ushort SUB_HW_STATUS   = 0x0202; // GET: Adapter(a3)/HSR(a4)/Cam(a5)/DDS(a6)
        public const ushort SUB_DISPLAY     = 0x0203; // GET/SET: Display/DDS mode (1=Hybrid, 2=Discrete, 3=UMA)
        public const ushort SUB_HSR         = 0x0204; // GET/SET: HSR high refresh mode
        public const ushort SUB_FAN_SPEED   = 0x0205; // GET: default table, SET: CPU(a2)/GPU(a3)/SYS(a4)
        public const ushort SUB_FAN_STATUS  = 0x0206; // GET: status(a2) & TypeC(a4), SET: status(a2)
        public const ushort SUB_HW_INFO2    = 0x0207; // GET: SYS temp(a2) & SYS RPM(a3)
        public const ushort SUB_POWER_MODE  = 0x0300; // SET: 0=HighPerf, 1=Gaming, 2=Office
        public const ushort SUB_EVENT_CLEAR = 0x0400; // SET: single-field ack (a2/a3/a4 = 1u)

        private readonly object _lock = new object();
        private readonly uint[] _ledCache = new uint[16];
        private readonly bool[] _ledCacheValid = new bool[16];
        private ManagementScope _scope;
        private ManagementObject _instance;
        private ManagementEventWatcher _eventWatcher;
        private bool _disposed;

        public HardwareCapabilities Capabilities { get; private set; }
        public bool IsConnected { get { return Capabilities != null && Capabilities.Connected; } }
        public string LastError { get; private set; }

        public event Action<string> LogMessage;
        public event EventHandler<WmiEventArgs> HardwareEvent;

        public WmiHardware()
        {
            Capabilities = new HardwareCapabilities();
        }

        private void Log(string msg)
        {
            var h = LogMessage;
            if (h != null) h(msg);
        }

        public bool Connect()
        {
            lock (_lock)
            {
                DisconnectInternal();
                Capabilities = new HardwareCapabilities();
                LastError = null;
                try
                {
                    _scope = new ManagementScope(NamespacePath);
                    _scope.Options.EnablePrivileges = false;
                    _scope.Options.Timeout = TimeSpan.FromSeconds(2);
                    _scope.Connect();

                    using (var searcher = new ManagementObjectSearcher(_scope, new SelectQuery(ClassName)))
                    using (var col = searcher.Get())
                    {
                        searcher.Options.Timeout = TimeSpan.FromSeconds(2);
                        foreach (ManagementObject obj in col)
                        {
                            _instance = obj;
                            Capabilities.InstanceName = Convert.ToString(obj["InstanceName"] ?? ClassName);
                            Capabilities.Connected = true;
                            break;
                        }
                    }

                    if (!Capabilities.Connected)
                    {
                        LastError = "未找到 root\\wmi:RW_GMWMI 实例（可能不是广达/雷神模具或 WMI 未就绪）";
                        Log(LastError);
                        return false;
                    }

                    Log("已连接 WMI 实例: " + Capabilities.InstanceName);
                    ProbeCapabilitiesLocked();
                    return true;
                }
                catch (UnauthorizedAccessException)
                {
                    LastError = "WMI 访问被拒绝（请以管理员身份运行，或检查 WMI 接口权限）";
                    Log(LastError);
                    DisconnectInternal();
                    return false;
                }
                catch (Exception ex)
                {
                    LastError = "WMI 连接失败: " + ex.Message;
                    Log(LastError);
                    DisconnectInternal();
                    return false;
                }
            }
        }

        private void DisconnectInternal()
        {
            StopEventWatcher();
            if (_instance != null)
            {
                try { _instance.Dispose(); } catch { }
                _instance = null;
            }
            Array.Clear(_ledCacheValid, 0, _ledCacheValid.Length);
            _scope = null;
        }

        public void StartEventWatcher()
        {
            lock (_lock)
            {
                if (_eventWatcher != null || _scope == null || !IsConnected) return;
                try
                {
                    var q = new WqlEventQuery("SELECT * FROM " + EventClassName);
                    _eventWatcher = new ManagementEventWatcher(_scope, q);
                    _eventWatcher.EventArrived += OnEventArrived;
                    _eventWatcher.Start();
                    Log("已启动硬件事件监听: " + EventClassName);
                }
                catch (Exception ex)
                {
                    Log("硬件事件监听不可用: " + ex.Message);
                    _eventWatcher = null;
                }
            }
        }

        public void StopEventWatcher()
        {
            if (_eventWatcher != null)
            {
                try
                {
                    _eventWatcher.EventArrived -= OnEventArrived;
                    _eventWatcher.Stop();
                    _eventWatcher.Dispose();
                }
                catch { }
                _eventWatcher = null;
            }
        }

        private void OnEventArrived(object sender, EventArrivedEventArgs e)
        {
            try
            {
                byte[] bytes = null;
                // Primary property verified on ThundeRobot R16 / LeishenCC: EventDetail (byte[32])
                foreach (var propName in new[] { "EventDetail", "evBytes", "Data" })
                {
                    PropertyData prop;
                    try { prop = e.NewEvent.Properties[propName]; } catch { prop = null; }
                    if (prop != null && prop.Value is byte[])
                    {
                        bytes = (byte[])prop.Value;
                        break;
                    }
                }
                if (bytes != null)
                {
                    var h = HardwareEvent;
                    if (h != null) h(this, new WmiEventArgs(bytes));
                }
            }
            catch { }
        }

        private byte[] QueryBufferBytesLocked()
        {
            if (_scope == null) return null;
            using (var searcher = new ManagementObjectSearcher(_scope, new SelectQuery("SELECT BufferBytes FROM " + ClassName)))
            using (var col = searcher.Get())
            {
                foreach (ManagementObject o in col)
                {
                    using (o) return o["BufferBytes"] as byte[];
                }
            }
            return null;
        }

        private bool PerformSmiLocked(ref SmiPacket pkt, bool silent)
        {
            if (_instance == null) return false;
            try
            {
                byte[] outBuf = pkt.ToBytes();
                _instance.SetPropertyValue("BufferBytes", outBuf);
                _instance.Put();

                // Fresh query avoids stale cached BufferBytes on some AMI BIOS / WMI providers
                var inBuf = QueryBufferBytesLocked();
                if (inBuf == null || inBuf.Length < 32)
                    return false;

                if (!silent)
                {
                    Log(string.Format("SMI >> {0}", pkt));
                }

                pkt = SmiPacket.FromBytes(inBuf);
                if (!silent)
                {
                    Log(string.Format("SMI << {0}", pkt));
                }
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                if (!silent) Log("SMI 调用失败: " + ex.Message);
                return false;
            }
        }

        public bool PerformSmi(ref SmiPacket pkt, bool silent = false)
        {
            lock (_lock)
            {
                return PerformSmiLocked(ref pkt, silent);
            }
        }

        private void ProbeCapabilitiesLocked()
        {
            // 1. GetSupportStatus (0xFA00 / 0x0201): a0 = SMI version, a2 = SKU
            var p = new SmiPacket { A0 = CMD_GET, A1 = SUB_SUPPORT };
            if (PerformSmiLocked(ref p, false))
            {
                Capabilities.RawSupportA0 = p.A0;
                Capabilities.RawSupportA2 = p.A2;
                uint sku = p.A2 & 0xFF;
                Capabilities.SupportNewPowerMode = (p.A0 == 0x0106) || (p.A0 >= 0x0200);
                Capabilities.SupportUserFan = (p.A0 >= 0x0200) || (p.A0 == 0x0106);
                Capabilities.Support3Fan = (sku == 52 || sku == 53); // '4' or '5' (verified in LeishenCC)

                Capabilities.LedKeyboardExist = true;
                Capabilities.LedSingleZone = false;
                Capabilities.LedLogoExist = (sku != 56);
                Capabilities.LedTrunkExist = (sku != 56);
            }

            // 2. GetHardwareStatus (0xFA00 / 0x0202)
            p = new SmiPacket { A0 = CMD_GET, A1 = SUB_HW_STATUS };
            if (PerformSmiLocked(ref p, false))
            {
                Capabilities.AdapterStatus = p.A3;
                Capabilities.SupportHsr = (p.A4 == 2);
                Capabilities.SupportCamera = (p.A5 != 0);
                Capabilities.SupportDds = (p.A6 == 2);
            }

            // 3. GetDisplayStatus (0xFA00 / 0x0203): a2=cur (1=Hybrid, 2=Discrete, 3=UMA), a3=hdmi, a4=init
            p = new SmiPacket { A0 = CMD_GET, A1 = SUB_DISPLAY };
            if (PerformSmiLocked(ref p, true))
            {
                Capabilities.DisplayStatus = (int)p.A2;
                Capabilities.HdmiStatus = (int)p.A3;
                Capabilities.InitDisplayStatus = (int)p.A4;
            }

            // 4. GetHSRStatus (0xFA00 / 0x0204)
            p = new SmiPacket { A0 = CMD_GET, A1 = SUB_HSR };
            if (PerformSmiLocked(ref p, true))
            {
                Capabilities.HsrStatus = (int)p.A2;
            }

            // 5. FanControlStatus & Type-C adapter (0xFA00 / 0x0206)
            p = new SmiPacket { A0 = CMD_GET, A1 = SUB_FAN_STATUS };
            if (PerformSmiLocked(ref p, true))
            {
                Capabilities.FanControlStatus = (int)(p.A2 & 0xFF);
                Capabilities.IsTypeCAdapter = (p.A4 == 1);
            }

            Log(string.Format("能力探测: SMI=0x{0:X4}, SKU={1}, 3风扇={2}, 自定义风扇={3}, DDS={4}, HSR={5}, 显示模式={6}",
                Capabilities.RawSupportA0, Capabilities.RawSupportA2 & 0xFF,
                Capabilities.Support3Fan, Capabilities.SupportUserFan,
                Capabilities.SupportDds, Capabilities.SupportHsr, Capabilities.DisplayStatus));
        }

        public bool ReadThermal(out int cpuTemp, out int gpuTemp, out int cpuRpm, out int gpuRpm, out int sysTemp, out int sysRpm)
        {
            cpuTemp = gpuTemp = cpuRpm = gpuRpm = sysTemp = sysRpm = 0;
            lock (_lock)
            {
                if (!IsConnected) return false;
                var p = new SmiPacket { A0 = CMD_GET, A1 = SUB_HW_INFO };
                if (!PerformSmiLocked(ref p, true)) return false;
                cpuTemp = (int)(p.A2 & 0xFF);
                gpuTemp = (int)(p.A3 & 0xFF);
                cpuRpm  = (int)(p.A4 & 0xFFFF);
                gpuRpm  = (int)(p.A5 & 0xFFFF);

                if (Capabilities.Support3Fan)
                {
                    var p2 = new SmiPacket { A0 = CMD_GET, A1 = SUB_HW_INFO2 };
                    if (PerformSmiLocked(ref p2, true))
                    {
                        sysTemp = (int)(p2.A2 & 0xFF);
                        sysRpm  = (int)(p2.A3 & 0xFFFF);
                    }
                }
                return true;
            }
        }

        public bool DetectTypeCAdapter()
        {
            lock (_lock)
            {
                if (!IsConnected) return false;
                var p = new SmiPacket { A0 = CMD_GET, A1 = SUB_FAN_STATUS };
                if (!PerformSmiLocked(ref p, true)) return false;
                Capabilities.IsTypeCAdapter = (p.A4 == 1);
                return Capabilities.IsTypeCAdapter;
            }
        }

        public bool SetPowerMode(PerformanceMode mode)
        {
            var p = new SmiPacket
            {
                A0 = CMD_SET,
                A1 = SUB_POWER_MODE,
                A2 = (uint)mode // 0=HighPerf, 1=Gaming, 2=Office
            };
            bool ok = PerformSmi(ref p, false);
            Log("设置 EC/WMI 性能模式 -> " + mode + (ok ? " (成功)" : " (失败/未连接)"));
            return ok;
        }

        public bool SetFanSpeed(int cpuPercent, int gpuPercent, int sysPercent)
        {
            uint cpu = (uint)Math.Max(0, Math.Min(255, cpuPercent));
            uint gpu = (uint)Math.Max(0, Math.Min(255, gpuPercent));
            uint sys = (uint)Math.Max(0, Math.Min(255, sysPercent));
            var p = new SmiPacket
            {
                A0 = CMD_SET,
                A1 = SUB_FAN_SPEED,
                A2 = cpu,
                A3 = gpu,
                A4 = sys
            };
            return PerformSmi(ref p, true);
        }

        public bool SetFanControlStatus(bool enabled)
        {
            var p = new SmiPacket { A0 = CMD_SET, A1 = SUB_FAN_STATUS, A2 = enabled ? 1u : 0u };
            bool ok = PerformSmi(ref p, false);
            if (ok) Capabilities.FanControlStatus = enabled ? 1 : 0;
            return ok;
        }

        public bool SetWinKeyLock(bool locked)
        {
            var p = new SmiPacket { A0 = CMD_SET, A1 = SUB_HW_INFO, A6 = locked ? 1u : 0u };
            bool ok = PerformSmi(ref p, false);
            Log("Win 键锁 -> " + (locked ? "锁定" : "解锁") + (ok ? " (成功)" : " (失败)"));
            return ok;
        }

        /// <summary>1=混合输出 (Hybrid), 2=独显直连 (Discrete), 3=核显 (UMA)</summary>
        public bool RefreshDisplayStatus()
        {
            lock (_lock)
            {
                if (!IsConnected) return false;
                var p = new SmiPacket { A0 = CMD_GET, A1 = SUB_DISPLAY };
                if (!PerformSmiLocked(ref p, true)) return false;
                Capabilities.DisplayStatus = (int)p.A2;
                Capabilities.HdmiStatus = (int)p.A3;
                Capabilities.InitDisplayStatus = (int)p.A4;
                return true;
            }
        }

        public bool SetDisplayMode(uint mode)
        {
            var p = new SmiPacket { A0 = CMD_SET, A1 = SUB_DISPLAY, A2 = mode };
            bool ok = PerformSmi(ref p, false);
            if (ok)
            {
                RefreshDisplayStatus();
                if (Capabilities.DisplayStatus == 0) Capabilities.DisplayStatus = (int)mode;
            }
            return ok;
        }

        public bool SetHsrMode(uint mode)
        {
            var p = new SmiPacket { A0 = CMD_SET, A1 = SUB_HSR, A2 = mode };
            bool ok = PerformSmi(ref p, false);
            if (ok) Capabilities.HsrStatus = (int)mode;
            return ok;
        }

        public bool SetLedZone(uint zone, uint ledData32, bool force = false)
        {
            if (zone < 16 && !force && _ledCacheValid[zone] && _ledCache[zone] == ledData32)
                return true;

            lock (_lock)
            {
                if (_instance == null) return false;
                try
                {
                    // Fast fire-and-verify-less Put() for SET_LED: avoids expensive SELECT BufferBytes
                    // readback and log spam on every slider drag, cutting latency ~5-10x.
                    var p = new SmiPacket
                    {
                        A0 = CMD_SET,
                        A1 = SUB_LED,
                        A2 = zone, // 3=KB3, 4=KB2, 5=KB1, 6=AllKB, 7=Trunk, 8=Logo
                        A3 = ledData32
                    };
                    _instance.SetPropertyValue("BufferBytes", p.ToBytes());
                    _instance.Put();
                    if (zone < 16)
                    {
                        _ledCache[zone] = ledData32;
                        _ledCacheValid[zone] = true;
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    Log("LED 下发失败: " + ex.Message);
                    return false;
                }
            }
        }

        public bool SetLedRgbFast(uint zone, int brightness, byte r, byte g, byte b)
        {
            uint br = (uint)Math.Max(0, Math.Min(2, brightness));
            uint packed = (1u << 28) | (br << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
            return SetLedZone(zone, packed, false);
        }

        public bool ApplyLedConfig(LedConfig cfg)
        {
            int okCnt, totCnt;
            return ApplyLedConfig(cfg, out okCnt, out totCnt, false);
        }

        public bool ApplyLedConfig(LedConfig cfg, out int okCount, out int totalCount, bool force = false)
        {
            okCount = 0;
            totalCount = 0;
            if (cfg == null) return false;
            if (!IsConnected) return false;

            if (cfg.SyncAllZones)
            {
                // Verified on SKU 56 (ControlCenter 3.0.0.42):
                // Send keyboard zones 5, 4, 3 with brightness 0/1/2 (5%/50%/100%).
                // Fast write-only Put() + 10ms gap + per-zone cache eliminates stutter completely.
                uint packed = LedConfig.PackLedData(cfg.Mode, cfg.Brightness, cfg.Zone1Hex);
                var zoneList = new System.Collections.Generic.List<uint> { 5u, 4u, 3u };
                if (Capabilities.LedLogoExist) zoneList.Add(8u);
                if (Capabilities.LedTrunkExist) zoneList.Add(7u);
                totalCount = zoneList.Count;
                for (int i = 0; i < zoneList.Count; i++)
                {
                    uint z = zoneList[i];
                    bool changed = force || z >= 16 || !_ledCacheValid[z] || _ledCache[z] != packed;
                    if (SetLedZone(z, packed, force)) okCount++;
                    if (changed && i < zoneList.Count - 1) System.Threading.Thread.Sleep(10);
                }
                if (force)
                    Log(string.Format("同步灯效 (0x{0:X8}) -> 成功 {1}/{2} 区", packed, okCount, totalCount));
                return okCount > 0;
            }
            else
            {
                var pairs = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, string>>
                {
                    new System.Collections.Generic.KeyValuePair<uint, string>(5u, cfg.Zone1Hex),
                    new System.Collections.Generic.KeyValuePair<uint, string>(4u, cfg.Zone2Hex),
                    new System.Collections.Generic.KeyValuePair<uint, string>(3u, cfg.Zone3Hex)
                };
                if (Capabilities.LedLogoExist) pairs.Add(new System.Collections.Generic.KeyValuePair<uint, string>(8u, cfg.LogoHex));
                if (Capabilities.LedTrunkExist) pairs.Add(new System.Collections.Generic.KeyValuePair<uint, string>(7u, cfg.TrunkHex));
                totalCount = pairs.Count;
                for (int i = 0; i < pairs.Count; i++)
                {
                    var item = pairs[i];
                    uint packed = LedConfig.PackLedData(cfg.Mode, cfg.Brightness, item.Value);
                    bool changed = force || item.Key >= 16 || !_ledCacheValid[item.Key] || _ledCache[item.Key] != packed;
                    if (SetLedZone(item.Key, packed, force)) okCount++;
                    if (changed && i < pairs.Count - 1) System.Threading.Thread.Sleep(10);
                }
                if (force)
                    Log(string.Format("分区灯效下发 -> 成功 {0}/{1} 区", okCount, totalCount));
                return okCount > 0;
            }
        }

        /// <summary>
        /// Single-field event ack matching official ControlCenter SetEventStatus:
        /// id: 2=Performance key, 3=ControlCenter key, 4=Camera key.
        /// Value written is always 1u in the corresponding field.
        /// </summary>
        public bool ClearEvent(int id)
        {
            var p = new SmiPacket
            {
                A0 = CMD_SET,
                A1 = SUB_EVENT_CLEAR,
                A2 = id == 2 ? 1u : 0u,
                A3 = id == 3 ? 1u : 0u,
                A4 = id == 4 ? 1u : 0u
            };
            return PerformSmi(ref p, true);
        }

        public void ClearAllEvents()
        {
            ClearEvent(2);
            ClearEvent(3);
            ClearEvent(4);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (_lock)
            {
                DisconnectInternal();
            }
        }
    }
}
