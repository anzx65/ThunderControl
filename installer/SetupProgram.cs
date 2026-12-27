using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace ThunderControlSetup
{
    public static class SetupCore
    {
        public const string AppName = "ThunderControl";
        public const string AppVersion = "1.0.2";
        public const string TaskName = "ThunderControl";
        public const string OfficialTaskName = @"\ControlCenter\ControlCenter";
        private const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ThunderControl";
        private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

        public static string DefaultInstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ThunderControl"); }
        }

        private static string CurrentUserId()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent()) return id.Name;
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

        public static void StopRunningInstances(string processName)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(processName))
                {
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
        }

        public static bool IsOfficialPresent(out int daemonPid)
        {
            daemonPid = 0;
            try
            {
                var procs = Process.GetProcessesByName("ControlCenterDaemon");
                if (procs.Length > 0) daemonPid = procs[0].Id;
                foreach (var p in procs) p.Dispose();
                string tmp;
                bool hasTask = RunCmd("schtasks.exe", "/Query /TN \"" + OfficialTaskName + "\"", out tmp) == 0;
                return daemonPid > 0 || hasTask;
            }
            catch { return false; }
        }

        private static void ExtractResource(string resName, string destPath)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream(resName))
            {
                if (s == null) throw new InvalidOperationException("缺少内嵌资源: " + resName);
                using (var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    s.CopyTo(fs);
                }
            }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workDir, string args, string desc)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object sc = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type t = sc.GetType();
            t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { targetPath });
            t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
            if (!string.IsNullOrEmpty(args))
                t.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { args });
            t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc });
            t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }

        private static bool InstallLogonTask(string exePath, out string err)
        {
            err = null;
            string userId = SecurityElement.Escape(CurrentUserId());
            string cmd = SecurityElement.Escape(exePath);
            string workDir = SecurityElement.Escape(Path.GetDirectoryName(exePath));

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
                "      <Arguments>--tray</Arguments>\r\n" +
                "      <WorkingDirectory>" + workDir + "</WorkingDirectory>\r\n" +
                "    </Exec>\r\n" +
                "  </Actions>\r\n" +
                "</Task>\r\n";

            string tempXml = Path.Combine(Path.GetTempPath(), "TC_Task_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                File.WriteAllText(tempXml, xml, Encoding.Unicode);
                string outStr;
                int code = RunCmd("schtasks.exe", "/Create /TN \"" + TaskName + "\" /XML \"" + tempXml + "\" /F", out outStr);
                if (code != 0)
                {
                    err = outStr;
                    return false;
                }
                return true;
            }
            finally
            {
                try { if (File.Exists(tempXml)) File.Delete(tempXml); } catch { }
            }
        }

        public static bool PerformInstall(
            string installDir,
            bool createTask,
            bool createDesktopShortcut,
            bool createStartMenuShortcut,
            bool disableOfficial,
            bool launchAfter,
            Action<string> log)
        {
            try
            {
                log("正在停止已有 ThunderControl 进程...");
                StopRunningInstances("ThunderControl");
                StopRunningInstances("ThunderControlElevator");

                log("正在创建安装目录: " + installDir);
                Directory.CreateDirectory(installDir);

                string mainExe = Path.Combine(installDir, "ThunderControl.exe");
                string elevExe = Path.Combine(installDir, "ThunderControlElevator.exe");
                string uninstExe = Path.Combine(installDir, "Uninstall.exe");
                string readmePath = Path.Combine(installDir, "README.md");

                log("正在释放主程序与提权工具...");
                ExtractResource("ThunderControl.exe", mainExe);
                ExtractResource("ThunderControlElevator.exe", elevExe);
                ExtractResource("README.md", readmePath);

                // Copy self as Uninstall.exe (unless running directly from it)
                string selfPath = Process.GetCurrentProcess().MainModule.FileName;
                if (!string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(uninstExe), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(selfPath, uninstExe, true);
                }

                // Clean up legacy HKCU\Run entry
                try
                {
                    using (var rk = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                    {
                        if (rk != null) rk.DeleteValue("ThunderControl", false);
                    }
                }
                catch { }

                if (createTask)
                {
                    log("正在注册开机免弹窗提权自启任务...");
                    string err;
                    if (!InstallLogonTask(mainExe, out err))
                        log("警告: 计划任务创建失败 — " + err);
                    else
                        log("计划任务 ThunderControl 已注册（HighestAvailable）。");
                }

                if (createDesktopShortcut)
                {
                    string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "ThunderControl.lnk");
                    CreateShortcut(lnk, mainExe, installDir, "", "ThunderControl 雷神控制中心轻量替代版");
                    log("已创建桌面快捷方式。");
                }

                if (createStartMenuShortcut)
                {
                    string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "ThunderControl");
                    Directory.CreateDirectory(smDir);
                    CreateShortcut(Path.Combine(smDir, "ThunderControl.lnk"), mainExe, installDir, "", "ThunderControl");
                    CreateShortcut(Path.Combine(smDir, "提权与自启工具.lnk"), elevExe, installDir, "", "ThunderControlElevator");
                    CreateShortcut(Path.Combine(smDir, "卸载 ThunderControl.lnk"), uninstExe, installDir, "--uninstall", "卸载 ThunderControl");
                    log("已创建开始菜单快捷方式。");
                }

                // Standard Windows Apps & Features entry
                using (var key = Registry.LocalMachine.CreateSubKey(UninstallKeyPath))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayName", "ThunderControl (雷神控制中心轻量替代版)");
                        key.SetValue("DisplayVersion", AppVersion);
                        key.SetValue("Publisher", "ThunderControl");
                        key.SetValue("InstallLocation", installDir);
                        key.SetValue("DisplayIcon", mainExe);
                        key.SetValue("UninstallString", "\"" + uninstExe + "\" --uninstall");
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                        key.SetValue("EstimatedSize", 512, RegistryValueKind.DWord);
                    }
                }

                if (disableOfficial)
                {
                    log("正在禁用官方计划任务并结束 ControlCenterDaemon...");
                    string o;
                    RunCmd("schtasks.exe", "/Change /TN \"" + OfficialTaskName + "\" /DISABLE", out o);
                    StopRunningInstances("ControlCenterDaemon");
                }

                if (launchAfter)
                {
                    log("正在启动 ThunderControl...");
                    var psi = new ProcessStartInfo(mainExe)
                    {
                        WorkingDirectory = installDir,
                        UseShellExecute = true
                    };
                    Process.Start(psi);
                }

                log("安装完成！");
                return true;
            }
            catch (Exception ex)
            {
                log("安装失败: " + ex.Message);
                return false;
            }
        }

        public static bool PerformUninstall(bool removeConfig, Action<string> log)
        {
            try
            {
                string installDir = DefaultInstallDir;
                using (var key = Registry.LocalMachine.OpenSubKey(UninstallKeyPath, false))
                {
                    if (key != null)
                    {
                        var loc = key.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(loc)) installDir = loc;
                    }
                }

                log("正在停止 ThunderControl...");
                StopRunningInstances("ThunderControl");
                StopRunningInstances("ThunderControlElevator");

                log("正在移除计划任务...");
                string outStr;
                RunCmd("schtasks.exe", "/Delete /TN \"" + TaskName + "\" /F", out outStr);

                log("正在清理快捷方式与卸载信息...");
                string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "ThunderControl.lnk");
                try { if (File.Exists(desktopLnk)) File.Delete(desktopLnk); } catch { }

                string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "ThunderControl");
                try { if (Directory.Exists(smDir)) Directory.Delete(smDir, true); } catch { }

                try { Registry.LocalMachine.DeleteSubKeyTree(UninstallKeyPath, false); } catch { }
                try
                {
                    using (var rk = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                    {
                        if (rk != null) rk.DeleteValue("ThunderControl", false);
                    }
                }
                catch { }

                if (removeConfig)
                {
                    string cfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ThunderControl");
                    try { if (Directory.Exists(cfgDir)) Directory.Delete(cfgDir, true); } catch { }
                    log("已移除用户配置目录。");
                }

                // Delete files (schedule self-delete if Uninstall.exe is inside installDir)
                foreach (var fn in new[] { "ThunderControl.exe", "ThunderControlElevator.exe", "README.md" })
                {
                    string p = Path.Combine(installDir, fn);
                    try { if (File.Exists(p)) File.Delete(p); } catch { }
                }

                string self = Process.GetCurrentProcess().MainModule.FileName;
                if (self.StartsWith(installDir, StringComparison.OrdinalIgnoreCase))
                {
                    var psi = new ProcessStartInfo("cmd.exe", "/C timeout /T 2 /NOBREAK >nul & rmdir /S /Q \"" + installDir + "\"")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    Process.Start(psi);
                }
                else
                {
                    try { if (Directory.Exists(installDir)) Directory.Delete(installDir, true); } catch { }
                }

                log("卸载完成！");
                return true;
            }
            catch (Exception ex)
            {
                log("卸载失败: " + ex.Message);
                return false;
            }
        }
    }

    public sealed class SetupWindow : Window
    {
        private static readonly Color BgBase  = Color.FromRgb(0x0B, 0x0F, 0x17);
        private static readonly Color BgCard  = Color.FromRgb(0x13, 0x1B, 0x29);
        private static readonly Color BgInput = Color.FromRgb(0x0F, 0x16, 0x23);
        private static readonly Color BorderC = Color.FromRgb(0x24, 0x32, 0x48);
        private static readonly Color TextPri = Color.FromRgb(0xEC, 0xF2, 0xFA);
        private static readonly Color TextSec = Color.FromRgb(0x94, 0xA3, 0xB8);
        private static readonly Color Cyan    = Color.FromRgb(0x00, 0xD4, 0xFF);
        private static readonly Color Emerald = Color.FromRgb(0x10, 0xB9, 0x81);
        private static readonly Color Amber   = Color.FromRgb(0xF5, 0x9E, 0x0B);
        private static readonly Color Crimson = Color.FromRgb(0xEF, 0x44, 0x44);

        private TextBox _pathBox;
        private CheckBox _cbTask, _cbDesktop, _cbStartMenu, _cbDisableOfficial, _cbLaunch, _cbRemoveCfg;
        private TextBlock _logText;
        private Border _actionBtn;
        private bool _done;

        public SetupWindow(bool uninstallMode)
        {
            Title = uninstallMode ? "卸载 ThunderControl" : "ThunderControl 安装程序";
            Width = 560;
            Height = uninstallMode ? 360 : 520;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(BgBase);
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI, sans-serif");
            const string sbXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "<Setter Property='SnapsToDevicePixels' Value='true'/>" +
                "<Setter Property='OverridesDefaultStyle' Value='true'/>" +
                "<Setter Property='Background' Value='Transparent'/>" +
                "<Setter Property='Width' Value='10'/><Setter Property='MinWidth' Value='10'/>" +
                "<Setter Property='Margin' Value='0,4,2,4'/>" +
                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>" +
                "<Grid Background='Transparent'>" +
                "<Border x:Name='TrackBg' Width='6' CornerRadius='3' HorizontalAlignment='Center' Background='Transparent'/>" +
                "<Track x:Name='PART_Track' IsDirectionReversed='true'>" +
                "<Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Focusable='False' IsTabStop='False'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Focusable='False' IsTabStop='False'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>" +
                "<Track.Thumb><Thumb Cursor='Hand'><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Border Background='Transparent'><Border x:Name='ThumbPill' Width='4' CornerRadius='2' HorizontalAlignment='Center' Background='#994E6688'/></Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsMouseOver' Value='true'><Setter TargetName='ThumbPill' Property='Width' Value='6'/><Setter TargetName='ThumbPill' Property='CornerRadius' Value='3'/><Setter TargetName='ThumbPill' Property='Background' Value='#CC00D4FF'/></Trigger>" +
                "<Trigger Property='IsDragging' Value='true'><Setter TargetName='ThumbPill' Property='Width' Value='6'/><Setter TargetName='ThumbPill' Property='CornerRadius' Value='3'/><Setter TargetName='ThumbPill' Property='Background' Value='#FF00D4FF'/></Trigger>" +
                "</ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></Grid>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='true'><Setter TargetName='TrackBg' Property='Background' Value='#382F405C'/></Trigger></ControlTemplate.Triggers>" +
                "</ControlTemplate></Setter.Value></Setter></Style>";
            Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), (Style)System.Windows.Markup.XamlReader.Parse(sbXaml));
            try
            {
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("ThunderControl.ico"))
                {
                    if (s != null)
                    {
                        var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                        var best = System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.OrderByDescending(dec.Frames, f => f.PixelWidth));
                        if (best != null) { best.Freeze(); Icon = best; }
                    }
                }
            }
            catch { }

            var root = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };

            root.Children.Add(new TextBlock
            {
                Text = uninstallMode ? "卸载 ThunderControl" : "ThunderControl v1.0.2",
                FontSize = 21,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(TextPri)
            });
            root.Children.Add(new TextBlock
            {
                Text = uninstallMode
                    ? "将停止程序、删除计划任务、清理快捷方式与安装目录。"
                    : "雷神 / 广达控制中心轻量替代版 · 开机自动提权常驻，平时直接打开免 UAC 弹窗",
                FontSize = 12,
                Foreground = new SolidColorBrush(TextSec),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 16)
            });

            if (uninstallMode)
            {
                _cbRemoveCfg = MakeCheck("同时删除用户配置（%APPDATA%\\ThunderControl）", false);
                root.Children.Add(MakeCard(_cbRemoveCfg));

                _actionBtn = MakeBtn("开始卸载", Crimson, () =>
                {
                    if (_done) { Close(); return; }
                    bool ok = SetupCore.PerformUninstall(_cbRemoveCfg.IsChecked == true, AppendLog);
                    if (ok)
                    {
                        _done = true;
                        ((TextBlock)_actionBtn.Child).Text = "完成并关闭";
                        _actionBtn.Background = new SolidColorBrush(Emerald);
                    }
                });
                _actionBtn.Margin = new Thickness(0, 16, 0, 0);
                root.Children.Add(_actionBtn);
            }
            else
            {
                // Install path row
                var pathCard = new StackPanel();
                pathCard.Children.Add(new TextBlock { Text = "安装目录", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(TextSec), Margin = new Thickness(0, 0, 0, 6) });
                var pathGrid = new Grid();
                pathGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                pathGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                _pathBox = new TextBox
                {
                    Text = SetupCore.DefaultInstallDir,
                    Background = new SolidColorBrush(BgInput),
                    Foreground = new SolidColorBrush(TextPri),
                    BorderBrush = new SolidColorBrush(BorderC),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 7, 10, 7),
                    FontSize = 12.5,
                    CaretBrush = new SolidColorBrush(Cyan)
                };
                pathGrid.Children.Add(_pathBox);

                var browseBtn = MakeBtn("浏览...", Cyan, () =>
                {
                    using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
                    {
                        dlg.SelectedPath = _pathBox.Text;
                        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                            _pathBox.Text = Path.Combine(dlg.SelectedPath, "ThunderControl");
                    }
                }, false);
                browseBtn.Margin = new Thickness(8, 0, 0, 0);
                browseBtn.Padding = new Thickness(14, 7, 14, 7);
                Grid.SetColumn(browseBtn, 1);
                pathGrid.Children.Add(browseBtn);
                pathCard.Children.Add(pathGrid);
                root.Children.Add(MakeCard(pathCard));

                // Options card
                var opts = new StackPanel();
                _cbTask = MakeCheck("注册开机自动提权计划任务（登录后免 UAC 弹窗静默启动到托盘）", true);
                _cbDesktop = MakeCheck("创建桌面快捷方式", true);
                _cbStartMenu = MakeCheck("创建开始菜单快捷方式", true);
                _cbLaunch = MakeCheck("安装完成后立即启动 ThunderControl", true);

                opts.Children.Add(_cbTask);
                opts.Children.Add(_cbDesktop);
                opts.Children.Add(_cbStartMenu);

                int offPid;
                if (SetupCore.IsOfficialPresent(out offPid))
                {
                    string lbl = offPid > 0
                        ? "禁用官方 \\ControlCenter\\ControlCenter 任务并结束 ControlCenterDaemon (PID " + offPid + ")"
                        : "禁用官方 \\ControlCenter\\ControlCenter 登录自启任务（避免覆盖电源计划）";
                    _cbDisableOfficial = MakeCheck(lbl, false, Amber);
                    opts.Children.Add(_cbDisableOfficial);
                }

                opts.Children.Add(_cbLaunch);
                var optsCard = MakeCard(opts);
                optsCard.Margin = new Thickness(0, 12, 0, 0);
                root.Children.Add(optsCard);

                _actionBtn = MakeBtn("开始安装", Cyan, () =>
                {
                    if (_done) { Close(); return; }
                    string dir = (_pathBox.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(dir))
                    {
                        AppendLog("请选择有效的安装目录。");
                        return;
                    }
                    bool ok = SetupCore.PerformInstall(
                        dir,
                        _cbTask.IsChecked == true,
                        _cbDesktop.IsChecked == true,
                        _cbStartMenu.IsChecked == true,
                        _cbDisableOfficial != null && _cbDisableOfficial.IsChecked == true,
                        _cbLaunch.IsChecked == true,
                        AppendLog);
                    if (ok)
                    {
                        _done = true;
                        ((TextBlock)_actionBtn.Child).Text = "完成并关闭";
                        _actionBtn.Background = new SolidColorBrush(Emerald);
                        _actionBtn.BorderBrush = new SolidColorBrush(Emerald);
                    }
                });
                _actionBtn.Margin = new Thickness(0, 16, 0, 0);
                root.Children.Add(_actionBtn);
            }

            // Log output
            _logText = new TextBlock
            {
                Text = uninstallMode ? "准备就绪。" : "提示: 本安装包默认不会修改你的 Windows 电源计划。",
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
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 14, 0, 0),
                Height = 82,
                Child = new ScrollViewer { Content = _logText, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            });

            Content = root;
        }

        private void AppendLog(string msg)
        {
            _logText.Text = (_logText.Text.Length > 0 ? _logText.Text + "\n" : "") + DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
        }

        private static Border MakeCard(UIElement child)
        {
            return new Border
            {
                Background = new SolidColorBrush(BgCard),
                BorderBrush = new SolidColorBrush(BorderC),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 13, 16, 13),
                Child = child
            };
        }

        private static CheckBox MakeCheck(string text, bool isChecked, Color? fgColor = null)
        {
            return new CheckBox
            {
                Content = new TextBlock
                {
                    Text = text,
                    FontSize = 12.5,
                    Foreground = new SolidColorBrush(fgColor ?? TextPri),
                    TextWrapping = TextWrapping.Wrap
                },
                IsChecked = isChecked,
                Margin = new Thickness(0, 5, 0, 5),
                VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        private static Border MakeBtn(string text, Color accent, Action onClick, bool filled = true)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = filled ? Brushes.White : new SolidColorBrush(accent),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var normal = new SolidColorBrush(Color.FromArgb(filled ? (byte)220 : (byte)28, accent.R, accent.G, accent.B));
            var hover = new SolidColorBrush(Color.FromArgb(filled ? (byte)255 : (byte)55, accent.R, accent.G, accent.B));
            var b = new Border
            {
                Background = normal,
                BorderBrush = new SolidColorBrush(accent),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 10, 16, 10),
                Cursor = Cursors.Hand,
                Child = tb
            };
            b.MouseEnter += (s, e) => b.Background = hover;
            b.MouseLeave += (s, e) => b.Background = normal;
            b.MouseLeftButtonUp += (s, e) => onClick();
            return b;
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool uninstall = false;
            bool silent = false;
            if (args != null)
            {
                foreach (var a in args)
                {
                    if (string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase)) uninstall = true;
                    if (string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase)) silent = true;
                }
            }

            if (silent)
            {
                bool ok = uninstall
                    ? SetupCore.PerformUninstall(false, _ => { })
                    : SetupCore.PerformInstall(SetupCore.DefaultInstallDir, true, true, true, false, false, _ => { });
                return ok ? 0 : 1;
            }

            var app = new Application();
            app.Run(new SetupWindow(uninstall));
            return 0;
        }
    }
}
