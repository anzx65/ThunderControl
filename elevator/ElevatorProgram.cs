using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace ThunderControlElevator
{
    public static class TaskHelper
    {
        public const string TaskName = "ThunderControl";
        public const string OfficialTaskName = @"\ControlCenter\ControlCenter";
        private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "ThunderControl";

        public static string MainExePath
        {
            get
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(dir, "ThunderControl.exe");
            }
        }

        public static bool IsAdmin()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static string CurrentUserId()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    return id.Name;
                }
            }
            catch { return Environment.UserName; }
        }

        private static int RunCmd(string file, string args, out string output)
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.Default,
                StandardErrorEncoding = Encoding.Default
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

        public static bool IsTaskInstalled(out string stateText)
        {
            string outStr;
            int code = RunCmd("schtasks.exe", "/Query /TN \"" + TaskName + "\" /FO LIST", out outStr);
            if (code != 0)
            {
                stateText = "未安装";
                return false;
            }
            foreach (var line in outStr.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("Status:", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("状态:", StringComparison.OrdinalIgnoreCase))
                {
                    stateText = "已安装（" + line.Substring(line.IndexOf(':') + 1).Trim() + "）";
                    return true;
                }
            }
            stateText = "已安装";
            return true;
        }

        public static bool IsOfficialTaskPresent(out string stateText)
        {
            string outStr;
            int code = RunCmd("schtasks.exe", "/Query /TN \"" + OfficialTaskName + "\" /FO LIST", out outStr);
            if (code != 0)
            {
                stateText = "未检测到";
                return false;
            }
            foreach (var line in outStr.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("Status:", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("状态:", StringComparison.OrdinalIgnoreCase))
                {
                    stateText = line.Substring(line.IndexOf(':') + 1).Trim();
                    return true;
                }
            }
            stateText = "存在";
            return true;
        }

        public static int OfficialDaemonPid()
        {
            try
            {
                var procs = Process.GetProcessesByName("ControlCenterDaemon");
                int pid = procs.Length > 0 ? procs[0].Id : 0;
                foreach (var p in procs) p.Dispose();
                return pid;
            }
            catch { return 0; }
        }

        public static bool InstallElevatedTask(string exePath, bool startMinimized, out string message)
        {
            if (!File.Exists(exePath))
            {
                message = "未找到主程序: " + exePath;
                return false;
            }
            if (!IsAdmin())
            {
                message = "需要管理员权限才能注册最高权限计划任务。";
                return false;
            }

            string userId = SecurityElement.Escape(CurrentUserId());
            string cmd = SecurityElement.Escape(exePath);
            string workDir = SecurityElement.Escape(Path.GetDirectoryName(exePath));
            string args = startMinimized ? "--tray" : "";

            // Laptop-safe Task Scheduler XML: HighestAvailable, never stopped on battery, no 72h limit
            string xml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <RegistrationInfo>\r\n" +
                "    <Description>ThunderControl - Elevated logon startup without UAC prompt</Description>\r\n" +
                "    <Author>ThunderControl</Author>\r\n" +
                "  </RegistrationInfo>\r\n" +
                "  <Triggers>\r\n" +
                "    <LogonTrigger>\r\n" +
                "      <Enabled>true</Enabled>\r\n" +
                "      <UserId>" + userId + "</UserId>\r\n" +
                "      <Delay>PT3S</Delay>\r\n" +
                "    </LogonTrigger>\r\n" +
                "  </Triggers>\r\n" +
                "  <Principals>\r\n" +
                "    <Principal id=\"Author\">\r\n" +
                "      <UserId>" + userId + "</UserId>\r\n" +
                "      <LogonType>InteractiveToken</LogonType>\r\n" +
                "      <RunLevel>HighestAvailable</RunLevel>\r\n" +
                "    </Principal>\r\n" +
                "  </Principals>\r\n" +
                "  <Settings>\r\n" +
                "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                "    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
                "    <StartWhenAvailable>true</StartWhenAvailable>\r\n" +
                "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
                "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
                "    <Enabled>true</Enabled>\r\n" +
                "    <Hidden>false</Hidden>\r\n" +
                "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                "    <Priority>5</Priority>\r\n" +
                "  </Settings>\r\n" +
                "  <Actions Context=\"Author\">\r\n" +
                "    <Exec>\r\n" +
                "      <Command>" + cmd + "</Command>\r\n" +
                (string.IsNullOrEmpty(args) ? "" : "      <Arguments>" + args + "</Arguments>\r\n") +
                "      <WorkingDirectory>" + workDir + "</WorkingDirectory>\r\n" +
                "    </Exec>\r\n" +
                "  </Actions>\r\n" +
                "</Task>\r\n";

            string tempXml = Path.Combine(Path.GetTempPath(), "ThunderControl_Task_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                File.WriteAllText(tempXml, xml, Encoding.Unicode);
                string outStr;
                int code = RunCmd("schtasks.exe", "/Create /TN \"" + TaskName + "\" /XML \"" + tempXml + "\" /F", out outStr);
                if (code != 0)
                {
                    message = "创建计划任务失败 (code " + code + "): " + outStr;
                    return false;
                }

                // Clean up legacy HKCU\Run entry so it doesn't launch twice
                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                    {
                        if (key != null) key.DeleteValue(RunValueName, false);
                    }
                }
                catch { }

                message = "已创建免弹窗提权自启任务「" + TaskName + "」\n下次登录 Windows 将以管理员权限静默启动到托盘。";
                return true;
            }
            catch (Exception ex)
            {
                message = "创建计划任务异常: " + ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(tempXml)) File.Delete(tempXml); } catch { }
            }
        }

        public static bool UninstallElevatedTask(out string message)
        {
            string outStr;
            int code = RunCmd("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F", out outStr);
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null) key.DeleteValue(RunValueName, false);
                }
            }
            catch { }

            if (code == 0)
            {
                message = "已卸载计划任务「" + TaskName + "」并清理旧自启项。";
                return true;
            }
            message = "任务不存在或移除失败: " + outStr;
            return false;
        }

        public static bool LaunchMainApp(bool showWindow, out string message)
        {
            string exe = MainExePath;
            if (!File.Exists(exe))
            {
                message = "未找到 " + exe;
                return false;
            }

            try
            {
                // Since ThunderControlElevator already runs elevated, direct Start inherits high integrity.
                var psi = new ProcessStartInfo(exe)
                {
                    Arguments = showWindow ? "" : "--tray",
                    WorkingDirectory = Path.GetDirectoryName(exe),
                    UseShellExecute = true,
                    Verb = IsAdmin() ? "" : "runas"
                };
                Process.Start(psi);
                message = showWindow ? "已以管理员权限启动 ThunderControl。" : "已以管理员权限启动 ThunderControl 到托盘。";
                return true;
            }
            catch (Exception ex)
            {
                message = "启动失败: " + ex.Message;
                return false;
            }
        }

        public static bool DisableOfficialTaskAndStopDaemon(out string message)
        {
            var sb = new StringBuilder();
            string outStr;
            int code = RunCmd("schtasks.exe", "/Change /TN \"" + OfficialTaskName + "\" /DISABLE", out outStr);
            sb.AppendLine(code == 0 ? "已禁用官方计划任务 " + OfficialTaskName : "官方计划任务禁用结果: " + outStr);

            int killed = 0;
            try
            {
                foreach (var p in Process.GetProcessesByName("ControlCenterDaemon"))
                {
                    try { p.Kill(); p.WaitForExit(1500); killed++; } catch { }
                    finally { p.Dispose(); }
                }
                sb.Append(killed > 0 ? "已结束官方 ControlCenterDaemon (" + killed + " 个进程)。" : "官方 ControlCenterDaemon 未在运行。");
            }
            catch (Exception ex)
            {
                sb.Append("结束官方守护失败: " + ex.Message);
            }
            message = sb.ToString().Trim();
            return true;
        }

        public static bool CreateDesktopShortcut(out string message)
        {
            try
            {
                string exe = MainExePath;
                if (!File.Exists(exe))
                {
                    message = "未找到 " + exe;
                    return false;
                }
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string lnk = Path.Combine(desktop, "ThunderControl.lnk");
                // Use WScript.Shell via COM reflection (zero extra DLL reference needed)
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type st = shortcut.GetType();
                st.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { exe });
                st.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(exe) });
                st.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { "ThunderControl 雷神控制中心轻量替代版" });
                st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
                message = "已创建桌面快捷方式: " + lnk;
                return true;
            }
            catch (Exception ex)
            {
                message = "创建快捷方式失败: " + ex.Message;
                return false;
            }
        }
    }

    public sealed class ElevatorWindow : Window
    {
        private readonly TextBlock _adminVal, _exeVal, _taskVal, _officialVal, _statusLog;
        private readonly Border _officialBtn;

        private static readonly Color BgBase   = Color.FromRgb(0x0B, 0x0F, 0x17);
        private static readonly Color BgCard   = Color.FromRgb(0x13, 0x1B, 0x29);
        private static readonly Color BgInput  = Color.FromRgb(0x0F, 0x16, 0x23);
        private static readonly Color BorderC  = Color.FromRgb(0x24, 0x32, 0x48);
        private static readonly Color TextPri  = Color.FromRgb(0xEC, 0xF2, 0xFA);
        private static readonly Color TextSec  = Color.FromRgb(0x94, 0xA3, 0xB8);
        private static readonly Color Cyan     = Color.FromRgb(0x00, 0xD4, 0xFF);
        private static readonly Color Emerald  = Color.FromRgb(0x10, 0xB9, 0x81);
        private static readonly Color Amber    = Color.FromRgb(0xF5, 0x9E, 0x0B);
        private static readonly Color Crimson  = Color.FromRgb(0xEF, 0x44, 0x44);

        public ElevatorWindow()
        {
            Title = "ThunderControl 提权与自启工具";
            Width = 560;
            Height = 470;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(BgBase);
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI, sans-serif");
            try
            {
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("ThunderControl.ico"))
                {
                    if (s != null)
                    {
                        var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                        var best = dec.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
                        if (best != null) { best.Freeze(); Icon = best; }
                    }
                }
            }
            catch { }

            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };

            // Header
            root.Children.Add(new TextBlock
            {
                Text = "ThunderControl 提权与自启工具",
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(TextPri)
            });
            root.Children.Add(new TextBlock
            {
                Text = "使用 Windows 原生任务计划程序（HighestAvailable）实现免弹窗管理员登录自启，无需安装官方控制中心，也不降低 WMI 安全权限。",
                FontSize = 12,
                Foreground = new SolidColorBrush(TextSec),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 16)
            });

            // Status card
            var statusGrid = new Grid();
            statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 4; i++) statusGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });

            _adminVal = AddStatusRow(statusGrid, 0, "当前权限:");
            _exeVal = AddStatusRow(statusGrid, 1, "主程序:");
            _taskVal = AddStatusRow(statusGrid, 2, "自启计划任务:");
            _officialVal = AddStatusRow(statusGrid, 3, "官方控制中心:");

            root.Children.Add(new Border
            {
                Background = new SolidColorBrush(BgCard),
                BorderBrush = new SolidColorBrush(BorderC),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 12, 16, 12),
                Child = statusGrid
            });

            // Action buttons
            var btnGrid = new Grid { Margin = new Thickness(0, 16, 0, 0) };
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            btnGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var installBtn = MakeButton("安装免弹窗自启任务", Cyan, true, () =>
            {
                string msg;
                TaskHelper.InstallElevatedTask(TaskHelper.MainExePath, true, out msg);
                Log(msg);
                RefreshStatus();
            });
            installBtn.Margin = new Thickness(0, 0, 6, 10);
            Grid.SetRow(installBtn, 0); Grid.SetColumn(installBtn, 0);
            btnGrid.Children.Add(installBtn);

            var launchBtn = MakeButton("立即以管理员启动", Emerald, false, () =>
            {
                string msg;
                TaskHelper.LaunchMainApp(true, out msg);
                Log(msg);
            });
            launchBtn.Margin = new Thickness(6, 0, 0, 10);
            Grid.SetRow(launchBtn, 0); Grid.SetColumn(launchBtn, 1);
            btnGrid.Children.Add(launchBtn);

            var scBtn = MakeButton("创建桌面快捷方式", Cyan, false, () =>
            {
                string msg;
                TaskHelper.CreateDesktopShortcut(out msg);
                Log(msg);
            });
            scBtn.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetRow(scBtn, 1); Grid.SetColumn(scBtn, 0);
            btnGrid.Children.Add(scBtn);

            var uninstBtn = MakeButton("卸载自启计划任务", Crimson, false, () =>
            {
                string msg;
                TaskHelper.UninstallElevatedTask(out msg);
                Log(msg);
                RefreshStatus();
            });
            uninstBtn.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetRow(uninstBtn, 1); Grid.SetColumn(uninstBtn, 1);
            btnGrid.Children.Add(uninstBtn);

            root.Children.Add(btnGrid);

            // Optional official daemon cleanup button
            _officialBtn = MakeButton("禁用官方计划任务并结束 ControlCenterDaemon", Amber, false, () =>
            {
                var ans = MessageBox.Show(
                    "这将禁用计划任务 \\ControlCenter\\ControlCenter 并结束当前运行的 ControlCenterDaemon 进程。\n不会卸载官方文件，以后可在任务计划程序中随时重新启用。\n\n确定继续？",
                    "切换确认", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (ans != MessageBoxResult.Yes) return;
                string msg;
                TaskHelper.DisableOfficialTaskAndStopDaemon(out msg);
                Log(msg);
                RefreshStatus();
            });
            _officialBtn.Margin = new Thickness(0, 12, 0, 0);
            root.Children.Add(_officialBtn);

            // Output log box
            _statusLog = new TextBlock
            {
                Text = "提示: 登录后将由计划任务静默提权启动到托盘；平时从托盘唤出无需再次 UAC。",
                FontSize = 11.5,
                Foreground = new SolidColorBrush(TextSec),
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI")
            };
            root.Children.Add(new Border
            {
                Background = new SolidColorBrush(BgInput),
                BorderBrush = new SolidColorBrush(BorderC),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 14, 0, 0),
                MinHeight = 68,
                Child = _statusLog
            });

            Content = root;
            RefreshStatus();
        }

        private TextBlock AddStatusRow(Grid g, int row, string label)
        {
            var l = new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(TextSec),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(l, row); Grid.SetColumn(l, 0);
            g.Children.Add(l);

            var v = new TextBlock
            {
                Text = "...",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(TextPri),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetRow(v, row); Grid.SetColumn(v, 1);
            g.Children.Add(v);
            return v;
        }

        private Border MakeButton(string text, Color accent, bool filled, Action onClick)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = filled ? Brushes.White : new SolidColorBrush(accent),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var normal = new SolidColorBrush(Color.FromArgb(filled ? (byte)215 : (byte)28, accent.R, accent.G, accent.B));
            var hover = new SolidColorBrush(Color.FromArgb(filled ? (byte)255 : (byte)58, accent.R, accent.G, accent.B));
            var b = new Border
            {
                Background = normal,
                BorderBrush = new SolidColorBrush(Color.FromArgb(filled ? (byte)255 : (byte)120, accent.R, accent.G, accent.B)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Cursor = Cursors.Hand,
                Child = tb
            };
            b.MouseEnter += (s, e) => b.Background = hover;
            b.MouseLeave += (s, e) => b.Background = normal;
            b.MouseLeftButtonUp += (s, e) => onClick();
            return b;
        }

        private void Log(string msg)
        {
            _statusLog.Text = DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
        }

        private void RefreshStatus()
        {
            bool admin = TaskHelper.IsAdmin();
            _adminVal.Text = admin ? "管理员 (Administrator)" : "普通用户（请以管理员运行）";
            _adminVal.Foreground = new SolidColorBrush(admin ? Emerald : Amber);

            bool exeOk = File.Exists(TaskHelper.MainExePath);
            _exeVal.Text = exeOk ? "已找到 ThunderControl.exe" : "缺失: " + TaskHelper.MainExePath;
            _exeVal.Foreground = new SolidColorBrush(exeOk ? Emerald : Crimson);

            string taskState;
            bool taskOk = TaskHelper.IsTaskInstalled(out taskState);
            _taskVal.Text = taskState;
            _taskVal.Foreground = new SolidColorBrush(taskOk ? Emerald : TextSec);

            string offState;
            bool offTask = TaskHelper.IsOfficialTaskPresent(out offState);
            int pid = TaskHelper.OfficialDaemonPid();
            if (pid > 0)
            {
                _officialVal.Text = "Daemon 运行中 (PID " + pid + ") · 任务: " + offState;
                _officialVal.Foreground = new SolidColorBrush(Amber);
                _officialBtn.Visibility = Visibility.Visible;
            }
            else if (offTask)
            {
                _officialVal.Text = "计划任务: " + offState + "（进程未运行）";
                _officialVal.Foreground = new SolidColorBrush(TextSec);
                _officialBtn.Visibility = Visibility.Visible;
            }
            else
            {
                _officialVal.Text = "未检测到残留";
                _officialVal.Foreground = new SolidColorBrush(Emerald);
                _officialBtn.Visibility = Visibility.Collapsed;
            }
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                string cmd = args[0].ToLowerInvariant();
                string msg;
                if (cmd == "--install")
                {
                    bool ok = TaskHelper.InstallElevatedTask(TaskHelper.MainExePath, true, out msg);
                    if (!ok) MessageBox.Show(msg, "ThunderControlElevator", MessageBoxButton.OK, MessageBoxImage.Error);
                    return ok ? 0 : 1;
                }
                if (cmd == "--uninstall")
                {
                    bool ok = TaskHelper.UninstallElevatedTask(out msg);
                    if (!ok) MessageBox.Show(msg, "ThunderControlElevator", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return ok ? 0 : 1;
                }
                if (cmd == "--launch")
                {
                    bool ok = TaskHelper.LaunchMainApp(true, out msg);
                    return ok ? 0 : 1;
                }
                if (cmd == "--run-now")
                {
                    bool ok = TaskHelper.InstallElevatedTask(TaskHelper.MainExePath, true, out msg);
                    if (ok) TaskHelper.LaunchMainApp(true, out msg);
                    return ok ? 0 : 1;
                }
            }

            var app = new Application();
            app.Run(new ElevatorWindow());
            return 0;
        }
    }
}
