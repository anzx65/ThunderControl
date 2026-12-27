using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ThunderControl
{
    public sealed class PowerSchemeInfo
    {
        public Guid Guid { get; set; }
        public string Name { get; set; }
        public bool IsActive { get; set; }

        public string GuidString { get { return Guid.ToString().ToLowerInvariant(); } }
        public string DisplayText { get { return IsActive ? Name + "  [当前]" : Name; } }

        public override string ToString()
        {
            return DisplayText;
        }
    }

    /// <summary>
    /// Direct PowrProf.dll wrapper — reads all installed Windows power plans dynamically
    /// and ONLY modifies the active scheme when the user explicitly requests it or enables a toggle.
    /// </summary>
    public static class PowerManager
    {
        private const int ACCESS_SCHEME = 16;
        private const uint ERROR_SUCCESS = 0;

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint PowerGetActiveScheme(IntPtr UserRootPowerKey, out IntPtr ActivePolicyGuid);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint PowerSetActiveScheme(IntPtr UserRootPowerKey, ref Guid SchemeGuid);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint PowerEnumerate(
            IntPtr RootPowerKey,
            IntPtr SchemeGuid,
            IntPtr SubGroupOfPowerSettingsGuid,
            int AccessFlags,
            uint Index,
            byte[] Buffer,
            ref uint BufferSize);

        [DllImport("powrprof.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint PowerReadFriendlyName(
            IntPtr RootPowerKey,
            ref Guid SchemeGuid,
            IntPtr SubGroupOfPowerSettingsGuid,
            IntPtr PowerSettingGuid,
            byte[] Buffer,
            ref uint BufferSize);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static Guid GetActiveSchemeGuid()
        {
            IntPtr ptr = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out ptr) == ERROR_SUCCESS && ptr != IntPtr.Zero)
                {
                    return (Guid)Marshal.PtrToStructure(ptr, typeof(Guid));
                }
            }
            catch { }
            finally
            {
                if (ptr != IntPtr.Zero) LocalFree(ptr);
            }
            return Guid.Empty;
        }

        public static string ReadSchemeName(Guid guid)
        {
            uint size = 0;
            try
            {
                PowerReadFriendlyName(IntPtr.Zero, ref guid, IntPtr.Zero, IntPtr.Zero, null, ref size);
                if (size == 0 || size > 4096) size = 512;
                var buf = new byte[size];
                uint res = PowerReadFriendlyName(IntPtr.Zero, ref guid, IntPtr.Zero, IntPtr.Zero, buf, ref size);
                if (res == ERROR_SUCCESS)
                {
                    string s = System.Text.Encoding.Unicode.GetString(buf).TrimEnd('\0');
                    if (!string.IsNullOrWhiteSpace(s)) return s;
                }
            }
            catch { }
            return guid.ToString();
        }

        public static List<PowerSchemeInfo> GetAllSchemes()
        {
            var list = new List<PowerSchemeInfo>();
            Guid active = GetActiveSchemeGuid();
            var buf = new byte[16];
            uint index = 0;

            while (index < 64)
            {
                uint size = (uint)buf.Length;
                uint res = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ACCESS_SCHEME, index, buf, ref size);
                if (res != ERROR_SUCCESS) break;
                var g = new Guid(buf);
                list.Add(new PowerSchemeInfo
                {
                    Guid = g,
                    Name = ReadSchemeName(g),
                    IsActive = (g == active)
                });
                index++;
            }

            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        public static bool SetActiveScheme(string guidStr, out string message)
        {
            Guid g;
            if (string.IsNullOrWhiteSpace(guidStr) || !Guid.TryParse(guidStr, out g))
            {
                message = "无效的电源计划 GUID";
                return false;
            }
            return SetActiveScheme(g, out message);
        }

        public static bool SetActiveScheme(Guid guid, out string message)
        {
            try
            {
                uint res = PowerSetActiveScheme(IntPtr.Zero, ref guid);
                if (res == ERROR_SUCCESS)
                {
                    message = "已切换 Windows 电源计划: " + ReadSchemeName(guid);
                    return true;
                }
                message = "切换 Windows 电源计划失败 (错误码: " + res + ")";
                return false;
            }
            catch (Exception ex)
            {
                message = "切换 Windows 电源计划异常: " + ex.Message;
                return false;
            }
        }

        public static string GetModeDisplayName(PerformanceMode mode)
        {
            switch (mode)
            {
                case PerformanceMode.HighPerformance: return "狂暴高性能";
                case PerformanceMode.Gaming:          return "均衡游戏";
                case PerformanceMode.Office:          return "静音办公";
                default:                              return "均衡游戏";
            }
        }
    }
}
