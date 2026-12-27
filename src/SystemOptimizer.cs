using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Microsoft.Win32;

namespace ThunderControl
{
    public enum OptCategory
    {
        Gaming,
        Visual,
        Network,
        Privacy
    }

    public sealed class OptTweakInfo
    {
        public string Id { get; set; }
        public OptCategory Category { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public bool RequiresAdmin { get; set; }
        public string HintTag { get; set; } // e.g., "需重启", "需重启资源管理器", "仅 Win11"
        public bool IsAvailable { get; set; }
        public Func<bool> ReadState { get; set; }
        public Func<bool, string> ApplyState { get; set; } // returns null on success, error message on failure
    }

    public sealed class CleanupItemInfo
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public long SizeBytes { get; set; }
        public int FileCount { get; set; }
        public bool RequiresAdmin { get; set; }
        public bool Selected { get; set; }
    }

    public sealed class StartupItemInfo
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public string ScopeLabel { get; set; } // "当前用户" / "所有用户" / "32位兼容"
        public RegistryHive Hive { get; set; }
        public RegistryView View { get; set; }
        public string ApprovedSubKey { get; set; }
        public bool IsEnabled { get; set; }
        public bool RequiresAdmin { get; set; }
    }

    public sealed class DnsPreset
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Primary { get; set; }
        public string Secondary { get; set; }
        public override string ToString() { return Name; }
    }

    public sealed class DnsBenchResult
    {
        public DnsPreset Preset { get; set; }
        public double AvgMs { get; set; }
        public double MinMs { get; set; }
        public int SuccessCount { get; set; }
        public int TotalRounds { get; set; }
        public bool IsReachable { get { return SuccessCount > 0; } }
    }

    public enum FeedbackFrequency
    {
        Auto = 0,
        Always = 1,
        Daily = 2,
        Weekly = 3,
        Never = 4
    }

    public sealed class FeedbackOption
    {
        public FeedbackFrequency Value { get; set; }
        public string Label { get; set; }
        public override string ToString() { return Label; }
    }

    public sealed class MouseThrottlePreset
    {
        public bool Enabled { get; set; }
        public int DurationMs { get; set; }
        public string Label { get; set; }
        public override string ToString() { return Label; }
    }

    [DataContract]
    public sealed class RegBackupEntry
    {
        [DataMember] public string KeyId { get; set; }
        [DataMember] public bool Exists { get; set; }
        [DataMember] public string ValueKind { get; set; }
        [DataMember] public string ValueData { get; set; }
    }

    [DataContract]
    public sealed class OptBackupStore
    {
        [DataMember] public List<RegBackupEntry> Entries { get; set; }
    }

    /// <summary>
    /// Modular, reversible Windows optimization engine.
    /// Reads live Windows state first, backs up original values before first change,
    /// and never touches user power plans or security components (Defender/UAC/Firewall).
    /// </summary>
    public static class SystemOptimizer
    {
        private static readonly string BackupPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ThunderControl", "winopt_backup.json");

        private static readonly object BackupLock = new object();

        // ==================== P/INVOKES ====================
        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private sealed class MEMORYSTATUSEX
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

        [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
        private static extern uint DnsFlushResolverCache();

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        private const uint SHERB_NOCONFIRMATION = 0x00000001;
        private const uint SHERB_NOPROGRESSUI   = 0x00000002;
        private const uint SHERB_NOSOUND        = 0x00000004;

        public static readonly DnsPreset[] DnsPresets =
        {
            new DnsPreset { Id = "dhcp", Name = "自动获取（DHCP）", Primary = "", Secondary = "" },
            new DnsPreset { Id = "ali", Name = "阿里 DNS（223.5.5.5 / 223.6.6.6）", Primary = "223.5.5.5", Secondary = "223.6.6.6" },
            new DnsPreset { Id = "dnspod", Name = "腾讯 DNSPod（119.29.29.29 / 182.254.116.116）", Primary = "119.29.29.29", Secondary = "182.254.116.116" },
            new DnsPreset { Id = "114", Name = "114 DNS（114.114.114.114 / 114.114.115.115）", Primary = "114.114.114.114", Secondary = "114.114.115.115" },
            new DnsPreset { Id = "cf", Name = "Cloudflare（1.1.1.1 / 1.0.0.1）", Primary = "1.1.1.1", Secondary = "1.0.0.1" },
            new DnsPreset { Id = "google", Name = "Google（8.8.8.8 / 8.8.4.4）", Primary = "8.8.8.8", Secondary = "8.8.4.4" }
        };

        public static bool IsWin11OrLater()
        {
            try { return Environment.OSVersion.Version.Build >= 22000; }
            catch { return false; }
        }

        // ==================== REGISTRY BACKUP HELPERS ====================
        private static OptBackupStore LoadBackup()
        {
            try
            {
                if (!File.Exists(BackupPath))
                    return new OptBackupStore { Entries = new List<RegBackupEntry>() };
                var ser = new DataContractJsonSerializer(typeof(OptBackupStore));
                using (var fs = File.OpenRead(BackupPath))
                {
                    var store = ser.ReadObject(fs) as OptBackupStore;
                    if (store == null) store = new OptBackupStore();
                    if (store.Entries == null) store.Entries = new List<RegBackupEntry>();
                    return store;
                }
            }
            catch
            {
                return new OptBackupStore { Entries = new List<RegBackupEntry>() };
            }
        }

        private static void SaveBackup(OptBackupStore store)
        {
            try
            {
                string dir = Path.GetDirectoryName(BackupPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var ser = new DataContractJsonSerializer(typeof(OptBackupStore));
                using (var fs = File.Create(BackupPath))
                    ser.WriteObject(fs, store);
            }
            catch { }
        }

        public static int GetBackupCount()
        {
            lock (BackupLock)
            {
                return LoadBackup().Entries.Count;
            }
        }

        private static string MakeKeyId(RegistryHive hive, string subKey, string name)
        {
            string h = hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
            return h + "\\" + subKey + "::" + (name ?? "(Default)");
        }

        private static void BackupOnce(RegistryHive hive, string subKey, string valueName)
        {
            lock (BackupLock)
            {
                var store = LoadBackup();
                string id = MakeKeyId(hive, subKey, valueName);
                if (store.Entries.Any(e => string.Equals(e.KeyId, id, StringComparison.OrdinalIgnoreCase)))
                    return;

                var entry = new RegBackupEntry { KeyId = id, Exists = false, ValueKind = "", ValueData = "" };
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                    using (var k = baseKey.OpenSubKey(subKey, false))
                    {
                        if (k != null)
                        {
                            string target = valueName ?? "";
                            var names = k.GetValueNames();
                            bool hasVal = target.Length == 0
                                ? (k.GetValue(null) != null)
                                : names.Any(n => string.Equals(n, target, StringComparison.OrdinalIgnoreCase));
                            if (hasVal)
                            {
                                var kind = k.GetValueKind(target);
                                var val = k.GetValue(target, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                                entry.Exists = true;
                                entry.ValueKind = kind.ToString();
                                entry.ValueData = val == null ? "" : Convert.ToString(val);
                            }
                        }
                    }
                }
                catch { }

                store.Entries.Add(entry);
                SaveBackup(store);
            }
        }

        private static object ReadReg(RegistryHive hive, string subKey, string name)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                using (var k = baseKey.OpenSubKey(subKey, false))
                {
                    if (k == null) return null;
                    return k.GetValue(name, null);
                }
            }
            catch { return null; }
        }

        private static int ReadDword(RegistryHive hive, string subKey, string name, int fallback)
        {
            var v = ReadReg(hive, subKey, name);
            if (v == null) return fallback;
            try { return Convert.ToInt32(v); } catch { return fallback; }
        }

        private static string ReadString(RegistryHive hive, string subKey, string name, string fallback)
        {
            var v = ReadReg(hive, subKey, name);
            if (v == null) return fallback;
            return Convert.ToString(v);
        }

        private static string WriteReg(RegistryHive hive, string subKey, string name, object value, RegistryValueKind kind)
        {
            try
            {
                BackupOnce(hive, subKey, name);
                using (var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                using (var k = baseKey.CreateSubKey(subKey))
                {
                    if (k == null) return "无法打开或创建注册表项";
                    k.SetValue(name, value, kind);
                }
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return "权限不足，请以管理员身份运行后重试";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private static string DeleteRegValue(RegistryHive hive, string subKey, string name)
        {
            try
            {
                BackupOnce(hive, subKey, name);
                using (var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                using (var k = baseKey.OpenSubKey(subKey, true))
                {
                    if (k != null) k.DeleteValue(name, false);
                }
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return "权限不足，请以管理员身份运行后重试";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private static string DeleteRegSubKeyTree(RegistryHive hive, string subKey)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                {
                    baseKey.DeleteSubKeyTree(subKey, false);
                }
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return "权限不足，请以管理员身份运行后重试";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        // ==================== TWEAK CATALOG ====================
        public static List<OptTweakInfo> BuildTweaks()
        {
            var list = new List<OptTweakInfo>();
            bool isWin11 = IsWin11OrLater();

            // ---------- GAMING ----------
            list.Add(new OptTweakInfo
            {
                Id = "hags",
                Category = OptCategory.Gaming,
                Title = "硬件加速 GPU 计划 (HAGS)",
                Description = "让显卡直接管理显存调度，降低帧生成延迟并支持 DLSS 3 帧生成。",
                RequiresAdmin = true,
                HintTag = "需重启",
                IsAvailable = true,
                ReadState = () => ReadDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1) == 2,
                ApplyState = on => WriteReg(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", on ? 2 : 1, RegistryValueKind.DWord)
            });

            list.Add(new OptTweakInfo
            {
                Id = "gamemode",
                Category = OptCategory.Gaming,
                Title = "Windows 游戏模式 (Game Mode)",
                Description = "游戏运行时优先调度资源并抑制后台更新干扰。",
                RequiresAdmin = false,
                HintTag = "",
                IsAvailable = true,
                ReadState = () => ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1) == 1,
                ApplyState = on =>
                {
                    string e1 = WriteReg(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", on ? 1 : 0, RegistryValueKind.DWord);
                    if (e1 != null) return e1;
                    return WriteReg(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", on ? 1 : 0, RegistryValueKind.DWord);
                }
            });

            list.Add(new OptTweakInfo
            {
                Id = "disable_gamedvr",
                Category = OptCategory.Gaming,
                Title = "禁用 Xbox 录屏与 Game DVR",
                Description = "关闭后台游戏录像缓冲，减少显存占用与偶发掉帧。",
                RequiresAdmin = false,
                HintTag = "",
                IsAvailable = true,
                ReadState = () =>
                    ReadDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 1) == 0 &&
                    ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 1) == 0,
                ApplyState = on =>
                {
                    string e1 = WriteReg(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", on ? 0 : 1, RegistryValueKind.DWord);
                    if (e1 != null) return e1;
                    return WriteReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", on ? 0 : 1, RegistryValueKind.DWord);
                }
            });

            list.Add(new OptTweakInfo
            {
                Id = "mmcss_games",
                Category = OptCategory.Gaming,
                Title = "MMCSS 游戏线程高优先级",
                Description = "提升系统多媒体调度器中 Games 任务的 CPU/GPU 与 I/O 调度权重。",
                RequiresAdmin = true,
                HintTag = "需重启",
                IsAvailable = true,
                ReadState = () =>
                    string.Equals(ReadString(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Scheduling Category", "Medium"), "High", StringComparison.OrdinalIgnoreCase) &&
                    ReadDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", 2) >= 6,
                ApplyState = on =>
                {
                    const string sub = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games";
                    string e1 = WriteReg(RegistryHive.LocalMachine, sub, "GPU Priority", 8, RegistryValueKind.DWord);
                    if (e1 != null) return e1;
                    string e2 = WriteReg(RegistryHive.LocalMachine, sub, "Priority", on ? 6 : 2, RegistryValueKind.DWord);
                    if (e2 != null) return e2;
                    string e3 = WriteReg(RegistryHive.LocalMachine, sub, "Scheduling Category", on ? "High" : "Medium", RegistryValueKind.String);
                    if (e3 != null) return e3;
                    return WriteReg(RegistryHive.LocalMachine, sub, "SFIO Priority", on ? "High" : "Normal", RegistryValueKind.String);
                }
            });

            // ---------- VISUAL & RESPONSIVENESS ----------
            list.Add(new OptTweakInfo
            {
                Id = "fast_menu",
                Category = OptCategory.Visual,
                Title = "加快菜单弹出响应速度",
                Description = "将子菜单展开延迟 MenuShowDelay 从默认 400ms 降至 20ms。",
                RequiresAdmin = false,
                HintTag = "注销/重启生效",
                IsAvailable = true,
                ReadState = () =>
                {
                    int ms;
                    return int.TryParse(ReadString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "400"), out ms) && ms <= 50;
                },
                ApplyState = on => WriteReg(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", on ? "20" : "400", RegistryValueKind.String)
            });

            list.Add(new OptTweakInfo
            {
                Id = "disable_anim",
                Category = OptCategory.Visual,
                Title = "关闭窗口与任务栏动画",
                Description = "禁用最小化/最大化缩放与任务栏动画，操作切换更干脆。",
                RequiresAdmin = false,
                HintTag = "注销/重启生效",
                IsAvailable = true,
                ReadState = () => ReadString(RegistryHive.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "1") == "0",
                ApplyState = on =>
                {
                    string e1 = WriteReg(RegistryHive.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", on ? "0" : "1", RegistryValueKind.String);
                    if (e1 != null) return e1;
                    return WriteReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", on ? 0 : 1, RegistryValueKind.DWord);
                }
            });

            list.Add(new OptTweakInfo
            {
                Id = "disable_transparency",
                Category = OptCategory.Visual,
                Title = "关闭系统亚克力透明效果",
                Description = "减少开始菜单、任务栏与窗口的毛玻璃合成开销。",
                RequiresAdmin = false,
                HintTag = "",
                IsAvailable = true,
                ReadState = () => ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) == 0,
                ApplyState = on => WriteReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", on ? 0 : 1, RegistryValueKind.DWord)
            });

            list.Add(new OptTweakInfo
            {
                Id = "win10_ctxmenu",
                Category = OptCategory.Visual,
                Title = "恢复 Win10 经典右键菜单",
                Description = "跳过 Win11 折叠菜单，右键直接展开全部扩展项（点击右侧重启资源管理器即刻生效）。",
                RequiresAdmin = false,
                HintTag = isWin11 ? "需重启资源管理器" : "仅 Win11",
                IsAvailable = isWin11,
                ReadState = () =>
                {
                    try
                    {
                        using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                        using (var k = baseKey.OpenSubKey(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", false))
                            return k != null;
                    }
                    catch { return false; }
                },
                ApplyState = on =>
                {
                    if (!isWin11) return "当前系统不是 Windows 11";
                    const string clsid = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
                    if (on)
                        return WriteReg(RegistryHive.CurrentUser, clsid + @"\InprocServer32", "", "", RegistryValueKind.String);
                    return DeleteRegSubKeyTree(RegistryHive.CurrentUser, clsid);
                }
            });

            list.Add(new OptTweakInfo
            {
                Id = "disable_fast_startup",
                Category = OptCategory.Visual,
                Title = "禁用 Windows 快速启动",
                Description = "使“关机”执行完整内核关闭，避免长期运行后驱动状态残留或笔记本关机耗电。",
                RequiresAdmin = true,
                HintTag = "需重启",
                IsAvailable = true,
                ReadState = () => ReadDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 1) == 0,
                ApplyState = on => WriteReg(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", on ? 0 : 1, RegistryValueKind.DWord)
            });

            // ---------- NETWORK (12 items) ----------
            // ---------- NETWORK (verified real tweaks only) ----------
            list.Add(new OptTweakInfo
            {
                Id = "rss",
                Category = OptCategory.Network,
                Title = "启用 RSS (Receive Side Scaling)",
                Description = "启用接收端缩放，将网络接收处理分散到多核 CPU，提升高吞吐场景稳定性。",
                RequiresAdmin = true,
                HintTag = "",
                IsAvailable = true,
                ReadState = () => ReadTcpGlobalFlag("Receive-Side Scaling State", "接收方缩放状态"),
                ApplyState = on => SetTcpGlobal("rss", on ? "enabled" : "disabled")
            });

            list.Add(new OptTweakInfo
            {
                Id = "disable_nagle",
                Category = OptCategory.Network,
                Title = "禁用 Nagle 算法并调整延迟确认",
                Description = "对活动网卡设置 TCPNoDelay=1、TcpAckFrequency=1 与 TcpDelAckTicks=0（仅对 TCP 网游/应用有效，对 UDP 游戏无感）。",
                RequiresAdmin = true,
                HintTag = "重连/重启生效",
                IsAvailable = true,
                ReadState = IsNagleDisabledOnActiveNic,
                ApplyState = SetNagleOnActiveNics
            });

            list.Add(new OptTweakInfo
            {
                Id = "disable_net_throttle",
                Category = OptCategory.Network,
                Title = "禁用网络节流",
                Description = "禁用多媒体播放时系统对非多媒体流量的 10 包/毫秒限制（NetworkThrottlingIndex = 0xFFFFFFFF）。",
                RequiresAdmin = true,
                HintTag = "需重启",
                IsAvailable = true,
                ReadState = () => unchecked((uint)ReadDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", 10)) == 0xFFFFFFFFu,
                ApplyState = on => WriteReg(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", on ? unchecked((int)0xFFFFFFFFu) : 10, RegistryValueKind.DWord)
            });

            list.Add(new OptTweakInfo
            {
                Id = "disable_nic_power_save",
                Category = OptCategory.Network,
                Title = "禁用网卡省电模式",
                Description = "为活动网卡设置 PnPCapabilities=24，禁止系统空闲时自动断电或降功耗。",
                RequiresAdmin = true,
                HintTag = "需重启",
                IsAvailable = true,
                ReadState = IsNicPowerSaveDisabled,
                ApplyState = SetNicPowerSaveDisabled
            });

            list.Add(new OptTweakInfo
            {
                Id = "tcp_fast_open",
                Category = OptCategory.Network,
                Title = "TCP Fast Open (TCP 快速打开)",
                Description = "允许在 TCP 握手阶段携带数据，对同样支持 TFO 的网页/服务可减少连接建立延迟。",
                RequiresAdmin = true,
                HintTag = "",
                IsAvailable = true,
                ReadState = () => ReadTcpGlobalFlag("Fast Open", "快速打开"),
                ApplyState = on => SetTcpGlobal("fastopen", on ? "enabled" : "disabled")
            });

            bool hasEeeKey = HasActiveNicEeeKeys();
            list.Add(new OptTweakInfo
            {
                Id = "disable_eee",
                Category = OptCategory.Network,
                Title = "关闭节能以太网 (EEE)",
                Description = hasEeeKey
                    ? "禁用活动网卡低流量微休眠节能机制（*EEE / 绿色以太网等），消除唤醒延迟尖峰。"
                    : "当前活动网卡驱动未暴露节能以太网参数。",
                RequiresAdmin = true,
                HintTag = hasEeeKey ? "需重启" : "驱动未暴露",
                IsAvailable = hasEeeKey,
                ReadState = IsNicEeeDisabled,
                ApplyState = SetNicEeeDisabled
            });

            list.Add(new OptTweakInfo
            {
                Id = "smb_optimize",
                Category = OptCategory.Network,
                Title = "SMB 局域网传输优化",
                Description = "关闭工作站节流并启用大 MTU（仅提升局域网 SMB 文件共享速度，不影响外网游戏延迟）。",
                RequiresAdmin = true,
                HintTag = "需重启",
                IsAvailable = true,
                ReadState = () =>
                    ReadDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters", "DisableBandwidthThrottling", 0) == 1 &&
                    ReadDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters", "DisableLargeMtu", 1) == 0,
                ApplyState = on =>
                {
                    const string sub = @"SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters";
                    string e1 = WriteReg(RegistryHive.LocalMachine, sub, "DisableBandwidthThrottling", on ? 1 : 0, RegistryValueKind.DWord);
                    if (e1 != null) return e1;
                    return WriteReg(RegistryHive.LocalMachine, sub, "DisableLargeMtu", on ? 0 : 1, RegistryValueKind.DWord);
                }
            });

            // ---------- PRIVACY ----------
            list.Add(new OptTweakInfo
            {
                Id = "disable_ad_id",
                Category = OptCategory.Privacy,
                Title = "关闭 Windows 广告 ID",
                Description = "阻止系统和应用使用广告标识符进行个性化广告追踪。",
                RequiresAdmin = false,
                HintTag = "",
                IsAvailable = true,
                ReadState = () => ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1) == 0,
                ApplyState = on => WriteReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", on ? 0 : 1, RegistryValueKind.DWord)
            });

            list.Add(new OptTweakInfo
            {
                Id = "disable_bing_search",
                Category = OptCategory.Privacy,
                Title = "禁用开始菜单联网 / Bing 搜索建议",
                Description = "仅搜索本地文件与应用，提升开始菜单弹出与输入搜索速度。",
                RequiresAdmin = false,
                HintTag = "需重启资源管理器",
                IsAvailable = true,
                ReadState = () =>
                    ReadDword(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 0) == 1 ||
                    ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 1) == 0,
                ApplyState = on =>
                {
                    string e1 = WriteReg(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", on ? 1 : 0, RegistryValueKind.DWord);
                    if (e1 != null) return e1;
                    return WriteReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", on ? 0 : 1, RegistryValueKind.DWord);
                }
            });

            list.Add(new OptTweakInfo
            {
                Id = "disable_widgets",
                Category = OptCategory.Privacy,
                Title = "隐藏任务栏小组件（Widgets）",
                Description = "关闭任务栏新闻资讯小组件入口，减少后台 WebView2 进程驻留。",
                RequiresAdmin = false,
                HintTag = isWin11 ? "" : "仅 Win11",
                IsAvailable = isWin11,
                ReadState = () => ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 1) == 0,
                ApplyState = on => WriteReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", on ? 0 : 1, RegistryValueKind.DWord)
            });

            list.Add(new OptTweakInfo
            {
                Id = "disable_activity_history",
                Category = OptCategory.Privacy,
                Title = "禁止上传活动历史记录",
                Description = "关闭将本机应用与浏览活动同步至 Microsoft 账户。",
                RequiresAdmin = true,
                HintTag = "",
                IsAvailable = true,
                ReadState = () => ReadDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 1) == 0,
                ApplyState = on =>
                {
                    string e1 = WriteReg(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", on ? 0 : 1, RegistryValueKind.DWord);
                    if (e1 != null) return e1;
                    return WriteReg(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", on ? 0 : 1, RegistryValueKind.DWord);
                }
            });

            return list;
        }

        // ==================== RESTORE ALL DEFAULTS ====================
        public static string RestoreAllDefaults()
        {
            int restored = 0;
            int failed = 0;
            List<RegBackupEntry> entries;
            lock (BackupLock)
            {
                entries = new List<RegBackupEntry>(LoadBackup().Entries);
            }

            if (entries.Count == 0)
            {
                return "当前没有需要恢复的修改记录（未曾通过本工具更改注册表）。";
            }

            bool shouldRemoveCtxMenu = entries.Any(e =>
                e.KeyId.IndexOf("86ca1aa0-34aa-4e8b-a509-50c905bae2a2", StringComparison.OrdinalIgnoreCase) >= 0 &&
                !e.Exists);

            var remaining = new List<RegBackupEntry>();
            foreach (var e in entries)
            {
                try
                {
                    if (e.KeyId.StartsWith("NETSH::", StringComparison.OrdinalIgnoreCase))
                    {
                        string netshKey = e.KeyId.Substring(7);
                        string netshErr = null;
                        if (netshKey == "rss")
                            netshErr = RunNetsh("int tcp set global rss=" + (string.IsNullOrEmpty(e.ValueData) ? "enabled" : e.ValueData));
                        else if (netshKey == "fastopen")
                            netshErr = RunNetsh("int tcp set global fastopen=" + (string.IsNullOrEmpty(e.ValueData) ? "enabled" : e.ValueData));
                        if (netshErr != null) { failed++; remaining.Add(e); }
                        else restored++;
                        continue;
                    }

                    int sep = e.KeyId.IndexOf("::", StringComparison.Ordinal);
                    if (sep <= 5) continue;
                    string path = e.KeyId.Substring(0, sep);
                    string valName = e.KeyId.Substring(sep + 2);
                    if (valName == "(Default)") valName = "";

                    RegistryHive hive;
                    string subKey;
                    if (path.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase))
                    {
                        hive = RegistryHive.LocalMachine;
                        subKey = path.Substring(5);
                    }
                    else
                    {
                        hive = RegistryHive.CurrentUser;
                        subKey = path.Substring(5);
                    }

                    using (var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                    {
                        if (!e.Exists)
                        {
                            using (var k = baseKey.OpenSubKey(subKey, true))
                            {
                                if (k != null) k.DeleteValue(valName, false);
                            }
                        }
                        else
                        {
                            using (var k = baseKey.CreateSubKey(subKey))
                            {
                                if (k != null)
                                {
                                    RegistryValueKind kind = RegistryValueKind.String;
                                    try { kind = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), e.ValueKind, true); } catch { }
                                    object val = e.ValueData;
                                    if (kind == RegistryValueKind.DWord)
                                    {
                                        int dv;
                                        if (int.TryParse(e.ValueData, out dv)) val = dv;
                                        else val = 0;
                                    }
                                    else if (kind == RegistryValueKind.QWord)
                                    {
                                        long qv;
                                        if (long.TryParse(e.ValueData, out qv)) val = qv;
                                        else val = 0L;
                                    }
                                    k.SetValue(valName, val, kind);
                                }
                            }
                        }
                    }
                    restored++;
                }
                catch
                {
                    failed++;
                    remaining.Add(e);
                }
            }

            // Remove Win11 classic context menu override only if it did not exist prior to our change
            if (shouldRemoveCtxMenu && IsWin11OrLater())
            {
                DeleteRegSubKeyTree(RegistryHive.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}");
            }

            lock (BackupLock)
            {
                SaveBackup(new OptBackupStore { Entries = remaining });
            }

            if (failed > 0)
                return string.Format("已恢复 {0} 项原始设置，另有 {1} 项因权限不足未恢复（请提权后重试）。", restored, failed);
            return string.Format("已成功恢复全部 {0} 项原始设置（部分项目需重启或重启资源管理器生效）。", restored);
        }

        // ==================== NETWORK HELPERS ====================
        public static List<NetworkInterface> GetActivePhysicalNics()
        {
            var result = new List<NetworkInterface>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType != NetworkInterfaceType.Ethernet &&
                        ni.NetworkInterfaceType != NetworkInterfaceType.Wireless80211) continue;
                    result.Add(ni);
                }
            }
            catch { }
            return result;
        }

        private static string RunNetshCapture(string args, out int exitCode)
        {
            exitCode = -1;
            try
            {
                var psi = new ProcessStartInfo("netsh.exe", args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit(6000);
                    exitCode = p.ExitCode;
                    return stdout + "\n" + stderr;
                }
            }
            catch { return ""; }
        }

        private static void BackupNetshOnce(string netshId, string originalValue)
        {
            lock (BackupLock)
            {
                var store = LoadBackup();
                string keyId = "NETSH::" + netshId;
                if (store.Entries.Any(e => string.Equals(e.KeyId, keyId, StringComparison.OrdinalIgnoreCase)))
                    return;
                store.Entries.Add(new RegBackupEntry { KeyId = keyId, Exists = true, ValueKind = "NETSH", ValueData = originalValue ?? "" });
                SaveBackup(store);
            }
        }

        private static string GetTcpGlobalValue(string englishLabel, string chineseLabel)
        {
            int ec;
            string output = RunNetshCapture("int tcp show global", out ec);
            if (ec != 0 || string.IsNullOrEmpty(output)) return "";
            foreach (var raw in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int idx = raw.IndexOf(':');
                if (idx < 0) idx = raw.IndexOf('：');
                if (idx <= 0 || idx + 1 >= raw.Length) continue;
                string key = raw.Substring(0, idx).Trim();
                if (string.Equals(key, englishLabel, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(chineseLabel) && string.Equals(key, chineseLabel, StringComparison.OrdinalIgnoreCase)) ||
                    (englishLabel == "Receive-Side Scaling State" && key.IndexOf("缩放状态", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return raw.Substring(idx + 1).Trim().ToLowerInvariant();
                }
            }
            return "";
        }

        private static bool ReadTcpGlobalFlag(string englishLabel, string chineseLabel)
        {
            string val = GetTcpGlobalValue(englishLabel, chineseLabel);
            if (string.IsNullOrEmpty(val))
            {
                if (englishLabel.IndexOf("Fast Open", StringComparison.OrdinalIgnoreCase) >= 0)
                    return ReadDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "EnableTcpFastOpen", 0) == 1;
                return false;
            }
            return val.StartsWith("enabled") || val.Contains("已启用");
        }

        private static string SetTcpGlobal(string param, string value)
        {
            if (param == "rss")
            {
                string cur = GetTcpGlobalValue("Receive-Side Scaling State", "接收方缩放状态");
                BackupNetshOnce("rss", cur.Contains("disabled") || cur.Contains("禁用") ? "disabled" : "enabled");
            }
            else if (param == "fastopen")
            {
                string cur = GetTcpGlobalValue("Fast Open", "快速打开");
                BackupNetshOnce("fastopen", cur.Contains("disabled") || cur.Contains("禁用") ? "disabled" : "enabled");
            }
            return RunNetsh("int tcp set global " + param + "=" + value);
        }

        private static readonly string[] EeeKeyNames = { "*EEE", "EEELinkAdvertisement", "EnableGreenEthernet", "AdvancedEEE", "PowerSavingMode" };
        private const string NicClassRoot = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

        private static List<string> GetActiveNicClassSubKeys()
        {
            var result = new List<string>();
            var guids = new HashSet<string>(GetActivePhysicalNics().Select(n => n.Id), StringComparer.OrdinalIgnoreCase);
            if (guids.Count == 0) return result;
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var cls = baseKey.OpenSubKey(NicClassRoot, false))
                {
                    if (cls == null) return result;
                    foreach (var name in cls.GetSubKeyNames())
                    {
                        if (name.Length != 4 || !char.IsDigit(name[0])) continue;
                        try
                        {
                            using (var sub = cls.OpenSubKey(name, false))
                            {
                                if (sub == null) continue;
                                string cid = Convert.ToString(sub.GetValue("NetCfgInstanceId") ?? "");
                                if (guids.Contains(cid))
                                    result.Add(NicClassRoot + "\\" + name);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return result;
        }

        private static bool IsNicPowerSaveDisabled()
        {
            var keys = GetActiveNicClassSubKeys();
            if (keys.Count == 0) return false;
            foreach (var sub in keys)
            {
                int val = ReadDword(RegistryHive.LocalMachine, sub, "PnPCapabilities", 0);
                if ((val & 24) == 24) return true;
            }
            return false;
        }

        private static string SetNicPowerSaveDisabled(bool disable)
        {
            var keys = GetActiveNicClassSubKeys();
            if (keys.Count == 0) return "未找到活动物理网卡的驱动注册表项";
            foreach (var sub in keys)
            {
                string err = WriteReg(RegistryHive.LocalMachine, sub, "PnPCapabilities", disable ? 24 : 0, RegistryValueKind.DWord);
                if (err != null) return err;
            }
            return null;
        }

        private static bool HasActiveNicEeeKeys()
        {
            foreach (var sub in GetActiveNicClassSubKeys())
            {
                foreach (var kn in EeeKeyNames)
                {
                    if (ReadReg(RegistryHive.LocalMachine, sub, kn) != null) return true;
                }
            }
            return false;
        }

        private static bool IsNicEeeDisabled()
        {
            bool found = false;
            foreach (var sub in GetActiveNicClassSubKeys())
            {
                foreach (var kn in EeeKeyNames)
                {
                    var v = ReadReg(RegistryHive.LocalMachine, sub, kn);
                    if (v == null) continue;
                    found = true;
                    string s = Convert.ToString(v).Trim();
                    if (s != "0") return false;
                }
            }
            return found;
        }

        private static string SetNicEeeDisabled(bool disable)
        {
            int updated = 0;
            foreach (var sub in GetActiveNicClassSubKeys())
            {
                foreach (var kn in EeeKeyNames)
                {
                    if (ReadReg(RegistryHive.LocalMachine, sub, kn) == null) continue;
                    string err = WriteReg(RegistryHive.LocalMachine, sub, kn, disable ? "0" : "1", RegistryValueKind.String);
                    if (err != null) return err;
                    updated++;
                }
            }
            if (updated == 0) return "当前活动网卡驱动未暴露节能以太网 (EEE) 注册表参数";
            return null;
        }

        private static bool IsNagleDisabledOnActiveNic()
        {
            var nics = GetActivePhysicalNics();
            if (nics.Count == 0) return false;
            foreach (var ni in nics)
            {
                string sub = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + ni.Id;
                if (ReadDword(RegistryHive.LocalMachine, sub, "TCPNoDelay", 0) == 1 &&
                    ReadDword(RegistryHive.LocalMachine, sub, "TcpAckFrequency", 0) == 1)
                    return true;
            }
            return false;
        }

        private static string SetNagleOnActiveNics(bool disable)
        {
            var nics = GetActivePhysicalNics();
            if (nics.Count == 0) return "未检测到活动的以太网或 Wi-Fi 网卡";
            foreach (var ni in nics)
            {
                string sub = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + ni.Id;
                if (disable)
                {
                    string e1 = WriteReg(RegistryHive.LocalMachine, sub, "TCPNoDelay", 1, RegistryValueKind.DWord);
                    if (e1 != null) return e1;
                    string e2 = WriteReg(RegistryHive.LocalMachine, sub, "TcpAckFrequency", 1, RegistryValueKind.DWord);
                    if (e2 != null) return e2;
                    string e3 = WriteReg(RegistryHive.LocalMachine, sub, "TcpDelAckTicks", 0, RegistryValueKind.DWord);
                    if (e3 != null) return e3;
                }
                else
                {
                    string e1 = DeleteRegValue(RegistryHive.LocalMachine, sub, "TCPNoDelay");
                    if (e1 != null) return e1;
                    string e2 = DeleteRegValue(RegistryHive.LocalMachine, sub, "TcpAckFrequency");
                    if (e2 != null) return e2;
                    string e3 = DeleteRegValue(RegistryHive.LocalMachine, sub, "TcpDelAckTicks");
                    if (e3 != null) return e3;
                }
            }
            return null;
        }

        public static string FlushDnsCache()
        {
            try
            {
                uint r = DnsFlushResolverCache();
                return r != 0 ? "DNS 缓存已刷新。" : "DNS 缓存刷新返回非零状态（可能无缓存可清）。";
            }
            catch (Exception ex)
            {
                return "DNS 刷新失败: " + ex.Message;
            }
        }

        public static string GetActiveNicDnsSummary()
        {
            var nics = GetActivePhysicalNics();
            if (nics.Count == 0) return "未检测到活动网卡";
            var ni = nics[0];
            try
            {
                var dns = ni.GetIPProperties().DnsAddresses
                    .Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    .Select(a => a.ToString())
                    .ToArray();
                string dnsStr = dns.Length > 0 ? string.Join(", ", dns) : "自动";
                return ni.Name + " · " + dnsStr;
            }
            catch
            {
                return ni.Name;
            }
        }

        public static string GetActiveNicPrimaryDns()
        {
            var nics = GetActivePhysicalNics();
            if (nics.Count == 0) return "";
            try
            {
                var ip = nics[0].GetIPProperties().DnsAddresses
                    .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
                return ip != null ? ip.ToString() : "";
            }
            catch { return ""; }
        }

        /// <summary>
        /// Benchmarks public DNS presets using real UDP port 53 A-record queries (3 rounds each, parallel).
        /// </summary>
        public static List<DnsBenchResult> BenchmarkDnsPresets()
        {
            var candidates = DnsPresets.Where(p => !string.IsNullOrEmpty(p.Primary)).ToList();
            var results = new DnsBenchResult[candidates.Count];
            var doneEvents = new System.Threading.ManualResetEvent[candidates.Count];
            string[] domains = { "www.baidu.com", "www.qq.com", "www.microsoft.com" };

            for (int i = 0; i < candidates.Count; i++)
            {
                int idx = i;
                var preset = candidates[i];
                doneEvents[i] = new System.Threading.ManualResetEvent(false);
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        var r = new DnsBenchResult { Preset = preset, TotalRounds = domains.Length };
                        double sum = 0;
                        double min = double.MaxValue;
                        int ok = 0;
                        System.Net.IPAddress ip;
                        if (System.Net.IPAddress.TryParse(preset.Primary, out ip))
                        {
                            var ep = new System.Net.IPEndPoint(ip, 53);
                            for (int d = 0; d < domains.Length; d++)
                            {
                                double ms = QueryDnsUdpMs(ep, domains[d], (ushort)(0x4200 + idx * 16 + d), 1000);
                                if (ms >= 0)
                                {
                                    sum += ms;
                                    if (ms < min) min = ms;
                                    ok++;
                                }
                            }
                        }
                        r.SuccessCount = ok;
                        r.AvgMs = ok > 0 ? sum / ok : double.MaxValue;
                        r.MinMs = ok > 0 ? min : double.MaxValue;
                        results[idx] = r;
                    }
                    finally
                    {
                        doneEvents[idx].Set();
                    }
                });
            }

            foreach (var ev in doneEvents)
            {
                ev.WaitOne(4500);
                ev.Dispose();
            }

            return results
                .Where(r => r != null)
                .OrderByDescending(r => r.IsReachable)
                .ThenByDescending(r => r.SuccessCount)
                .ThenBy(r => r.AvgMs)
                .ToList();
        }

        private static double QueryDnsUdpMs(System.Net.IPEndPoint endpoint, string domain, ushort txId, int timeoutMs)
        {
            byte[] packet = BuildDnsQueryPacket(domain, txId);
            var sw = new Stopwatch();
            try
            {
                using (var udp = new System.Net.Sockets.UdpClient())
                {
                    udp.Client.ReceiveTimeout = timeoutMs;
                    udp.Client.SendTimeout = timeoutMs;
                    udp.Connect(endpoint);
                    sw.Start();
                    udp.Send(packet, packet.Length);
                    var remote = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
                    byte[] resp = udp.Receive(ref remote);
                    sw.Stop();
                    if (resp == null || resp.Length < 12) return -1;
                    if (resp[0] != (byte)(txId >> 8) || resp[1] != (byte)(txId & 0xFF)) return -1;
                    return sw.Elapsed.TotalMilliseconds;
                }
            }
            catch
            {
                return -1;
            }
        }

        private static byte[] BuildDnsQueryPacket(string domain, ushort txId)
        {
            using (var ms = new MemoryStream())
            {
                // Header (12 bytes)
                ms.WriteByte((byte)(txId >> 8));
                ms.WriteByte((byte)(txId & 0xFF));
                ms.WriteByte(0x01); ms.WriteByte(0x00); // RD = 1 (recursion desired)
                ms.WriteByte(0x00); ms.WriteByte(0x01); // QDCOUNT = 1
                ms.WriteByte(0x00); ms.WriteByte(0x00); // ANCOUNT = 0
                ms.WriteByte(0x00); ms.WriteByte(0x00); // NSCOUNT = 0
                ms.WriteByte(0x00); ms.WriteByte(0x00); // ARCOUNT = 0

                // QNAME
                foreach (var label in domain.Split('.'))
                {
                    byte[] lb = Encoding.ASCII.GetBytes(label);
                    ms.WriteByte((byte)lb.Length);
                    ms.Write(lb, 0, lb.Length);
                }
                ms.WriteByte(0x00); // terminator
                ms.WriteByte(0x00); ms.WriteByte(0x01); // QTYPE = A
                ms.WriteByte(0x00); ms.WriteByte(0x01); // QCLASS = IN
                return ms.ToArray();
            }
        }

        public static string ApplyDnsPreset(DnsPreset preset)
        {
            if (preset == null) return "未选择 DNS 方案";
            var nics = GetActivePhysicalNics();
            if (nics.Count == 0) return "未检测到活动的以太网或 Wi-Fi 网卡";
            var ni = nics[0];

            try
            {
                if (string.IsNullOrEmpty(preset.Primary))
                {
                    string err = RunNetsh("interface ipv4 set dns name=\"" + ni.Name + "\" source=dhcp");
                    if (err != null) return err;
                }
                else
                {
                    string err1 = RunNetsh("interface ipv4 set dns name=\"" + ni.Name + "\" static " + preset.Primary + " primary validate=no");
                    if (err1 != null) return err1;
                    if (!string.IsNullOrEmpty(preset.Secondary))
                    {
                        string err2 = RunNetsh("interface ipv4 add dns name=\"" + ni.Name + "\" " + preset.Secondary + " index=2 validate=no");
                        if (err2 != null) return err2;
                    }
                }
                DnsFlushResolverCache();
                return "已将 [" + ni.Name + "] DNS 设为: " + preset.Name;
            }
            catch (Exception ex)
            {
                return "设置 DNS 失败: " + ex.Message;
            }
        }

        private static string RunNetsh(string args)
        {
            var psi = new ProcessStartInfo("netsh.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi))
            {
                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit(8000);
                if (p.ExitCode != 0)
                {
                    string msg = (stderr + " " + stdout).Trim();
                    return string.IsNullOrEmpty(msg) ? "netsh 执行失败（需管理员权限）" : msg;
                }
            }
            return null;
        }

        // ==================== FEEDBACK FREQUENCY (Windows Settings: privacy-feedback) ====================
        private const string SiufRulesKey = @"Software\Microsoft\Siuf\Rules";
        private const long NanoDay  = 864000000000L;   // 24 * 60 * 60 * 10^7
        private const long NanoWeek = 6048000000000L;  // 7 * 24 * 60 * 60 * 10^7

        public static readonly FeedbackOption[] FeedbackOptions =
        {
            new FeedbackOption { Value = FeedbackFrequency.Auto,   Label = "自动（推荐）" },
            new FeedbackOption { Value = FeedbackFrequency.Always, Label = "始终" },
            new FeedbackOption { Value = FeedbackFrequency.Daily,  Label = "每天一次" },
            new FeedbackOption { Value = FeedbackFrequency.Weekly, Label = "每周一次" },
            new FeedbackOption { Value = FeedbackFrequency.Never,  Label = "从不" }
        };

        public static FeedbackFrequency GetFeedbackFrequency()
        {
            object numObj = ReadReg(RegistryHive.CurrentUser, SiufRulesKey, "NumberOfSIUFInPeriod");
            if (numObj == null) return FeedbackFrequency.Auto;

            int num;
            try { num = Convert.ToInt32(numObj); } catch { return FeedbackFrequency.Auto; }
            if (num == 0) return FeedbackFrequency.Never;

            object perObj = ReadReg(RegistryHive.CurrentUser, SiufRulesKey, "PeriodInNanoSeconds");
            if (perObj == null) return FeedbackFrequency.Auto;

            long period;
            try { period = Convert.ToInt64(perObj); } catch { return FeedbackFrequency.Auto; }
            if (period <= 0) return FeedbackFrequency.Always;
            if (period <= NanoDay) return FeedbackFrequency.Daily;
            if (period <= NanoWeek) return FeedbackFrequency.Weekly;
            return FeedbackFrequency.Auto;
        }

        public static string SetFeedbackFrequency(FeedbackFrequency freq)
        {
            if (freq == FeedbackFrequency.Auto)
            {
                string e1 = DeleteRegValue(RegistryHive.CurrentUser, SiufRulesKey, "NumberOfSIUFInPeriod");
                if (e1 != null) return e1;
                return DeleteRegValue(RegistryHive.CurrentUser, SiufRulesKey, "PeriodInNanoSeconds");
            }
            if (freq == FeedbackFrequency.Never)
            {
                string e1 = WriteReg(RegistryHive.CurrentUser, SiufRulesKey, "NumberOfSIUFInPeriod", 0, RegistryValueKind.DWord);
                if (e1 != null) return e1;
                return DeleteRegValue(RegistryHive.CurrentUser, SiufRulesKey, "PeriodInNanoSeconds");
            }
            long period = 0L;
            if (freq == FeedbackFrequency.Daily) period = NanoDay;
            else if (freq == FeedbackFrequency.Weekly) period = NanoWeek;

            string en = WriteReg(RegistryHive.CurrentUser, SiufRulesKey, "NumberOfSIUFInPeriod", 1, RegistryValueKind.DWord);
            if (en != null) return en;
            return WriteReg(RegistryHive.CurrentUser, SiufRulesKey, "PeriodInNanoSeconds", period, RegistryValueKind.QWord);
        }

        // ==================== BACKGROUND RAW MOUSE THROTTLE (win32kbase.sys native) ====================
        private const string MouseControlKey = @"Control Panel\Mouse";

        public static readonly MouseThrottlePreset[] MouseThrottlePresets =
        {
            new MouseThrottlePreset { Enabled = false, DurationMs = 0,  Label = "关闭限流（不限制）" },
            new MouseThrottlePreset { Enabled = true,  DurationMs = 8,  Label = "125 Hz（8 ms，系统默认）" },
            new MouseThrottlePreset { Enabled = true,  DurationMs = 10, Label = "100 Hz（10 ms）" },
            new MouseThrottlePreset { Enabled = true,  DurationMs = 20, Label = "50 Hz（20 ms）" },
            new MouseThrottlePreset { Enabled = true,  DurationMs = 40, Label = "25 Hz（40 ms）" },
            new MouseThrottlePreset { Enabled = true,  DurationMs = 4,  Label = "250 Hz（4 ms）" },
            new MouseThrottlePreset { Enabled = true,  DurationMs = 2,  Label = "500 Hz（2 ms）" },
            new MouseThrottlePreset { Enabled = true,  DurationMs = 1,  Label = "1000 Hz（1 ms）" }
        };

        public static bool GetMouseThrottleState(out int durationMs, out bool forced)
        {
            bool enabled = ReadDword(RegistryHive.CurrentUser, MouseControlKey, "RawMouseThrottleEnabled", 0) != 0;
            forced = ReadDword(RegistryHive.CurrentUser, MouseControlKey, "RawMouseThrottleForced", 0) != 0;
            durationMs = ReadDword(RegistryHive.CurrentUser, MouseControlKey, "RawMouseThrottleDuration", 8);
            if (durationMs < 0) durationMs = 8;
            return enabled;
        }

        public static string GetMouseThrottleSummary()
        {
            int dur;
            bool forced;
            bool enabled = GetMouseThrottleState(out dur, out forced);
            if (!enabled) return "已关闭限流";
            if (dur <= 0) return "已启用（0 ms）";
            int hz = (int)Math.Round(1000.0 / dur);
            return string.Format("{0} Hz（{1} ms{2}）", hz, dur, forced ? "，强制" : "");
        }

        public static string ApplyMouseThrottle(MouseThrottlePreset preset)
        {
            if (preset == null) return "未选择速率档位";
            if (!preset.Enabled)
            {
                string e1 = WriteReg(RegistryHive.CurrentUser, MouseControlKey, "RawMouseThrottleEnabled", 0, RegistryValueKind.DWord);
                if (e1 != null) return e1;
                string e2 = WriteReg(RegistryHive.CurrentUser, MouseControlKey, "RawMouseThrottleForced", 0, RegistryValueKind.DWord);
                if (e2 != null) return e2;
                return null;
            }
            string a1 = WriteReg(RegistryHive.CurrentUser, MouseControlKey, "RawMouseThrottleEnabled", 1, RegistryValueKind.DWord);
            if (a1 != null) return a1;
            string a2 = WriteReg(RegistryHive.CurrentUser, MouseControlKey, "RawMouseThrottleForced", 1, RegistryValueKind.DWord);
            if (a2 != null) return a2;
            string a3 = WriteReg(RegistryHive.CurrentUser, MouseControlKey, "RawMouseThrottleDuration", preset.DurationMs, RegistryValueKind.DWord);
            if (a3 != null) return a3;
            return WriteReg(RegistryHive.CurrentUser, MouseControlKey, "RawMouseThrottleLeeway", 0, RegistryValueKind.DWord);
        }

        // ==================== EXPLORER RESTART ====================
        public static string RestartExplorer()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("explorer"))
                {
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
                }
                Process.Start("explorer.exe");
                return "资源管理器已重启。";
            }
            catch (Exception ex)
            {
                return "重启资源管理器失败: " + ex.Message;
            }
        }

        // ==================== MEMORY CLEANUP ====================
        public static double TrimWorkingSets(out double freedMb, out double beforeFreeMb, out double afterFreeMb)
        {
            beforeFreeMb = GetAvailablePhysicalMb();
            int trimmed = 0;
            int myPid = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == 0 || p.Id == 4 || p.Id == myPid) continue;
                    if (EmptyWorkingSet(p.Handle)) trimmed++;
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            afterFreeMb = GetAvailablePhysicalMb();
            freedMb = Math.Max(0, afterFreeMb - beforeFreeMb);
            return trimmed;
        }

        public static double GetAvailablePhysicalMb()
        {
            var ms = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(ms))
                return ms.ullAvailPhys / 1048576.0;
            return 0;
        }

        // ==================== DISK CLEANUP ====================
        public static List<CleanupItemInfo> ScanCleanupItems()
        {
            var items = new List<CleanupItemInfo>();

            items.Add(ScanFolderItem("user_temp", "用户临时文件", "%TEMP% 下的安装残留与临时缓存",
                new[] { Path.GetTempPath() }, false, true));

            items.Add(ScanFolderItem("win_temp", "系统临时文件", "C:\\Windows\\Temp 临时文件",
                new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp") }, true, true));

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var shaderDirs = new[]
            {
                Path.Combine(localApp, "D3DSCache"),
                Path.Combine(localApp, @"NVIDIA\DXCache"),
                Path.Combine(localApp, @"NVIDIA\GLCache"),
                Path.Combine(localApp, @"AMD\DxCache")
            }.Where(Directory.Exists).ToArray();
            items.Add(ScanFolderItem("shaders", "着色器缓存 (DX / NVIDIA / AMD)", "旧着色器缓存（清理后首次进游戏会重新编译）",
                shaderDirs, false, false));

            string wuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"SoftwareDistribution\Download");
            items.Add(ScanFolderItem("wu_cache", "Windows 更新下载缓存", "已下载的历史更新包缓存（跳过正在使用的文件）",
                new[] { wuDir }, true, false));

            // Recycle Bin
            long rbSize = 0;
            int rbCount = 0;
            try
            {
                var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO)) };
                if (SHQueryRecycleBin(null, ref info) == 0)
                {
                    rbSize = Math.Max(0, info.i64Size);
                    rbCount = (int)Math.Min(int.MaxValue, Math.Max(0, info.i64NumItems));
                }
            }
            catch { }
            items.Add(new CleanupItemInfo
            {
                Id = "recycle",
                Title = "回收站",
                Description = "清空所有驱动器的回收站文件（清空后无法直接还原）",
                SizeBytes = rbSize,
                FileCount = rbCount,
                RequiresAdmin = false,
                Selected = false
            });

            return items;
        }

        private static CleanupItemInfo ScanFolderItem(string id, string title, string desc, string[] dirs, bool admin, bool defaultSelected)
        {
            long bytes = 0;
            int count = 0;
            foreach (var dir in dirs)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                ScanDirectorySafe(dir, ref bytes, ref count);
            }
            return new CleanupItemInfo
            {
                Id = id,
                Title = title,
                Description = desc,
                SizeBytes = bytes,
                FileCount = count,
                RequiresAdmin = admin,
                Selected = defaultSelected
            };
        }

        private static void ScanDirectorySafe(string root, ref long bytes, ref int count)
        {
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string cur = stack.Pop();
                try
                {
                    foreach (var f in Directory.GetFiles(cur))
                    {
                        try { bytes += new FileInfo(f).Length; count++; } catch { }
                    }
                    foreach (var d in Directory.GetDirectories(cur))
                    {
                        try
                        {
                            var attr = File.GetAttributes(d);
                            if ((attr & FileAttributes.ReparsePoint) != 0) continue; // never follow junctions
                            stack.Push(d);
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        public static string CleanSelectedItems(List<CleanupItemInfo> selected, out long freedBytes, out int deletedFiles, out int skippedFiles)
        {
            freedBytes = 0;
            deletedFiles = 0;
            skippedFiles = 0;

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            foreach (var item in selected)
            {
                if (!item.Selected) continue;
                if (item.Id == "user_temp")
                {
                    CleanDirectorySafe(Path.GetTempPath(), false, ref freedBytes, ref deletedFiles, ref skippedFiles);
                }
                else if (item.Id == "win_temp")
                {
                    CleanDirectorySafe(Path.Combine(winDir, "Temp"), false, ref freedBytes, ref deletedFiles, ref skippedFiles);
                }
                else if (item.Id == "shaders")
                {
                    string[] dirs =
                    {
                        Path.Combine(localApp, "D3DSCache"),
                        Path.Combine(localApp, @"NVIDIA\DXCache"),
                        Path.Combine(localApp, @"NVIDIA\GLCache"),
                        Path.Combine(localApp, @"AMD\DxCache")
                    };
                    foreach (var d in dirs)
                        if (Directory.Exists(d)) CleanDirectorySafe(d, false, ref freedBytes, ref deletedFiles, ref skippedFiles);
                }
                else if (item.Id == "wu_cache")
                {
                    CleanDirectorySafe(Path.Combine(winDir, @"SoftwareDistribution\Download"), false, ref freedBytes, ref deletedFiles, ref skippedFiles);
                }
                else if (item.Id == "recycle")
                {
                    long before = item.SizeBytes;
                    try
                    {
                        int hr = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
                        if (hr == 0) { freedBytes += before; deletedFiles += Math.Max(0, item.FileCount); }
                    }
                    catch { }
                }
            }

            return string.Format("清理完成：释放 {0}，删除 {1} 个文件（跳过 {2} 个占用/受保护文件）。",
                FormatBytes(freedBytes), deletedFiles, skippedFiles);
        }

        private static void CleanDirectorySafe(string root, bool removeRoot, ref long freedBytes, ref int deleted, ref int skipped)
        {
            if (!Directory.Exists(root)) return;
            try
            {
                foreach (var f in Directory.GetFiles(root))
                {
                    try
                    {
                        long sz = new FileInfo(f).Length;
                        File.SetAttributes(f, FileAttributes.Normal);
                        File.Delete(f);
                        freedBytes += sz;
                        deleted++;
                    }
                    catch { skipped++; }
                }
                foreach (var d in Directory.GetDirectories(root))
                {
                    try
                    {
                        var attr = File.GetAttributes(d);
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                        CleanDirectorySafe(d, true, ref freedBytes, ref deleted, ref skipped);
                    }
                    catch { skipped++; }
                }
                if (removeRoot)
                {
                    try { Directory.Delete(root, false); } catch { }
                }
            }
            catch { skipped++; }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString("0.0") + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0.0") + " MB";
            return (mb / 1024.0).ToString("0.00") + " GB";
        }

        // ==================== STARTUP ITEMS (Task-Manager-compatible StartupApproved) ====================
        public static List<StartupItemInfo> GetStartupItems()
        {
            var list = new List<StartupItemInfo>();
            ReadRunKey(list, RegistryHive.CurrentUser, RegistryView.Registry64,
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
                "当前用户", false);
            ReadRunKey(list, RegistryHive.LocalMachine, RegistryView.Registry64,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
                "所有用户", true);
            ReadRunKey(list, RegistryHive.LocalMachine, RegistryView.Registry32,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32",
                "32 位", true);
            return list;
        }

        private static void ReadRunKey(List<StartupItemInfo> list, RegistryHive hive, RegistryView view,
            string runSubKey, string approvedSubKey, string scopeLabel, bool admin)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (var runKey = baseKey.OpenSubKey(runSubKey, false))
                {
                    if (runKey == null) return;
                    Dictionary<string, bool> approvedMap = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    using (var appKey = baseKey.OpenSubKey(approvedSubKey, false))
                    {
                        if (appKey != null)
                        {
                            foreach (var n in appKey.GetValueNames())
                            {
                                var raw = appKey.GetValue(n) as byte[];
                                if (raw != null && raw.Length > 0)
                                {
                                    // Per Windows convention: even first byte (0x02/0x06) = enabled; odd (0x03/0x07) = disabled
                                    approvedMap[n] = (raw[0] % 2) == 0;
                                }
                            }
                        }
                    }

                    foreach (var name in runKey.GetValueNames())
                    {
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        string cmd = Convert.ToString(runKey.GetValue(name) ?? "");
                        bool enabled = !approvedMap.ContainsKey(name) || approvedMap[name];
                        list.Add(new StartupItemInfo
                        {
                            Name = name,
                            Command = cmd,
                            ScopeLabel = scopeLabel,
                            Hive = hive,
                            View = view,
                            ApprovedSubKey = approvedSubKey,
                            IsEnabled = enabled,
                            RequiresAdmin = admin
                        });
                    }
                }
            }
            catch { }
        }

        public static string SetStartupItemEnabled(StartupItemInfo item, bool enable)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(item.Hive, item.View))
                using (var appKey = baseKey.CreateSubKey(item.ApprovedSubKey))
                {
                    if (appKey == null) return "无法打开启动项状态键";
                    byte[] data = new byte[12];
                    data[0] = enable ? (byte)0x02 : (byte)0x03;
                    if (!enable)
                    {
                        byte[] ft = BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc());
                        Array.Copy(ft, 0, data, 4, 8);
                    }
                    appKey.SetValue(item.Name, data, RegistryValueKind.Binary);
                }
                item.IsEnabled = enable;
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return "修改系统级启动项需要管理员权限";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        public static int GetThirdPartyScheduledTaskCount()
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe", "/query /fo csv /nh")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    string outText = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(5000);
                    int count = 0;
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var rawLine in outText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (!rawLine.StartsWith("\"\\", StringComparison.Ordinal)) continue;
                        if (rawLine.StartsWith("\"\\Microsoft\\", StringComparison.OrdinalIgnoreCase)) continue;
                        int q = rawLine.IndexOf('"', 1);
                        if (q > 1)
                        {
                            string name = rawLine.Substring(1, q - 1);
                            if (seen.Add(name)) count++;
                        }
                    }
                    return count;
                }
            }
            catch { return -1; }
        }

        // ==================== QUICK ACTIONS (系统修复 / 快捷入口 / 实用诊断) ====================
        public sealed class PciInterruptInfo
        {
            public string DeviceName { get; set; }
            public string Category { get; set; }
            public bool MsiSupported { get; set; }
            public string MessageLimit { get; set; }
            public string PolicyText { get; set; }
            public string AffinityHex { get; set; }
        }

        private static string RunTool(string fileName, string args, int timeoutMs, out int exitCode)
        {
            exitCode = -1;
            try
            {
                var psi = new ProcessStartInfo(fileName, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit(timeoutMs);
                    exitCode = p.ExitCode;
                    return (stdout + "\n" + stderr).Trim();
                }
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        public static string RepairAcceleratorDialup()
        {
            string[] demandSvcs = { "RasMan", "RasAuto", "SstpSvc", "TapiSrv" };
            string[] autoSvcs = { "Dhcp", "Dnscache", "NlaSvc", "netprofm" };
            int ec;
            int ok = 0;
            foreach (var s in demandSvcs)
            {
                RunTool("sc.exe", "config " + s + " start= demand", 5000, out ec);
                if (ec == 0) ok++;
            }
            foreach (var s in autoSvcs)
            {
                RunTool("sc.exe", "config " + s + " start= auto", 5000, out ec);
                if (ec == 0) ok++;
            }
            RunTool("sc.exe", "start RasMan", 5000, out ec);
            RunTool("sc.exe", "start NlaSvc", 5000, out ec);
            RunTool("sc.exe", "start netprofm", 5000, out ec);
            DnsFlushResolverCache();
            return string.Format("已修复 {0} 项拨号/网络核心服务启动类型并刷新 DNS 缓存。", ok);
        }

        public static string GetHypervisorLaunchState()
        {
            int ec;
            string bcd = RunTool("bcdedit.exe", "/enum {current}", 5000, out ec);
            if (ec != 0 || string.IsNullOrEmpty(bcd)) return "未知";
            foreach (var line in bcd.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.IndexOf("hypervisorlaunchtype", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var parts = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2) return parts[parts.Length - 1].ToLowerInvariant();
                }
            }
            return "default";
        }

        public static string SetHypervisorLaunchType(bool enable)
        {
            int ec;
            string val = enable ? "auto" : "off";
            string output = RunTool("bcdedit.exe", "/set hypervisorlaunchtype " + val, 8000, out ec);
            if (ec != 0)
                return "设置失败（需管理员权限）: " + output;
            return string.Format("已执行 bcdedit /set hypervisorlaunchtype {0}，重启电脑后生效。", val);
        }

        public static bool GetHvciEnabled()
        {
            return ReadDword(RegistryHive.LocalMachine,
                @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity",
                "Enabled", 0) == 1;
        }

        public static string SetHvciEnabled(bool enable)
        {
            string err = WriteReg(RegistryHive.LocalMachine,
                @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity",
                "Enabled", enable ? 1 : 0, RegistryValueKind.DWord);
            if (err != null) return (enable ? "启用" : "关闭") + " HVCI（内存完整性）失败: " + err;
            return (enable ? "已启用" : "已关闭") + "内存完整性 (HVCI)，重启电脑后生效（也可在 Windows 安全中心查看状态）。";
        }

        public static string EnableHvci()
        {
            return SetHvciEnabled(true);
        }

        public static string EnableEmulatorVirtualization()
        {
            int ec1, ec2, ec3;
            RunTool("bcdedit.exe", "/set hypervisorlaunchtype auto", 8000, out ec1);
            string o2 = RunTool("dism.exe", "/Online /Enable-Feature /FeatureName:VirtualMachinePlatform /All /NoRestart", 60000, out ec2);
            string o3 = RunTool("dism.exe", "/Online /Enable-Feature /FeatureName:HypervisorPlatform /All /NoRestart", 60000, out ec3);
            if (ec1 != 0 && ec2 != 0 && ec3 != 0)
                return "修复失败（需管理员权限）: " + o2;
            return "已启用虚拟机平台与 Windows 虚拟机监控程序平台（hypervisorlaunchtype=auto），请重启电脑生效。";
        }

        public static string EnableHyperVFull()
        {
            int ec1, ec2;
            RunTool("bcdedit.exe", "/set hypervisorlaunchtype auto", 8000, out ec1);
            string o2 = RunTool("dism.exe", "/Online /Enable-Feature /FeatureName:Microsoft-Hyper-V /All /NoRestart", 90000, out ec2);
            if (ec2 != 0 && ec2 != 3010)
                return "启用 Hyper-V 失败（家庭版可能不支持或需要管理员权限）: " + o2;
            return "已启用 Hyper-V 全部功能，重启电脑后生效。";
        }

        public static string EnablePlugAndPlay()
        {
            int ec1, ec2;
            RunTool("sc.exe", "config PlugPlay start= auto", 5000, out ec1);
            RunTool("sc.exe", "start PlugPlay", 5000, out ec2);
            RunTool("sc.exe", "config ShellHWDetection start= auto", 5000, out ec1);
            RunTool("sc.exe", "start ShellHWDetection", 5000, out ec2);
            return "已将即插即用（PlugPlay）与硬件检测服务设为自动并启动。";
        }

        public static string GetDepState()
        {
            int ec;
            string bcd = RunTool("bcdedit.exe", "/enum {current}", 5000, out ec);
            if (ec != 0 || string.IsNullOrEmpty(bcd)) return "未知";
            foreach (var line in bcd.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("nx", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2) return parts[parts.Length - 1];
                }
            }
            return "OptIn";
        }

        public static string SetDepEnabled(bool enable)
        {
            int ec;
            string mode = enable ? "OptIn" : "AlwaysOff";
            string o = RunTool("bcdedit.exe", "/set {current} nx " + mode, 8000, out ec);
            if (ec != 0) return (enable ? "启用" : "关闭") + " DEP 失败（需管理员权限）: " + o;
            return string.Format("已将 DEP（数据执行保护）设为 {0}，重启电脑后生效。", enable ? "OptIn（标准保护）" : "AlwaysOff（已关闭）");
        }

        public static string EnableDepOptIn()
        {
            return SetDepEnabled(true);
        }

        public static string SetCfgEnabled(bool enable)
        {
            int ec;
            string flag = enable ? "-Enable CFG" : "-Disable CFG";
            string o = RunTool("powershell.exe", "-NoProfile -Command \"Set-ProcessMitigation -System " + flag + "\"", 15000, out ec);
            if (ec != 0) return (enable ? "启用" : "关闭") + "控制流保护 (CFG) 失败: " + o;
            return (enable ? "已开启" : "已关闭") + "系统级控制流保护 (CFG)，重启电脑后生效。";
        }

        public static string EnableCfgSystem()
        {
            return SetCfgEnabled(true);
        }

        public static string RepairNetworkIcon()
        {
            string err = WriteReg(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\NlaSvc\Parameters\Internet",
                "EnableActiveProbing", 1, RegistryValueKind.DWord);
            if (err != null) return "修复失败: " + err;
            int ec;
            string[] svcs = { "NlaSvc", "netprofm", "Wcmsvc" };
            foreach (var s in svcs)
            {
                RunTool("sc.exe", "config " + s + " start= auto", 5000, out ec);
                RunTool("net.exe", "stop " + s + " /y", 8000, out ec);
                RunTool("net.exe", "start " + s, 8000, out ec);
            }
            return "已恢复网络状态主动探测并重启 NlaSvc / netprofm / Wcmsvc 服务。";
        }

        public static string SyncSystemTime()
        {
            int ec;
            RunTool("sc.exe", "config w32time start= auto", 5000, out ec);
            RunTool("net.exe", "start w32time", 8000, out ec);
            string res = RunTool("w32tm.exe", "/resync /force", 15000, out ec);
            if (ec != 0)
            {
                RunTool("w32tm.exe", "/config /manualpeerlist:\"ntp.aliyun.com time.windows.com\" /syncfromflags:manual /update", 8000, out ec);
                res = RunTool("w32tm.exe", "/resync /force", 15000, out ec);
            }
            return ec == 0 ? "系统时间同步成功。" : ("同步返回提示: " + res);
        }

        public static string ResetHostsFile()
        {
            try
            {
                string etc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc");
                string hostsPath = Path.Combine(etc, "hosts");
                string bakPath = hostsPath + ".bak." + DateTime.Now.ToString("yyyyMMddHHmmss");
                if (File.Exists(hostsPath))
                {
                    File.SetAttributes(hostsPath, FileAttributes.Normal);
                    File.Copy(hostsPath, bakPath, true);
                }
                string defaultHosts =
                    "# Copyright (c) 1993-2009 Microsoft Corp.\r\n" +
                    "# Default hosts file restored by ThunderControl\r\n" +
                    "#\r\n" +
                    "#      102.54.94.97     rhino.acme.com\r\n" +
                    "#      127.0.0.1       localhost\r\n" +
                    "#      ::1             localhost\r\n";
                File.WriteAllText(hostsPath, defaultHosts, new UTF8Encoding(false));
                DnsFlushResolverCache();
                return "已重置 hosts（原文件已备份至 " + Path.GetFileName(bakPath) + "）并刷新 DNS 缓存。";
            }
            catch (UnauthorizedAccessException)
            {
                return "重置 hosts 失败：需要管理员权限。";
            }
            catch (Exception ex)
            {
                return "重置 hosts 失败: " + ex.Message;
            }
        }

        public static string RebootToBios()
        {
            int ec;
            string o = RunTool("shutdown.exe", "/r /fw /t 0", 5000, out ec);
            if (ec != 0) return "无法重启进入 UEFI/BIOS（可能不支持或需管理员权限）: " + o;
            return "正在重启进入 BIOS/UEFI...";
        }

        public static List<PciInterruptInfo> ReadPciInterruptStatus()
        {
            var list = new List<PciInterruptInfo>();
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var pci = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\PCI", false))
                {
                    if (pci == null) return list;
                    foreach (var devId in pci.GetSubKeyNames())
                    {
                        using (var devKey = pci.OpenSubKey(devId, false))
                        {
                            if (devKey == null) continue;
                            foreach (var inst in devKey.GetSubKeyNames())
                            {
                                try
                                {
                                    using (var ik = devKey.OpenSubKey(inst, false))
                                    {
                                        if (ik == null) continue;
                                        string cguid = Convert.ToString(ik.GetValue("ClassGUID") ?? "").ToLowerInvariant();
                                        string clsLabel = null;
                                        if (cguid == "{4d36e968-e325-11ce-bfc1-08002be10318}") clsLabel = "Display (显卡)";
                                        else if (cguid == "{4d36e972-e325-11ce-bfc1-08002be10318}") clsLabel = "Net (网卡)";
                                        else if (cguid == "{4d36e97b-e325-11ce-bfc1-08002be10318}") clsLabel = "SCSI/NVMe (存储)";
                                        else if (cguid == "{4d36e96a-e325-11ce-bfc1-08002be10318}") clsLabel = "HDC (SATA)";
                                        else if (cguid == "{36fc9e60-c465-11cf-8056-444553540000}") clsLabel = "USB 控制器";
                                        else if (cguid == "{4d36e96c-e325-11ce-bfc1-08002be10318}") clsLabel = "MEDIA (音频)";
                                        if (clsLabel == null)
                                        {
                                            string rawDesc = Convert.ToString(ik.GetValue("DeviceDesc") ?? "");
                                            if (rawDesc.IndexOf("High Definition Audio", StringComparison.OrdinalIgnoreCase) >= 0)
                                                clsLabel = "Audio (音频)";
                                            else
                                                continue;
                                        }
                                        string desc = Convert.ToString(ik.GetValue("FriendlyName") ?? ik.GetValue("DeviceDesc") ?? devId);
                                        int semi = desc.IndexOf(';');
                                        if (semi >= 0 && semi + 1 < desc.Length) desc = desc.Substring(semi + 1).Trim();

                                        bool msi = false;
                                        string limit = "-";
                                        string policy = "默认";
                                        string affHex = "全部核心";

                                        using (var mk = ik.OpenSubKey(@"Device Parameters\Interrupt Management\MessageSignaledInterruptProperties", false))
                                        {
                                            if (mk != null)
                                            {
                                                object mv = mk.GetValue("MSISupported");
                                                if (mv != null) msi = Convert.ToInt32(mv) == 1;
                                                object lv = mk.GetValue("MessageNumberLimit");
                                                if (lv != null) limit = Convert.ToString(lv);
                                            }
                                        }
                                        using (var ak = ik.OpenSubKey(@"Device Parameters\Interrupt Management\Affinity Policy", false))
                                        {
                                            if (ak != null)
                                            {
                                                object pv = ak.GetValue("DevicePolicy");
                                                if (pv != null)
                                                {
                                                    int pNum = Convert.ToInt32(pv);
                                                    if (pNum == 0) policy = "默认";
                                                    else if (pNum == 1) policy = "全部就近";
                                                    else if (pNum == 2) policy = "单核固定";
                                                    else if (pNum == 3) policy = "全部核心";
                                                    else if (pNum == 4) policy = "指定核心";
                                                    else if (pNum == 5) policy = "分散全核";
                                                    else policy = "策略 " + pNum;
                                                }
                                                var av = ak.GetValue("AssignmentSetOverride") as byte[];
                                                if (av != null && av.Length > 0)
                                                    affHex = "0x" + BitConverter.ToString(av.Reverse().ToArray()).Replace("-", "");
                                            }
                                        }

                                        list.Add(new PciInterruptInfo
                                        {
                                            DeviceName = desc,
                                            Category = clsLabel,
                                            MsiSupported = msi,
                                            MessageLimit = limit,
                                            PolicyText = policy,
                                            AffinityHex = affHex
                                        });
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                }
            }
            catch { }

            return list.OrderBy(x => x.Category).ThenBy(x => x.DeviceName).ToList();
        }
    }
}
