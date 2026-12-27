using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using Microsoft.Win32;

namespace ThunderControl
{
    public sealed class OfficialInstallStatus
    {
        public bool FolderExists;
        public bool DaemonRunning;
        public int DaemonPid;
        public bool UiRunning;
        public bool ServiceExists;
        public bool ScheduledTaskExists;
    }

    public static class SystemIntegration
    {
        private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "ThunderControl";
        private const string TaskName = "ThunderControl";

        public static bool IsAdministrator()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    var p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static int RunSchtasks(string args, out string output)
        {
            var psi = new ProcessStartInfo("schtasks.exe", args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (var p = Process.Start(psi))
            {
                string so = p.StandardOutput.ReadToEnd();
                string se = p.StandardError.ReadToEnd();
                p.WaitForExit(15000);
                output = (so + "\n" + se).Trim();
                return p.ExitCode;
            }
        }

        public static bool SetAutoStart(bool enable, out string error)
        {
            error = null;
            // Clean up legacy HKCU\Run entry (does not elevate on logon for requireAdministrator apps)
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null) key.DeleteValue(RunValueName, false);
                }
            }
            catch { }

            if (!enable)
            {
                string delOut;
                RunSchtasks("/Delete /TN \"" + TaskName + "\" /F", out delOut);
                return true;
            }

            if (!IsAdministrator())
            {
                error = "需要管理员权限才能注册免弹窗提权自启任务，请使用 ThunderControlElevator.exe。";
                return false;
            }

            string exe = Assembly.GetExecutingAssembly().Location;
            string workDir = Path.GetDirectoryName(exe);
            string userId = Environment.UserName;
            try
            {
                using (var id = WindowsIdentity.GetCurrent()) userId = id.Name;
            }
            catch { }

            string escUser = System.Security.SecurityElement.Escape(userId);
            string escExe = System.Security.SecurityElement.Escape(exe);
            string escDir = System.Security.SecurityElement.Escape(workDir);

            string xml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <RegistrationInfo><Description>ThunderControl Elevated Logon Startup</Description></RegistrationInfo>\r\n" +
                "  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + escUser + "</UserId><Delay>PT3S</Delay></LogonTrigger></Triggers>\r\n" +
                "  <Principals><Principal id=\"Author\"><UserId>" + escUser + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
                "  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Enabled>true</Enabled><AllowStartOnDemand>true</AllowStartOnDemand></Settings>\r\n" +
                "  <Actions Context=\"Author\"><Exec><Command>" + escExe + "</Command><Arguments>--tray</Arguments><WorkingDirectory>" + escDir + "</WorkingDirectory></Exec></Actions>\r\n" +
                "</Task>\r\n";

            string tempXml = Path.Combine(Path.GetTempPath(), "ThunderControl_Task_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                File.WriteAllText(tempXml, xml, System.Text.Encoding.Unicode);
                string outStr;
                int code = RunSchtasks("/Create /TN \"" + TaskName + "\" /XML \"" + tempXml + "\" /F", out outStr);
                if (code != 0)
                {
                    error = "创建计划任务失败: " + outStr;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(tempXml)) File.Delete(tempXml); } catch { }
            }
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                string outStr;
                return RunSchtasks("/Query /TN \"" + TaskName + "\"", out outStr) == 0;
            }
            catch { return false; }
        }

        public static OfficialInstallStatus DetectOfficialControlCenter()
        {
            var s = new OfficialInstallStatus();
            try
            {
                s.FolderExists = Directory.Exists(@"C:\Program Files (x86)\Leishen\ControlCenter");
                var daemons = Process.GetProcessesByName("ControlCenterDaemon");
                if (daemons.Length > 0)
                {
                    s.DaemonRunning = true;
                    s.DaemonPid = daemons[0].Id;
                }
                var uis = Process.GetProcessesByName("ControlCenter");
                s.UiRunning = (uis.Length > 0);
                foreach (var p in daemons) p.Dispose();
                foreach (var p in uis) p.Dispose();
            }
            catch { }
            return s;
        }

        public static void OpenProcessSafe(string fileName, string args = "")
        {
            try
            {
                var psi = new ProcessStartInfo(fileName, args) { UseShellExecute = true };
                Process.Start(psi);
            }
            catch { }
        }

        public static bool StopOfficialDaemon(out string message)
        {
            try
            {
                var procs = Process.GetProcessesByName("ControlCenterDaemon");
                if (procs.Length == 0)
                {
                    message = "官方 ControlCenterDaemon 当前未在运行";
                    return true;
                }
                int killed = 0;
                foreach (var p in procs)
                {
                    try { p.Kill(); p.WaitForExit(1500); killed++; } catch { }
                    finally { p.Dispose(); }
                }
                message = "已结束官方 ControlCenterDaemon（" + killed + " 个进程）";
                return killed > 0;
            }
            catch (Exception ex)
            {
                message = "结束失败（可能需要管理员权限）: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Toggles laptop webcam via built-in pnputil.exe using official Camera.ini HWIDs (VID_0408 fallback).
        /// Approach inspired by huangzhuoyue/LeishenCC CameraService.
        /// </summary>
        public static bool SetCameraEnabled(bool enable, out string message)
        {
            message = "";
            try
            {
                var hwids = new System.Collections.Generic.List<string>();
                string ini = @"C:\Program Files (x86)\Leishen\ControlCenter\Camera.ini";
                if (File.Exists(ini))
                {
                    foreach (var line in File.ReadAllLines(ini))
                    {
                        var t = line.Trim();
                        if (t.StartsWith("CAMERA", StringComparison.OrdinalIgnoreCase) && t.Contains("="))
                        {
                            var v = t.Substring(t.IndexOf('=') + 1).Trim();
                            if (v.Length > 8) hwids.Add(v.ToUpperInvariant());
                        }
                    }
                }
                if (hwids.Count == 0) hwids.Add(@"USB\VID_0408");

                string deviceId = null;
                using (var searcher = new System.Management.ManagementObjectSearcher("SELECT DeviceID FROM Win32_PnPEntity"))
                using (var col = searcher.Get())
                {
                    foreach (System.Management.ManagementObject o in col)
                    {
                        using (o)
                        {
                            string id = Convert.ToString(o["DeviceID"]);
                            if (string.IsNullOrEmpty(id)) continue;
                            string up = id.ToUpperInvariant();
                            foreach (var h in hwids)
                            {
                                if (up.Contains(h)) { deviceId = id; break; }
                            }
                            if (deviceId != null) break;
                        }
                    }
                }
                if (deviceId == null)
                {
                    message = "未找到匹配的摄像头设备";
                    return false;
                }
                var psi = new ProcessStartInfo("pnputil.exe")
                {
                    Arguments = (enable ? "/enable-device \"" : "/disable-device \"") + deviceId + "\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit(10000);
                    message = p.ExitCode == 0
                        ? (enable ? "摄像头已启用" : "摄像头已禁用")
                        : ("操作失败（可能需要管理员权限），退出码 " + p.ExitCode);
                    return p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                message = "摄像头切换异常: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Loads the embedded high-resolution ThunderControl.ico (with procedural fallback).
        /// </summary>
        public static Icon CreateAppIcon(int size = 32)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var s = asm.GetManifestResourceStream("ThunderControl.ico"))
                {
                    if (s != null)
                        return new Icon(s, new Size(size, size));
                }
            }
            catch { }

            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    var extracted = Icon.ExtractAssociatedIcon(exe);
                    if (extracted != null) return extracted;
                }
            }
            catch { }

            using (var bmp = new Bitmap(size, size))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                // Rounded dark badge
                float pad = size * 0.06f;
                float r = size * 0.24f;
                using (var path = CreateRoundedRect(pad, pad, size - pad * 2, size - pad * 2, r))
                using (var bg = new LinearGradientBrush(
                    new PointF(0, 0), new PointF(size, size),
                    Color.FromArgb(255, 16, 26, 44),
                    Color.FromArgb(255, 9, 14, 24)))
                using (var pen = new Pen(Color.FromArgb(220, 0, 212, 255), Math.Max(1.2f, size * 0.05f)))
                {
                    g.FillPath(bg, path);
                    g.DrawPath(pen, path);
                }

                // Thunderbolt polygon
                var bolt = new[]
                {
                    new PointF(size * 0.56f, size * 0.16f),
                    new PointF(size * 0.30f, size * 0.54f),
                    new PointF(size * 0.49f, size * 0.54f),
                    new PointF(size * 0.42f, size * 0.84f),
                    new PointF(size * 0.72f, size * 0.45f),
                    new PointF(size * 0.52f, size * 0.45f)
                };
                using (var boltBrush = new LinearGradientBrush(
                    new PointF(size * 0.3f, size * 0.16f),
                    new PointF(size * 0.7f, size * 0.84f),
                    Color.FromArgb(255, 0, 240, 255),
                    Color.FromArgb(255, 59, 130, 246)))
                {
                    g.FillPolygon(boltBrush, bolt);
                }

                IntPtr hIcon = bmp.GetHicon();
                return (Icon)Icon.FromHandle(hIcon).Clone();
            }
        }

        private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r)
        {
            float d = r * 2f;
            var path = new GraphicsPath();
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
