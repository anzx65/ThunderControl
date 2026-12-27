using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace ThunderControl
{
    public enum PerformanceMode
    {
        HighPerformance = 0,
        Gaming = 1,
        Office = 2
    }

    public enum LedMode
    {
        Off = 0,
        Static = 1,
        Breathing = 3,
        Ambilight = 7
    }

    [DataContract]
    public sealed class FanCurveConfig
    {
        [DataMember] public int[] Temperatures { get; set; }
        [DataMember] public int[] CpuSpeeds { get; set; }
        [DataMember] public int[] GpuSpeeds { get; set; }
        [DataMember] public int[] SysSpeeds { get; set; }

        public static FanCurveConfig CreateDefault()
        {
            return new FanCurveConfig
            {
                Temperatures = new[] { 40, 50, 60, 68, 75, 82, 88, 95 },
                CpuSpeeds    = new[] { 30, 30, 40, 50, 60, 75, 88, 100 },
                GpuSpeeds    = new[] { 30, 30, 40, 50, 60, 75, 88, 100 },
                SysSpeeds    = new[] { 30, 30, 35, 45, 55, 70, 85, 100 }
            };
        }

        public void Normalize()
        {
            if (Temperatures == null || Temperatures.Length != 8)
                Temperatures = CreateDefault().Temperatures;
            if (CpuSpeeds == null || CpuSpeeds.Length != 8)
                CpuSpeeds = CreateDefault().CpuSpeeds;
            if (GpuSpeeds == null || GpuSpeeds.Length != 8)
                GpuSpeeds = CreateDefault().GpuSpeeds;
            if (SysSpeeds == null || SysSpeeds.Length != 8)
                SysSpeeds = CreateDefault().SysSpeeds;
        }
    }

    [DataContract]
    public sealed class LedConfig
    {
        [DataMember] public int Mode { get; set; }          // 0=Off, 1=Static, 3=Breathing, 7=Ambilight
        [DataMember] public int Brightness { get; set; }    // 0=5%, 1=50%, 2=100% (verified on ControlCenter 3.0.0.42 / SKU 56)
        [DataMember] public bool SyncAllZones { get; set; }
        [DataMember] public string Zone1Hex { get; set; }   // #RRGGBB
        [DataMember] public string Zone2Hex { get; set; }
        [DataMember] public string Zone3Hex { get; set; }
        [DataMember] public string LogoHex { get; set; }
        [DataMember] public string TrunkHex { get; set; }

        public static LedConfig CreateDefault()
        {
            return new LedConfig
            {
                Mode = (int)LedMode.Static,
                Brightness = 2,
                SyncAllZones = true,
                Zone1Hex = "#00D4FF",
                Zone2Hex = "#00D4FF",
                Zone3Hex = "#00D4FF",
                LogoHex  = "#00D4FF",
                TrunkHex = "#00D4FF"
            };
        }

        public static uint PackLedData(int mode, int brightness, string hexColor)
        {
            byte r = 0, g = 212, b = 255;
            TryParseHex(hexColor, out r, out g, out b);
            uint m = (uint)(Math.Max(0, Math.Min(15, mode)) & 0x0F);
            // ControlCenter 3.0.0.42 uses 3 brightness levels: 0=5%, 1=50%, 2=100%
            // Sending values > 2 causes some ECs (e.g. SKU 56) to flash once and turn off!
            uint br = (uint)Math.Max(0, Math.Min(2, brightness));
            return (m << 28) | (br << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        }

        public static bool TryParseHex(string hex, out byte r, out byte g, out byte b)
        {
            r = 0; g = 212; b = 255;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            string s = hex.Trim().TrimStart('#');
            if (s.Length != 6) return false;
            return byte.TryParse(s.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out r)
                && byte.TryParse(s.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out g)
                && byte.TryParse(s.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out b);
        }
    }

    [DataContract]
    public sealed class AppConfig
    {
        // === Core user-requested switches (ALL safe/off by default so we never hijack user's power plan!) ===
        [DataMember] public bool AutoApplyPowerPlanOnBoot { get; set; }
        [DataMember] public bool AutoSwitchOnPowerLineChange { get; set; }
        [DataMember] public bool SyncWindowsPowerPlanWithMode { get; set; }

        // Mode & Windows Power Plan mapping (stores user's chosen scheme GUID strings)
        [DataMember] public int CurrentMode { get; set; }
        [DataMember] public int BootTargetMode { get; set; }
        [DataMember] public int AcTargetMode { get; set; }
        [DataMember] public int DcTargetMode { get; set; }
        [DataMember] public bool ForceOfficeOnTypeC { get; set; }

        [DataMember] public string HighPerfPlanGuid { get; set; }
        [DataMember] public string GamingPlanGuid { get; set; }
        [DataMember] public string OfficePlanGuid { get; set; }

        // Hardware preferences
        [DataMember] public bool WinKeyLocked { get; set; }
        [DataMember] public bool CustomFanEnabled { get; set; }
        [DataMember] public bool FixedFanMode { get; set; }
        [DataMember] public int FixedCpuFanSpeed { get; set; }
        [DataMember] public int FixedGpuFanSpeed { get; set; }
        [DataMember] public int FixedSysFanSpeed { get; set; }
        [DataMember] public int FanHysteresisC { get; set; }
        [DataMember] public FanCurveConfig FanCurve { get; set; }
        [DataMember] public LedConfig Led { get; set; }

        // App behavior
        [DataMember] public bool StartWithWindows { get; set; }
        [DataMember] public bool MinimizeToTray { get; set; }
        [DataMember] public bool StartMinimizedToTray { get; set; }
        [DataMember] public bool ApplyHardwareModeOnBoot { get; set; }
        [DataMember] public bool AutoCheckUpdates { get; set; }
        [DataMember] public int PollIntervalMs { get; set; }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext ctx)
        {
            AutoCheckUpdates = true;
        }

        public static string ConfigDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "ThunderControl");
            }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(ConfigDir, "config.json"); }
        }

        public static AppConfig CreateDefault()
        {
            return new AppConfig
            {
                AutoApplyPowerPlanOnBoot = false,
                AutoSwitchOnPowerLineChange = false,
                SyncWindowsPowerPlanWithMode = false,
                ApplyHardwareModeOnBoot = false,
                CurrentMode = (int)PerformanceMode.Gaming,
                BootTargetMode = (int)PerformanceMode.Gaming,
                AcTargetMode = (int)PerformanceMode.Gaming,
                DcTargetMode = (int)PerformanceMode.Office,
                ForceOfficeOnTypeC = false,
                HighPerfPlanGuid = "a9932169-f1fb-4dff-9034-fe1c4ca1886e",
                GamingPlanGuid   = "653fbb7f-248b-41d0-aa49-03fabbfd5e8e",
                OfficePlanGuid   = "5da85d85-eb0c-4710-a805-6da8bbcf1f02",
                WinKeyLocked = false,
                CustomFanEnabled = false,
                FixedFanMode = false,
                FixedCpuFanSpeed = 60,
                FixedGpuFanSpeed = 60,
                FixedSysFanSpeed = 50,
                FanHysteresisC = 3,
                FanCurve = FanCurveConfig.CreateDefault(),
                Led = LedConfig.CreateDefault(),
                StartWithWindows = false,
                MinimizeToTray = true,
                StartMinimizedToTray = false,
                AutoCheckUpdates = true,
                PollIntervalMs = 1500
            };
        }

        public void Normalize()
        {
            if (FanCurve == null) FanCurve = FanCurveConfig.CreateDefault();
            FanCurve.Normalize();
            if (Led == null) Led = LedConfig.CreateDefault();
            if (Led.Mode == 6) Led.Mode = 7; // Migrate removed ColorfulCycle to smooth Ambilight
            if (Led.Mode != 0 && Led.Mode != 1 && Led.Mode != 3 && Led.Mode != 7) Led.Mode = 1;
            if (Led.Brightness < 0 || Led.Brightness > 2) Led.Brightness = 2;
            if (PollIntervalMs < 500 || PollIntervalMs > 10000) PollIntervalMs = 1500;
            if (FanHysteresisC < 0 || FanHysteresisC > 10) FanHysteresisC = 3;
            if (FixedCpuFanSpeed < 0 || FixedCpuFanSpeed > 100) FixedCpuFanSpeed = 60;
            if (FixedGpuFanSpeed < 0 || FixedGpuFanSpeed > 100) FixedGpuFanSpeed = 60;
            if (FixedSysFanSpeed < 0 || FixedSysFanSpeed > 100) FixedSysFanSpeed = 50;
            if (CurrentMode < 0 || CurrentMode > 2) CurrentMode = 1;
            if (BootTargetMode < 0 || BootTargetMode > 2) BootTargetMode = 1;
            if (AcTargetMode < 0 || AcTargetMode > 2) AcTargetMode = 1;
            if (DcTargetMode < 0 || DcTargetMode > 2) DcTargetMode = 2;
        }

        public static AppConfig Load()
        {
            try
            {
                if (!File.Exists(ConfigPath))
                    return CreateDefault();

                byte[] data = File.ReadAllBytes(ConfigPath);
                var ser = new DataContractJsonSerializer(typeof(AppConfig));
                using (var ms = new MemoryStream(data))
                {
                    var cfg = ser.ReadObject(ms) as AppConfig;
                    if (cfg == null) return CreateDefault();
                    cfg.Normalize();
                    return cfg;
                }
            }
            catch
            {
                return CreateDefault();
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                var ser = new DataContractJsonSerializer(typeof(AppConfig));
                using (var ms = new MemoryStream())
                {
                    using (var writer = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, true, true, "  "))
                    {
                        ser.WriteObject(writer, this);
                        writer.Flush();
                    }
                    File.WriteAllBytes(ConfigPath, ms.ToArray());
                }
            }
            catch
            {
                // Ignore transient write errors
            }
        }

        public string GetPlanGuidForMode(PerformanceMode mode)
        {
            switch (mode)
            {
                case PerformanceMode.HighPerformance: return HighPerfPlanGuid;
                case PerformanceMode.Gaming:          return GamingPlanGuid;
                case PerformanceMode.Office:          return OfficePlanGuid;
                default:                              return GamingPlanGuid;
            }
        }

        public void SetPlanGuidForMode(PerformanceMode mode, string guid)
        {
            switch (mode)
            {
                case PerformanceMode.HighPerformance: HighPerfPlanGuid = guid; break;
                case PerformanceMode.Gaming:          GamingPlanGuid = guid; break;
                case PerformanceMode.Office:          OfficePlanGuid = guid; break;
            }
        }
    }
}
