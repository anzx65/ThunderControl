using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace ThunderControl
{
    public sealed class MainWindow : Window
    {
        private readonly AppConfig _cfg;
        private readonly WmiHardware _wmi;
        private readonly TelemetryCollector _telemetry;
        private readonly FanController _fan;
        private readonly DispatcherTimer _pollTimer;
        private readonly List<string> _logs = new List<string>();
        private readonly bool _startInTray;
        private readonly System.Threading.EventWaitHandle _showEvent;
        private volatile bool _ipcStopping;

        private Forms.NotifyIcon _trayIcon;
        private Forms.ToolStripMenuItem _trayAutoPlanItem;
        private Forms.ToolStripMenuItem _trayWinKeyItem;
        private Icon _appIcon;
        private bool _forceExit;
        private bool _lastAcState;
        private bool _hasAcState;

        // Shell chrome & nav
        private readonly Dictionary<int, Border> _navItems = new Dictionary<int, Border>();
        private readonly Dictionary<int, UIElement> _pages = new Dictionary<int, UIElement>();
        private ContentPresenter _pageHost;
        private Border _connBadge;
        private TextBlock _connBadgeText;
        private int _currentPage = 0;
        private Border _conflictBanner;
        private TextBlock _conflictText;

        // Dashboard controls
        private RingGauge _cpuGauge, _gpuGauge, _ramGauge;
        private SparklineChart _cpuChart, _gpuChart, _ramChart;
        private TextBlock _cpuChartMeta, _gpuChartMeta, _ramChartMeta;
        private TextBlock _sysTempText, _activePlanPill, _powerSourceText, _toastText, _fanRpmText;
        private Border _toastBar;
        private DispatcherTimer _toastTimer;
        private readonly Dictionary<PerformanceMode, Border> _modeCards = new Dictionary<PerformanceMode, Border>();
        private ModernToggle _dashAutoBootToggle, _dashWinKeyToggle;

        // Power page controls
        private ModernToggle _pwrAutoBootToggle, _pwrAcDcToggle, _pwrSyncToggle, _pwrBootHwToggle, _pwrTypeCToggle;
        private ComboBox _bootModeBox, _acModeBox, _dcModeBox;
        private ComboBox _planHighBox, _planGameBox, _planOfficeBox;
        private TextBlock _pwrCurrentPlanLabel;
        private List<PowerSchemeInfo> _schemes = new List<PowerSchemeInfo>();
        private bool _suppressPowerEvents;

        // Fan page controls
        private ModernToggle _fanEnableToggle, _fanFixedToggle;
        private FanCurveEditor _curveEditor;
        private int _selectedFanTab = 0; // 0=CPU, 1=GPU, 2=SYS
        private readonly Border[] _fanTabBtns = new Border[3];
        private StackPanel _curvePanel, _fixedPanel;
        private Slider _fixedCpuSlider, _fixedGpuSlider, _fixedSysSlider, _hystSlider;
        private TextBlock _fixedCpuVal, _fixedGpuVal, _fixedSysVal, _hystVal, _fanTargetText;
        private Border _maxBoostBtn;

        // LED page controls
        private ModernToggle _ledSyncToggle;
        private readonly Border[] _ledPreviewZones = new Border[5];
        private readonly Border[] _ledModeBtns = new Border[4];
        private readonly int[] _ledModeCodes = { 0, 1, 3, 7 };
        private readonly string[] _ledModeNames = { "关闭", "常亮", "呼吸", "氛围灯" };
        private Slider _ledBrightSlider, _ledRSlider, _ledGSlider, _ledBSlider;
        private TextBlock _ledBrightVal, _ledHexVal, _ledStatusText;
        private DispatcherTimer _ledDebounceTimer;
        private readonly object _ledWorkerLock = new object();
        private LedConfig _pendingLedSnapshot;
        private bool _pendingLedForce;
        private bool _pendingLedToast;
        private bool _ledWorkerBusy;
        private int _selectedLedZone = 0; // 0=KB1,1=KB2,2=KB3,3=Logo,4=Trunk
        private readonly Border[] _ledZoneBtns = new Border[5];
        private bool _suppressLedEvents;

        // Optimize page controls
        private int _optSelectedTab = 0;
        private readonly Border[] _optTabBtns = new Border[8];
        private readonly UIElement[] _optTabPanels = new UIElement[8];
        private ContentPresenter _optTabHost;
        private List<OptTweakInfo> _optTweaks = new List<OptTweakInfo>();
        private readonly Dictionary<string, ModernToggle> _optToggles = new Dictionary<string, ModernToggle>();
        private TextBlock _optBackupBadge, _optRamText, _optRamResultText, _optCleanSummaryText, _optDnsText, _optDnsBenchText, _optTaskHintText, _optMouseRateText, _optRuntimeSummaryText;
        private StackPanel _optCleanListPanel, _optStartupListPanel, _optRuntimeListPanel;
        private List<CleanupItemInfo> _optCleanupItems = new List<CleanupItemInfo>();
        private List<StartupItemInfo> _optStartupItems = new List<StartupItemInfo>();
        private List<RuntimeItemInfo> _optRuntimeItems = new List<RuntimeItemInfo>();
        private ComboBox _optDnsBox, _optFeedbackBox, _optMouseRateBox;
        private bool _optBusy;
        private bool _optLoadedOnce;
        private bool _suppressOptEvents;

        // Settings page controls
        private TextBlock _diagText, _logBox, _updateStatusText;
        private ModernToggle _autoStartToggle, _minToTrayToggle, _autoUpdateToggle;
        private ComboBox _pollBox;
        private TextBlock _ddsInfoText, _hsrInfoText;
        private readonly Border[] _ddsModeBtns = new Border[3];

        public MainWindow(bool startInTray, System.Threading.EventWaitHandle showEvent = null)
        {
            _startInTray = startInTray;
            _showEvent = showEvent;
            _cfg = AppConfig.Load();
            _cfg.StartWithWindows = SystemIntegration.IsAutoStartEnabled();
            _wmi = new WmiHardware();
            _telemetry = new TelemetryCollector();
            _fan = new FanController();

            _wmi.LogMessage += AppendLog;
            _wmi.HardwareEvent += OnWmiHardwareEvent;
            _fan.StatusMessage += msg => { AppendLog(msg); Dispatcher.BeginInvoke(new Action(() => ShowToast(msg))); };

            Title = "ThunderControl";
            Width = 1040;
            Height = 700;
            MinWidth = 900;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            ResizeMode = ResizeMode.CanResize;
            Background = Theme.BgBase;
            FontFamily = Theme.UiFont;
            ApplyWindowIcon();

            ApplyDarkStyles();

            // WindowChrome for clean native resize + snap without old white title bar
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 44,
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = new Thickness(5),
                UseAeroCaptionButtons = false
            });

            BuildShell();
            InitTrayIcon();

            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_cfg.PollIntervalMs) };
            _pollTimer.Tick += (s, e) => OnPollTick();

            SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;

            Loaded += OnWindowLoaded;
            Closing += OnWindowClosing;
            StateChanged += OnWindowStateChanged;
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            // Initial power plan list & WMI connection
            RefreshPowerSchemes();
            ReconnectWmi(true);

            // Auto-elevate seamlessly on open ONLY when WMI access is denied and we aren't admin yet.
            // (When the logon elevated task is running, double-clicking ThunderControl wakes it via IPC with ZERO UAC!)
            if (!_wmi.IsConnected && !SystemIntegration.IsAdministrator() && !Program.AlreadyTriedElevate)
            {
                string err = _wmi.LastError ?? "";
                if (err.Contains("拒绝") || err.Contains("Access") || err.Contains("denied"))
                {
                    if (Program.TryRelaunchElevated(_startInTray))
                    {
                        _forceExit = true;
                        Close();
                        return;
                    }
                }
            }

            StartShowSignalListener();

            // Apply boot policies ONLY when user toggled them on!
            ApplyStartupPolicies();

            // Sync UI controls from config
            SyncAllControlsFromConfig();
            RefreshOfficialConflictBanner();
            OnPollTick();
            _pollTimer.Start();

            if (_startInTray)
            {
                ShowInTaskbar = false;
                WindowState = WindowState.Minimized;
                Hide();
            }

            // Silent background GitHub Releases update check (3s after launch)
            if (_cfg.AutoCheckUpdates)
            {
                var delay = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                delay.Tick += (s2, e2) =>
                {
                    delay.Stop();
                    RunUpdateCheck(false);
                };
                delay.Start();
            }
        }

        private void RunUpdateCheck(bool manual)
        {
            if (manual && _updateStatusText != null)
            {
                _updateStatusText.Text = "正在检查 GitHub 最新版本...";
                _updateStatusText.Foreground = Theme.Cyan;
            }

            UpdateChecker.CheckAsync((info, err) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (info == null)
                    {
                        string msg = err ?? "检查更新失败";
                        AppendLog("版本检测: " + msg);
                        if (_updateStatusText != null)
                        {
                            _updateStatusText.Text = "当前版本 " + UpdateChecker.GetCurrentVersionString() + " · " + msg;
                            _updateStatusText.Foreground = Theme.Amber;
                        }
                        if (manual) ShowToast(msg);
                        return;
                    }

                    if (info.HasUpdate)
                    {
                        string found = "发现新版本 " + info.TagName + "（当前 " + UpdateChecker.GetCurrentVersionString() + "）";
                        AppendLog("版本检测: " + found);
                        if (_updateStatusText != null)
                        {
                            _updateStatusText.Text = found;
                            _updateStatusText.Foreground = Theme.Cyan;
                        }
                        // Show update prompt dialog asking user whether to update
                        var dlg = new UpdateDialog(info);
                        if (IsVisible) dlg.Owner = this;
                        dlg.ShowDialog();
                        if (dlg.ShouldExitForUpdate)
                        {
                            _forceExit = true;
                            Close();
                        }
                    }
                    else
                    {
                        string latest = "已是最新版本（" + UpdateChecker.GetCurrentVersionString() + "）";
                        AppendLog("版本检测: " + latest);
                        if (_updateStatusText != null)
                        {
                            _updateStatusText.Text = latest;
                            _updateStatusText.Foreground = Theme.Emerald;
                        }
                        if (manual) ShowToast(latest);
                    }
                }));
            });
        }

        private void StartShowSignalListener()
        {
            if (_showEvent == null) return;
            _ipcStopping = false;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                while (!_ipcStopping)
                {
                    try
                    {
                        if (_showEvent.WaitOne(500) && !_ipcStopping)
                        {
                            Dispatcher.BeginInvoke(new Action(RestoreFromTray));
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            });
        }

        private void ApplyStartupPolicies()
        {
            var ps = Forms.SystemInformation.PowerStatus;
            _lastAcState = (ps.PowerLineStatus == Forms.PowerLineStatus.Online);
            _hasAcState = true;

            if (_cfg.ApplyHardwareModeOnBoot && _wmi.IsConnected)
            {
                var target = (PerformanceMode)_cfg.BootTargetMode;
                _wmi.SetPowerMode(target);
                _cfg.CurrentMode = (int)target;
                AppendLog("已按设置开机应用 EC/WMI 模式: " + PowerManager.GetModeDisplayName(target));
            }
            else
            {
                AppendLog("开机未修改 EC/WMI 性能模式（开关已关闭）");
            }

            if (_cfg.AutoApplyPowerPlanOnBoot)
            {
                var targetMode = (PerformanceMode)_cfg.BootTargetMode;
                if (_cfg.ForceOfficeOnTypeC && _wmi.IsConnected && _wmi.DetectTypeCAdapter())
                {
                    targetMode = PerformanceMode.Office;
                }
                string guid = _cfg.GetPlanGuidForMode(targetMode);
                string msg;
                PowerManager.SetActiveScheme(guid, out msg);
                AppendLog("开机自动电源计划: " + msg);
            }
            else
            {
                Guid cur = PowerManager.GetActiveSchemeGuid();
                AppendLog("已跳过开机修改电源计划（保留当前方案: " + PowerManager.ReadSchemeName(cur) + "）");
            }

            if (_cfg.CustomFanEnabled)
            {
                AppendLog("已启用自定义风扇温控");
            }
        }

        private void OnSystemPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.StatusChange) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var ps = Forms.SystemInformation.PowerStatus;
                bool isAc = (ps.PowerLineStatus == Forms.PowerLineStatus.Online);
                if (_hasAcState && isAc == _lastAcState) return;
                _lastAcState = isAc;
                _hasAcState = true;

                if (!_cfg.AutoSwitchOnPowerLineChange)
                {
                    AppendLog("检测到电源状态变化 (" + (isAc ? "AC 接入" : "电池供电") + ")，未自动切换模式（开关已关闭）");
                    return;
                }

                var target = isAc ? (PerformanceMode)_cfg.AcTargetMode : (PerformanceMode)_cfg.DcTargetMode;
                if (isAc && _cfg.ForceOfficeOnTypeC && _wmi.IsConnected && _wmi.DetectTypeCAdapter())
                {
                    target = PerformanceMode.Office;
                }
                SetPerformanceMode(target, "电源状态变化自动切换");
            }));
        }

        private void OnWmiHardwareEvent(object sender, WmiEventArgs e)
        {
            if (e == null || e.EventBytes == null || e.EventBytes.Length < 9) return;
            byte[] b = e.EventBytes;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                AppendLog("GMC_WMIEvent: " + BitConverter.ToString(b, 0, Math.Min(10, b.Length)));
                // Byte mapping verified from LeishenCC & official daemon:
                // [7]=Performance key, [8]=ControlCenter key, [6]=Camera (1=on,2=off), [0]=KB backlight brightness
                if (b[7] != 0)
                {
                    _wmi.ClearEvent(2);
                    // Official cycle order: 2(Office) -> 1(Gaming) -> 0(HighPerf) -> 2(Office)
                    int next = _cfg.CurrentMode != 0 ? _cfg.CurrentMode - 1 : 2;
                    SetPerformanceMode((PerformanceMode)next, "Fn 性能模式键");
                    return;
                }
                if (b[8] != 0)
                {
                    _wmi.ClearEvent(3);
                    RestoreFromTray();
                    return;
                }
                if (b[6] == 1 || b[6] == 2)
                {
                    _wmi.ClearEvent(4);
                    ShowToast(b[6] == 1 ? "Fn 摄像头: 已开启" : "Fn 摄像头: 已关闭");
                    return;
                }
                if (b[0] <= 15 && b[1] != 0)
                {
                    ShowToast("键盘背光亮度: " + b[0]);
                }
            }));
        }

        private void ReconnectWmi(bool startEvents)
        {
            bool ok = _wmi.Connect();
            if (ok && startEvents) _wmi.StartEventWatcher();
            UpdateConnectionBadge();
            UpdateDiagnosticsPanel();
        }

        private void UpdateConnectionBadge()
        {
            if (_wmi.IsConnected)
            {
                _connBadge.Background = Theme.AlphaBrush(Theme.EmeraldColor, 34);
                _connBadge.BorderBrush = Theme.AlphaBrush(Theme.EmeraldColor, 130);
                _connBadgeText.Foreground = Theme.Emerald;
                _connBadgeText.Text = "●  已连接 RW_GMWMI";
            }
            else
            {
                _connBadge.Background = Theme.AlphaBrush(Theme.AmberColor, 34);
                _connBadge.BorderBrush = Theme.AlphaBrush(Theme.AmberColor, 130);
                _connBadgeText.Foreground = Theme.Amber;
                _connBadgeText.Text = "●  预览 / 未连接 WMI";
            }
        }

        private void RefreshOfficialConflictBanner()
        {
            var st = SystemIntegration.DetectOfficialControlCenter();
            if (st.DaemonRunning)
            {
                _conflictBanner.Visibility = Visibility.Visible;
                _conflictText.Text = string.Format(
                    "检测到官方 ControlCenterDaemon 正在运行 (PID {0})，它可能会抢占 WMI 或在下次开机改写电源计划。",
                    st.DaemonPid);
            }
            else
            {
                _conflictBanner.Visibility = Visibility.Collapsed;
            }
        }

        private void OnPollTick()
        {
            var snap = _telemetry.Sample(_wmi);
            _fan.ApplyTick(_cfg, _wmi, snap.CpuTempC, snap.GpuTempC, snap.SysTempC);

            // Pause heavy UI redraws when hidden in tray
            if (!IsVisible || WindowState == WindowState.Minimized) return;

            // Gauges
            string cpuT = snap.CpuTempC > 0 ? snap.CpuTempC.ToString() : "--";
            string gpuT = snap.GpuTempC > 0 ? snap.GpuTempC.ToString() : "--";
            _cpuGauge.SetValue(snap.CpuTempC > 0 ? snap.CpuTempC : snap.CpuUsagePct, 100,
                cpuT, string.Format("占用 {0:0}%", snap.CpuUsagePct), Theme.TempColor(snap.CpuTempC > 0 ? snap.CpuTempC : (int)snap.CpuUsagePct));
            _gpuGauge.SetValue(snap.GpuTempC > 0 ? snap.GpuTempC : snap.GpuUsagePct, 100,
                gpuT, snap.NvmlAvailable ? string.Format("占用 {0:0}%", snap.GpuUsagePct) : "无 NVML", Theme.TempColor(snap.GpuTempC));
            _ramGauge.SetValue(snap.RamUsagePct, 100,
                string.Format("{0:0}", snap.RamUsagePct),
                string.Format("{0:0.0} / {1:0.0} GB", snap.RamUsedGb, snap.RamTotalGb),
                snap.RamUsagePct > 85 ? Theme.AmberColor : Theme.BlueColor);

            // Sparklines
            _cpuChart.Push(snap.CpuUsagePct);
            _cpuChartMeta.Text = string.Format("{0:0.0}%", snap.CpuUsagePct);

            _gpuChart.Push(snap.GpuUsagePct);
            _gpuChartMeta.Text = snap.NvmlAvailable
                ? string.Format("{0:0}%  ·  {1:0}W  ·  {2} MHz", snap.GpuUsagePct, snap.GpuPowerWatts, snap.GpuClockMhz)
                : "未检测到 NVML";

            _ramChart.Push(snap.RamUsagePct);
            _ramChartMeta.Text = string.Format("{0:0.0} / {1:0.0} GB", snap.RamUsedGb, snap.RamTotalGb);

            _sysTempText.Text = snap.SysTempC > 0 ? snap.SysTempC + " °C" : "由 EC 托管";
            if (_fanRpmText != null)
            {
                string rpmStr = (snap.CpuFanRpm > 0 || snap.GpuFanRpm > 0)
                    ? string.Format("CPU {0} · GPU {1}{2}", snap.CpuFanRpm, snap.GpuFanRpm, snap.SysFanRpm > 0 ? " · SYS " + snap.SysFanRpm : "")
                    : "-- RPM";
                _fanRpmText.Text = rpmStr;
            }
            _activePlanPill.Text = snap.ActivePowerPlanName;
            _powerSourceText.Text = snap.HasBattery
                ? (snap.OnAcPower ? "AC 电源 · " : "电池供电 · ") + snap.BatteryPercent + "%"
                : "AC 电源";

            if (_pwrCurrentPlanLabel != null)
                _pwrCurrentPlanLabel.Text = "当前系统电源计划: " + snap.ActivePowerPlanName;

            // Live temperature line on fan curve editor
            int live = _selectedFanTab == 0 ? snap.CpuTempC : (_selectedFanTab == 1 ? snap.GpuTempC : snap.SysTempC);
            _curveEditor.SetLiveTemp(live);
            string liveRpm = (snap.CpuFanRpm > 0 || snap.GpuFanRpm > 0)
                ? string.Format("   |   实测转速: CPU {0} / GPU {1}{2} RPM", snap.CpuFanRpm, snap.GpuFanRpm, snap.SysFanRpm > 0 ? " / SYS " + snap.SysFanRpm : "")
                : "";
            _fanTargetText.Text = (_fan.IsMaxBoostActive
                ? "当前策略: 狂暴满速 (CPU 100% / GPU 100%)"
                : (_cfg.CustomFanEnabled
                    ? string.Format("当前目标: CPU {0}% / GPU {1}%{2}",
                        _fan.TargetCpuPercent, _fan.TargetGpuPercent, _wmi.Capabilities.Support3Fan ? " / SYS " + _fan.TargetSysPercent + "%" : "")
                    : "当前策略: 由笔记本 EC 自动控制")) + liveRpm;
        }

        private void SetPerformanceMode(PerformanceMode mode, string reason = null)
        {
            _cfg.CurrentMode = (int)mode;
            _cfg.Save();

            if (_wmi.IsConnected)
                _wmi.SetPowerMode(mode);

            // Re-sync custom fan curve so EC mode switch doesn't silently override it
            if (_cfg.CustomFanEnabled || _fan.IsMaxBoostActive)
                _fan.InvalidateDelivery();

            string extra = "";
            if (_cfg.SyncWindowsPowerPlanWithMode)
            {
                string msg;
                if (PowerManager.SetActiveScheme(_cfg.GetPlanGuidForMode(mode), out msg))
                    extra = " · 已同步 Windows 电源计划";
                AppendLog(msg);
            }
            else
            {
                extra = " · 未改 Windows 电源计划";
            }

            UpdateModeCardsVisual();
            RefreshPowerSchemes();
            ShowToast((reason != null ? reason + ": " : "已切换至 ") + PowerManager.GetModeDisplayName(mode) + extra);
        }

        private void AppendLog(string msg)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _logs.Add(line);
                if (_logs.Count > 120) _logs.RemoveAt(0);
                // Only rebuild TextBlock layout when the Settings/Log page is actually visible
                if (_logBox != null && _currentPage == 5)
                {
                    _logBox.Text = string.Join("\n", _logs);
                }
            }));
        }

        private void ShowToast(string msg)
        {
            if (_toastBar == null) return;
            _toastText.Text = msg;
            _toastBar.Visibility = Visibility.Visible;
            if (_toastTimer == null)
            {
                _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.8) };
                _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); _toastBar.Visibility = Visibility.Collapsed; };
            }
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        // ==================== SHELL & NAVIGATION ====================

        private void BuildShell()
        {
            var outer = new Border
            {
                Background = Theme.BgBase,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1)
            };

            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) }); // Title bar
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Top custom title bar
            var titleBar = BuildTitleBar();
            Grid.SetRow(titleBar, 0);
            rootGrid.Children.Add(titleBar);

            // Body: Sidebar + Content
            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var sidebar = BuildSidebar();
            Grid.SetColumn(sidebar, 0);
            body.Children.Add(sidebar);

            var contentWrap = new Grid();
            contentWrap.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // conflict banner
            contentWrap.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _conflictBanner = BuildConflictBanner();
            Grid.SetRow(_conflictBanner, 0);
            contentWrap.Children.Add(_conflictBanner);

            _pageHost = new ContentPresenter();
            var scroller = new ScrollViewer
            {
                Content = _pageHost,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(24, 18, 16, 24)
            };
            Grid.SetRow(scroller, 1);
            contentWrap.Children.Add(scroller);

            // Floating toast notification
            _toastBar = new Border
            {
                Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 22, 20),
                Background = Theme.AlphaBrush(System.Windows.Media.Color.FromRgb(0x16, 0x22, 0x35), 245),
                BorderBrush = Theme.AlphaBrush(Theme.CyanColor, 170),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(14, 9, 14, 9)
            };
            _toastText = new TextBlock { FontSize = 12.5, Foreground = Theme.TextPrimary, FontWeight = FontWeights.SemiBold };
            _toastBar.Child = _toastText;
            Grid.SetRow(_toastBar, 1);
            contentWrap.Children.Add(_toastBar);

            Grid.SetColumn(contentWrap, 1);
            body.Children.Add(contentWrap);

            Grid.SetRow(body, 1);
            rootGrid.Children.Add(body);
            outer.Child = rootGrid;
            Content = outer;

            // Build all 5 pages
            _pages[0] = BuildDashboardPage();
            _pages[1] = BuildPowerPage();
            _pages[2] = BuildFanPage();
            _pages[3] = BuildLedPage();
            _pages[4] = BuildOptimizePage();
            _pages[5] = BuildSettingsPage();

            SwitchPage(0);
        }

        private UIElement BuildTitleBar()
        {
            var bar = new Border
            {
                Background = Theme.BgSidebar,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(16, 0, 8, 0)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            brand.Children.Add(UiFactory.MakeIcon(Theme.IconBolt, Theme.Cyan, 17));
            brand.Children.Add(new TextBlock
            {
                Text = "THUNDERCONTROL",
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            brand.Children.Add(new TextBlock
            {
                Text = UpdateChecker.GetCurrentVersionString(),
                FontSize = 10.5,
                Foreground = Theme.TextMuted,
                Margin = new Thickness(8, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(brand, 0);
            grid.Children.Add(brand);

            // Connection pill
            _connBadgeText = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold, Text = "●  检测中..." };
            _connBadge = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0),
                Child = _connBadgeText
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_connBadge, true);
            Grid.SetColumn(_connBadge, 1);
            grid.Children.Add(_connBadge);

            // Window caption buttons
            var winBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var minBtn = MakeCaptionBtn("—", () => WindowState = WindowState.Minimized, false);
            var closeBtn = MakeCaptionBtn("✕", () =>
            {
                if (_cfg.MinimizeToTray) Hide();
                else Close();
            }, true);
            winBtns.Children.Add(minBtn);
            winBtns.Children.Add(closeBtn);
            Grid.SetColumn(winBtns, 2);
            grid.Children.Add(winBtns);

            bar.Child = grid;
            return bar;
        }

        private Border MakeCaptionBtn(string symbol, Action onClick, bool isClose)
        {
            var tb = new TextBlock
            {
                Text = symbol,
                FontSize = 12,
                Foreground = Theme.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var b = new Border
            {
                Width = 36,
                Height = 30,
                CornerRadius = new CornerRadius(6),
                Background = System.Windows.Media.Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = tb
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            b.MouseEnter += (s, e) =>
            {
                b.Background = isClose ? Theme.AlphaBrush(Theme.CrimsonColor, 200) : Theme.BgCardHover;
                tb.Foreground = System.Windows.Media.Brushes.White;
            };
            b.MouseLeave += (s, e) =>
            {
                b.Background = System.Windows.Media.Brushes.Transparent;
                tb.Foreground = Theme.TextSecondary;
            };
            b.MouseLeftButtonUp += (s, e) => onClick();
            return b;
        }

        private UIElement BuildSidebar()
        {
            var panel = new Border
            {
                Background = Theme.BgSidebar,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(12, 16, 12, 16)
            };

            var dock = new DockPanel();
            var footer = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            DockPanel.SetDock(footer, Dock.Bottom);
            footer.Children.Add(new Border
            {
                Height = 1,
                Background = Theme.Border,
                Margin = new Thickness(4, 0, 4, 10)
            });
            footer.Children.Add(new TextBlock
            {
                Text = "ACPI-WMI 直连架构\n无老旧 2017 内核驱动依赖",
                FontSize = 10.5,
                Foreground = Theme.TextMuted,
                LineHeight = 16,
                Margin = new Thickness(6, 0, 0, 0)
            });
            dock.Children.Add(footer);

            var nav = new StackPanel();
            AddNavItem(nav, 0, "概览仪表盘", Theme.IconDashboard);
            AddNavItem(nav, 1, "性能与电源", Theme.IconBolt);
            AddNavItem(nav, 2, "风扇温控",   Theme.IconFan);
            AddNavItem(nav, 3, "灯效与键盘", Theme.IconLed);
            AddNavItem(nav, 4, "系统优化",   Theme.IconOptimize);
            AddNavItem(nav, 5, "设备与设置", Theme.IconSettings);
            dock.Children.Add(nav);

            panel.Child = dock;
            return panel;
        }

        private void AddNavItem(StackPanel parent, int idx, string title, string iconData)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(UiFactory.MakeIcon(iconData, Theme.TextSecondary, 16));
            row.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextSecondary,
                Margin = new Thickness(11, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            var b = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 5),
                BorderThickness = new Thickness(1),
                BorderBrush = System.Windows.Media.Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = row
            };
            b.MouseEnter += (s, e) => { if (_currentPage != idx) b.Background = Theme.BgCard; };
            b.MouseLeave += (s, e) => { if (_currentPage != idx) b.Background = System.Windows.Media.Brushes.Transparent; };
            b.MouseLeftButtonUp += (s, e) => SwitchPage(idx);

            _navItems[idx] = b;
            parent.Children.Add(b);
        }

        private void SwitchPage(int idx)
        {
            _currentPage = idx;
            _pageHost.Content = _pages[idx];
            foreach (var kv in _navItems)
            {
                bool active = (kv.Key == idx);
                var b = kv.Value;
                b.Background = active ? Theme.AlphaBrush(Theme.CyanColor, 26) : System.Windows.Media.Brushes.Transparent;
                b.BorderBrush = active ? Theme.AlphaBrush(Theme.CyanColor, 90) : System.Windows.Media.Brushes.Transparent;
                var sp = (StackPanel)b.Child;
                ((System.Windows.Shapes.Path)sp.Children[0]).Fill = active ? Theme.Cyan : Theme.TextSecondary;
                ((TextBlock)sp.Children[1]).Foreground = active ? Theme.TextPrimary : Theme.TextSecondary;
            }
            if (idx == 1) RefreshPowerSchemes();
            if (idx == 4) RefreshOptimizePage(!_optLoadedOnce);
            if (idx == 5)
            {
                RefreshOfficialConflictBanner();
                _wmi.RefreshDisplayStatus();
                UpdateDiagnosticsPanel();
                if (_logBox != null) _logBox.Text = string.Join("\n", _logs);
            }
        }

        private Border BuildConflictBanner()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _conflictText = new TextBlock
            {
                FontSize = 12,
                Foreground = Theme.Amber,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_conflictText, 0);
            grid.Children.Add(_conflictText);

            var stopBtn = UiFactory.MakeButton("结束官方守护", Theme.AmberColor, () =>
            {
                string msg;
                SystemIntegration.StopOfficialDaemon(out msg);
                AppendLog(msg);
                ShowToast(msg);
                RefreshOfficialConflictBanner();
            });
            stopBtn.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(stopBtn, 1);
            grid.Children.Add(stopBtn);

            return new Border
            {
                Visibility = Visibility.Collapsed,
                Background = Theme.AlphaBrush(Theme.AmberColor, 26),
                BorderBrush = Theme.AlphaBrush(Theme.AmberColor, 100),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(24, 9, 24, 9),
                Child = grid
            };
        }

        // ==================== PAGE 0: DASHBOARD ====================

        private UIElement BuildDashboardPage()
        {
            var sp = new StackPanel();
            sp.Children.Add(UiFactory.MakeTitle("概览仪表盘"));
            sp.Children.Add(UiFactory.MakeSub("轻量零阻塞监控与模式切换 — 所有电源计划修改均由你控制", 12));

            // Row 1: 3 Ring Gauges + Status Summary card
            var topGrid = new Grid { Margin = new Thickness(0, 18, 0, 0) };
            for (int i = 0; i < 4; i++) topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _cpuGauge = new RingGauge("CPU 温度", "°C");
            _gpuGauge = new RingGauge("GPU 温度", "°C");
            _ramGauge = new RingGauge("内存占用", "%");

            var c0 = UiFactory.MakeCard(_cpuGauge, new Thickness(10, 14, 10, 12), new Thickness(0, 0, 10, 0));
            var c1 = UiFactory.MakeCard(_gpuGauge, new Thickness(10, 14, 10, 12), new Thickness(5, 0, 5, 0));
            var c2 = UiFactory.MakeCard(_ramGauge, new Thickness(10, 14, 10, 12), new Thickness(5, 0, 5, 0));

            var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            infoStack.Children.Add(new TextBlock { Text = "系统温度", FontSize = 11, Foreground = Theme.TextMuted });
            _sysTempText = new TextBlock { Text = "--", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimary, Margin = new Thickness(0, 1, 0, 7) };
            infoStack.Children.Add(_sysTempText);

            infoStack.Children.Add(new TextBlock { Text = "风扇转速 (RPM)", FontSize = 11, Foreground = Theme.TextMuted });
            _fanRpmText = new TextBlock { Text = "--", FontSize = 11.5, FontFamily = Theme.MonoFont, Foreground = Theme.Emerald, Margin = new Thickness(0, 1, 0, 7) };
            infoStack.Children.Add(_fanRpmText);

            infoStack.Children.Add(new TextBlock { Text = "当前 Windows 电源计划", FontSize = 11, Foreground = Theme.TextMuted });
            _activePlanPill = new TextBlock { Text = "读取中...", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Theme.Cyan, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 7) };
            infoStack.Children.Add(_activePlanPill);

            infoStack.Children.Add(new TextBlock { Text = "供电状态", FontSize = 11, Foreground = Theme.TextMuted });
            _powerSourceText = new TextBlock { Text = "--", FontSize = 12, Foreground = Theme.Emerald, Margin = new Thickness(0, 1, 0, 0) };
            infoStack.Children.Add(_powerSourceText);
            var c3 = UiFactory.MakeCard(infoStack, new Thickness(16), new Thickness(10, 0, 0, 0));

            Grid.SetColumn(c0, 0); Grid.SetColumn(c1, 1); Grid.SetColumn(c2, 2); Grid.SetColumn(c3, 3);
            topGrid.Children.Add(c0); topGrid.Children.Add(c1); topGrid.Children.Add(c2); topGrid.Children.Add(c3);
            sp.Children.Add(topGrid);

            // Row 2: Performance Mode Selector Cards
            sp.Children.Add(new TextBlock
            {
                Text = "性能模式",
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary,
                Margin = new Thickness(0, 20, 0, 10)
            });

            var modeGrid = new Grid();
            for (int i = 0; i < 3; i++) modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var mOffice = MakeModeCard(PerformanceMode.Office, "静音办公", "低功耗与安静风扇，适合日常办公/续航", Theme.EmeraldColor, new Thickness(0, 0, 10, 0));
            var mGame = MakeModeCard(PerformanceMode.Gaming, "均衡游戏", "性能与噪音平衡，适合大多数游戏场景", Theme.CyanColor, new Thickness(5, 0, 5, 0));
            var mHigh = MakeModeCard(PerformanceMode.HighPerformance, "狂暴高性能", "释放最高功耗墙与散热，适合重载渲染", Theme.CrimsonColor, new Thickness(10, 0, 0, 0));

            Grid.SetColumn(mOffice, 0); Grid.SetColumn(mGame, 1); Grid.SetColumn(mHigh, 2);
            modeGrid.Children.Add(mOffice); modeGrid.Children.Add(mGame); modeGrid.Children.Add(mHigh);
            sp.Children.Add(modeGrid);

            // Row 3: Quick toggles (including prominent BOOT AUTO POWER PLAN switch!)
            var quickGrid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            quickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
            quickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _dashAutoBootToggle = new ModernToggle { AccentColor = Theme.CyanColor };
            _dashAutoBootToggle.Toggled += val =>
            {
                _cfg.AutoApplyPowerPlanOnBoot = val;
                _cfg.Save();
                if (_pwrAutoBootToggle != null) _pwrAutoBootToggle.SetCheckedSilent(val);
                UpdateTrayLabels();
                ShowToast(val ? "已开启: 开机自动修改 Windows 电源计划" : "已关闭: 开机保留当前 Windows 电源计划");
            };
            var autoRow = UiFactory.MakeSettingRow(
                "开机自动修改电源计划",
                "官方版每次开机都会强制覆盖你的电源计划。关闭此开关即可完全保留你自己的方案。",
                _dashAutoBootToggle);
            autoRow.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(autoRow, 0);
            quickGrid.Children.Add(autoRow);

            _dashWinKeyToggle = new ModernToggle { AccentColor = Theme.AmberColor };
            _dashWinKeyToggle.Toggled += val =>
            {
                _cfg.WinKeyLocked = val;
                _cfg.Save();
                _wmi.SetWinKeyLock(val);
                UpdateTrayLabels();
                ShowToast(val ? "Win 键已锁定" : "Win 键已解锁");
            };
            var wkRow = UiFactory.MakeSettingRow("Win 键锁定", "防止游戏误触弹出开始菜单", _dashWinKeyToggle);
            wkRow.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(wkRow, 1);
            quickGrid.Children.Add(wkRow);
            sp.Children.Add(quickGrid);

            // Row 4: Live Sparklines
            var chartGrid = new Grid { Margin = new Thickness(0, 18, 0, 0) };
            for (int i = 0; i < 3; i++) chartGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _cpuChart = new SparklineChart(Theme.CyanColor);
            _gpuChart = new SparklineChart(Theme.EmeraldColor);
            _ramChart = new SparklineChart(Theme.PurpleColor);

            var ch0 = MakeChartCard("CPU 占用趋势", _cpuChart, out _cpuChartMeta, new Thickness(0, 0, 10, 0));
            var ch1 = MakeChartCard("GPU 负载趋势", _gpuChart, out _gpuChartMeta, new Thickness(5, 0, 5, 0));
            var ch2 = MakeChartCard("内存占用趋势", _ramChart, out _ramChartMeta, new Thickness(10, 0, 0, 0));
            Grid.SetColumn(ch0, 0); Grid.SetColumn(ch1, 1); Grid.SetColumn(ch2, 2);
            chartGrid.Children.Add(ch0); chartGrid.Children.Add(ch1); chartGrid.Children.Add(ch2);
            sp.Children.Add(chartGrid);

            return sp;
        }

        private Border MakeModeCard(PerformanceMode mode, string title, string desc, System.Windows.Media.Color accent, Thickness margin)
        {
            var stack = new StackPanel();
            var hdr = new StackPanel { Orientation = Orientation.Horizontal };
            hdr.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(accent), VerticalAlignment = VerticalAlignment.Center });
            hdr.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary,
                Margin = new Thickness(8, 0, 0, 0)
            });
            stack.Children.Add(hdr);
            stack.Children.Add(new TextBlock
            {
                Text = desc,
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            });

            var card = new Border
            {
                Background = Theme.BgCard,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 14, 16, 14),
                Margin = margin,
                Cursor = Cursors.Hand,
                Tag = accent,
                Child = stack
            };
            card.MouseLeftButtonUp += (s, e) => SetPerformanceMode(mode);
            _modeCards[mode] = card;
            return card;
        }

        private void UpdateModeCardsVisual()
        {
            foreach (var kv in _modeCards)
            {
                bool active = ((int)kv.Key == _cfg.CurrentMode);
                var accent = (System.Windows.Media.Color)kv.Value.Tag;
                kv.Value.Background = active ? Theme.AlphaBrush(accent, 34) : Theme.BgCard;
                kv.Value.BorderBrush = active ? new SolidColorBrush(accent) : Theme.Border;
            }
        }

        private Border MakeChartCard(string title, SparklineChart chart, out TextBlock meta, Thickness margin)
        {
            var sp = new StackPanel();
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextSecondary });
            meta = new TextBlock { Text = "--", FontSize = 11.5, FontFamily = Theme.MonoFont, Foreground = Theme.TextPrimary };
            Grid.SetColumn(meta, 1);
            row.Children.Add(meta);
            sp.Children.Add(row);
            sp.Children.Add(chart);
            return UiFactory.MakeCard(sp, new Thickness(14, 12, 14, 10), margin);
        }

        // ==================== PAGE 1: POWER & BOOT POLICY ====================

        private UIElement BuildPowerPage()
        {
            var sp = new StackPanel();
            sp.Children.Add(UiFactory.MakeTitle("性能与电源策略"));
            sp.Children.Add(UiFactory.MakeSub("精确控制开机与插拔电源时是否允许修改 Windows 电源计划（默认全部关闭，不劫持你的自定义方案）", 12));

            // Core policy switches
            var policyCard = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };

            _pwrAutoBootToggle = new ModernToggle { AccentColor = Theme.CyanColor };
            _pwrAutoBootToggle.Toggled += val =>
            {
                _cfg.AutoApplyPowerPlanOnBoot = val;
                _cfg.Save();
                if (_dashAutoBootToggle != null) _dashAutoBootToggle.SetCheckedSilent(val);
                UpdateTrayLabels();
                ShowToast(val ? "已开启开机自动修改电源计划" : "已关闭开机自动修改电源计划");
            };
            policyCard.Children.Add(UiFactory.MakeSettingRow(
                "开机自动修改 Windows 电源计划",
                "开启后，每次启动 ThunderControl 会将系统电源计划切换到下方指定的「开机目标模式」所绑定的方案。",
                _pwrAutoBootToggle));

            _pwrBootHwToggle = new ModernToggle { AccentColor = Theme.BlueColor };
            _pwrBootHwToggle.Toggled += val => { _cfg.ApplyHardwareModeOnBoot = val; _cfg.Save(); };
            policyCard.Children.Add(UiFactory.MakeSettingRow(
                "开机自动下发 EC/WMI 性能模式",
                "仅通知笔记本 BIOS/EC 调整功耗墙与散热策略，不会改动 Windows 电源计划。",
                _pwrBootHwToggle, true));

            _pwrAcDcToggle = new ModernToggle { AccentColor = Theme.EmeraldColor };
            _pwrAcDcToggle.Toggled += val => { _cfg.AutoSwitchOnPowerLineChange = val; _cfg.Save(); };
            policyCard.Children.Add(UiFactory.MakeSettingRow(
                "插拔电源适配器时自动切换模式",
                "接通或拔出电源时自动应用下方设置的 AC / 电池目标模式。",
                _pwrAcDcToggle, true));

            _pwrSyncToggle = new ModernToggle { AccentColor = Theme.AmberColor };
            _pwrSyncToggle.Toggled += val => { _cfg.SyncWindowsPowerPlanWithMode = val; _cfg.Save(); };
            policyCard.Children.Add(UiFactory.MakeSettingRow(
                "切换性能模式时同步修改 Windows 电源计划",
                "关闭时，切换模式只发 WMI 指令给主板 EC，不碰你的 Windows 电源计划（推荐自定义电源计划用户保持关闭）。",
                _pwrSyncToggle, true));

            _pwrTypeCToggle = new ModernToggle { AccentColor = Theme.PurpleColor };
            _pwrTypeCToggle.Toggled += val => { _cfg.ForceOfficeOnTypeC = val; _cfg.Save(); };
            policyCard.Children.Add(UiFactory.MakeSettingRow(
                "检测到 Type-C 供电时自动切为静音办公",
                "仅在上述自动切换开关开启时生效。",
                _pwrTypeCToggle, true));

            sp.Children.Add(UiFactory.MakeCard(policyCard, new Thickness(16), new Thickness(0, 14, 0, 0)));

            // Target modes selector
            var targetGrid = new Grid();
            for (int i = 0; i < 3; i++) targetGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _bootModeBox = MakeModeCombo(v => { _cfg.BootTargetMode = v; _cfg.Save(); });
            _acModeBox = MakeModeCombo(v => { _cfg.AcTargetMode = v; _cfg.Save(); });
            _dcModeBox = MakeModeCombo(v => { _cfg.DcTargetMode = v; _cfg.Save(); });

            AddLabeledControl(targetGrid, 0, "开机目标模式", _bootModeBox, new Thickness(0, 0, 10, 0));
            AddLabeledControl(targetGrid, 1, "AC 供电目标模式", _acModeBox, new Thickness(5, 0, 5, 0));
            AddLabeledControl(targetGrid, 2, "电池供电目标模式", _dcModeBox, new Thickness(10, 0, 0, 0));
            sp.Children.Add(UiFactory.MakeCard(targetGrid, new Thickness(16), new Thickness(0, 14, 0, 0)));

            // Windows Power Plan mapping card
            var mapStack = new StackPanel();
            var mapHeader = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            mapHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mapHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var mhLeft = new StackPanel();
            mhLeft.Children.Add(new TextBlock { Text = "Windows 电源计划绑定", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimary });
            _pwrCurrentPlanLabel = new TextBlock { Text = "当前系统电源计划: --", FontSize = 12, Foreground = Theme.Cyan, Margin = new Thickness(0, 3, 0, 0) };
            mhLeft.Children.Add(_pwrCurrentPlanLabel);
            mapHeader.Children.Add(mhLeft);

            var mhBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            mhBtns.Children.Add(UiFactory.MakeButton("刷新列表", Theme.CyanColor, RefreshPowerSchemes));
            var openCpl = UiFactory.MakeButton("系统电源选项", Theme.TextSecondaryColor, () => SystemIntegration.OpenProcessSafe("control.exe", "powercfg.cpl"));
            openCpl.Margin = new Thickness(8, 0, 0, 0);
            mhBtns.Children.Add(openCpl);
            Grid.SetColumn(mhBtns, 1);
            mapHeader.Children.Add(mhBtns);
            mapStack.Children.Add(mapHeader);

            _planHighBox = MakePlanCombo(PerformanceMode.HighPerformance);
            _planGameBox = MakePlanCombo(PerformanceMode.Gaming);
            _planOfficeBox = MakePlanCombo(PerformanceMode.Office);

            mapStack.Children.Add(MakePlanBindRow("狂暴高性能  →", _planHighBox, PerformanceMode.HighPerformance));
            mapStack.Children.Add(MakePlanBindRow("均衡游戏    →", _planGameBox, PerformanceMode.Gaming));
            mapStack.Children.Add(MakePlanBindRow("静音办公    →", _planOfficeBox, PerformanceMode.Office));

            sp.Children.Add(UiFactory.MakeCard(mapStack, new Thickness(16), new Thickness(0, 14, 0, 0)));
            return sp;
        }

        private ComboBox MakeModeCombo(Action<int> onChanged)
        {
            var cb = new ComboBox { Margin = new Thickness(0, 6, 0, 0) };
            cb.Items.Add("狂暴高性能");
            cb.Items.Add("均衡游戏");
            cb.Items.Add("静音办公");
            cb.SelectionChanged += (s, e) =>
            {
                if (_suppressPowerEvents || cb.SelectedIndex < 0) return;
                onChanged(cb.SelectedIndex);
            };
            return cb;
        }

        private ComboBox MakePlanCombo(PerformanceMode mode)
        {
            var cb = new ComboBox { MinWidth = 260 };
            cb.SelectionChanged += (s, e) =>
            {
                if (_suppressPowerEvents) return;
                var info = cb.SelectedItem as PowerSchemeInfo;
                if (info != null)
                {
                    _cfg.SetPlanGuidForMode(mode, info.GuidString);
                    _cfg.Save();
                }
            };
            return cb;
        }

        private UIElement MakePlanBindRow(string label, ComboBox box, PerformanceMode mode)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            g.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(box, 1);
            g.Children.Add(box);

            var applyBtn = UiFactory.MakeButton("立即应用", Theme.CyanColor, () =>
            {
                string msg;
                PowerManager.SetActiveScheme(_cfg.GetPlanGuidForMode(mode), out msg);
                AppendLog(msg);
                ShowToast(msg);
                RefreshPowerSchemes();
            });
            applyBtn.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(applyBtn, 2);
            g.Children.Add(applyBtn);
            return g;
        }

        private void AddLabeledControl(Grid g, int col, string label, UIElement ctrl, Thickness margin)
        {
            var sp = new StackPanel { Margin = margin };
            sp.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Theme.TextSecondary, FontWeight = FontWeights.SemiBold });
            sp.Children.Add(ctrl);
            Grid.SetColumn(sp, col);
            g.Children.Add(sp);
        }

        private void RefreshPowerSchemes()
        {
            _suppressPowerEvents = true;
            try
            {
                _schemes = PowerManager.GetAllSchemes();
                FillPlanCombo(_planHighBox, _cfg.HighPerfPlanGuid);
                FillPlanCombo(_planGameBox, _cfg.GamingPlanGuid);
                FillPlanCombo(_planOfficeBox, _cfg.OfficePlanGuid);
                var active = _schemes.FirstOrDefault(x => x.IsActive);
                if (_pwrCurrentPlanLabel != null)
                    _pwrCurrentPlanLabel.Text = "当前系统电源计划: " + (active != null ? active.Name : "未知");
            }
            finally
            {
                _suppressPowerEvents = false;
            }
        }

        private void FillPlanCombo(ComboBox box, string savedGuid)
        {
            if (box == null) return;
            box.Items.Clear();
            int sel = 0;
            for (int i = 0; i < _schemes.Count; i++)
            {
                box.Items.Add(_schemes[i]);
                if (string.Equals(_schemes[i].GuidString, savedGuid, StringComparison.OrdinalIgnoreCase))
                    sel = i;
            }
            if (box.Items.Count > 0) box.SelectedIndex = sel;
        }

        // ==================== PAGE 2: FAN CONTROL ====================

        private UIElement BuildFanPage()
        {
            var sp = new StackPanel();
            sp.Children.Add(UiFactory.MakeTitle("风扇温控"));
            sp.Children.Add(UiFactory.MakeSub("支持 8 点可拖拽温控曲线、滞回防抖、固定转速与一键狂暴满速", 12));

            // Enable + Fixed toggles
            var topCard = new StackPanel();
            _fanEnableToggle = new ModernToggle { AccentColor = Theme.CyanColor };
            _fanEnableToggle.Toggled += val =>
            {
                _cfg.CustomFanEnabled = val;
                _cfg.Save();
                if (!val) _fan.HandBackToEc(_wmi);
                else _fan.Reset();
                UpdateFanModeVisibility();
                ShowToast(val ? "已启用自定义风扇控制" : "已交还 EC 自动温控");
            };
            topCard.Children.Add(UiFactory.MakeSettingRow("启用自定义风扇温控", "关闭时完全由笔记本 EC 固件自动控制转速", _fanEnableToggle));

            _fanFixedToggle = new ModernToggle { AccentColor = Theme.BlueColor };
            _fanFixedToggle.Toggled += val =>
            {
                _cfg.FixedFanMode = val;
                _cfg.Save();
                _fan.Reset();
                UpdateFanModeVisibility();
            };
            topCard.Children.Add(UiFactory.MakeSettingRow("使用固定转速模式", "关闭时使用下方 8 点智能温控曲线", _fanFixedToggle, true));

            // Action preset buttons
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            _maxBoostBtn = UiFactory.MakeButton("一键狂暴满速 100%", Theme.CrimsonColor, () =>
            {
                bool next = !_fan.IsMaxBoostActive;
                _fan.SetMaxBoost(next, _wmi);
                UpdateMaxBoostBtn();
                ShowToast(next ? "风扇已强制 100% 满速" : "已退出满速模式");
            }, false);
            btnRow.Children.Add(_maxBoostBtn);

            var pSilent = UiFactory.MakeButton("静音曲线", Theme.EmeraldColor, () => ApplyFanPreset(new[] { 25, 25, 30, 38, 48, 60, 75, 90 }));
            pSilent.Margin = new Thickness(8, 0, 0, 0);
            btnRow.Children.Add(pSilent);

            var pBal = UiFactory.MakeButton("均衡曲线", Theme.CyanColor, () => ApplyFanPreset(new[] { 30, 30, 40, 50, 60, 75, 88, 100 }));
            pBal.Margin = new Thickness(8, 0, 0, 0);
            btnRow.Children.Add(pBal);

            var pTurbo = UiFactory.MakeButton("激进曲线", Theme.AmberColor, () => ApplyFanPreset(new[] { 40, 48, 58, 68, 78, 88, 96, 100 }));
            pTurbo.Margin = new Thickness(8, 0, 0, 0);
            btnRow.Children.Add(pTurbo);

            var pAuto = UiFactory.MakeButton("恢复 EC 自动", Theme.TextSecondaryColor, () =>
            {
                _cfg.CustomFanEnabled = false;
                _cfg.Save();
                _fanEnableToggle.SetCheckedSilent(false);
                _fan.HandBackToEc(_wmi);
                UpdateMaxBoostBtn();
                UpdateFanModeVisibility();
                ShowToast("已恢复 EC 自动温控");
            });
            pAuto.Margin = new Thickness(8, 0, 0, 0);
            btnRow.Children.Add(pAuto);
            topCard.Children.Add(btnRow);

            _fanTargetText = new TextBlock
            {
                Text = "当前策略: 由笔记本 EC 自动控制",
                FontSize = 12,
                FontFamily = Theme.MonoFont,
                Foreground = Theme.Cyan,
                Margin = new Thickness(0, 12, 0, 0)
            };
            topCard.Children.Add(_fanTargetText);
            sp.Children.Add(UiFactory.MakeCard(topCard, new Thickness(16), new Thickness(0, 16, 0, 0)));

            // Curve editor panel
            _curvePanel = new StackPanel();
            var tabRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            string[] fanNames = { "CPU 风扇", "GPU 风扇", "SYS 风扇" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var tb = UiFactory.MakeButton(fanNames[i], Theme.CyanColor, () => SelectFanTab(idx));
                tb.Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0);
                _fanTabBtns[i] = tb;
                tabRow.Children.Add(tb);
            }
            _curvePanel.Children.Add(tabRow);

            _curveEditor = new FanCurveEditor();
            _curveEditor.SpeedsChanged += speeds =>
            {
                _cfg.Save();
                _fan.Reset();
            };
            _curvePanel.Children.Add(_curveEditor);

            // Hysteresis control
            var hystGrid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            hystGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hystGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hystGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
            hystGrid.Children.Add(new TextBlock { Text = "降温滞回防抖: ", FontSize = 12, Foreground = Theme.TextSecondary, VerticalAlignment = VerticalAlignment.Center });
            _hystSlider = new Slider { Minimum = 0, Maximum = 10, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
            _hystSlider.ValueChanged += (s, e) =>
            {
                int v = (int)Math.Round(_hystSlider.Value);
                _cfg.FanHysteresisC = v;
                _hystVal.Text = v + " °C";
                _cfg.Save();
            };
            Grid.SetColumn(_hystSlider, 1);
            hystGrid.Children.Add(_hystSlider);
            _hystVal = new TextBlock { Text = "3 °C", FontSize = 12, FontFamily = Theme.MonoFont, Foreground = Theme.TextPrimary, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_hystVal, 2);
            hystGrid.Children.Add(_hystVal);
            _curvePanel.Children.Add(hystGrid);
            sp.Children.Add(UiFactory.MakeCard(_curvePanel, new Thickness(16), new Thickness(0, 14, 0, 0)));

            // Fixed speed panel
            _fixedPanel = new StackPanel();
            _fixedPanel.Children.Add(MakeFanSliderRow("CPU 固定转速", out _fixedCpuSlider, out _fixedCpuVal, v => { _cfg.FixedCpuFanSpeed = v; _cfg.Save(); _fan.Reset(); }));
            _fixedPanel.Children.Add(MakeFanSliderRow("GPU 固定转速", out _fixedGpuSlider, out _fixedGpuVal, v => { _cfg.FixedGpuFanSpeed = v; _cfg.Save(); _fan.Reset(); }));
            _fixedPanel.Children.Add(MakeFanSliderRow("SYS 固定转速", out _fixedSysSlider, out _fixedSysVal, v => { _cfg.FixedSysFanSpeed = v; _cfg.Save(); _fan.Reset(); }));
            sp.Children.Add(UiFactory.MakeCard(_fixedPanel, new Thickness(16), new Thickness(0, 14, 0, 0)));

            SelectFanTab(0);
            return sp;
        }

        private UIElement MakeFanSliderRow(string label, out Slider slider, out TextBlock valText, Action<int> onChanged)
        {
            var g = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            g.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Theme.TextPrimary, VerticalAlignment = VerticalAlignment.Center });

            var sl = new Slider { Minimum = 0, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
            var vt = new TextBlock { Text = "60%", FontSize = 13, FontFamily = Theme.MonoFont, Foreground = Theme.Cyan, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            sl.ValueChanged += (s, e) =>
            {
                int v = (int)Math.Round(sl.Value);
                vt.Text = v + "%";
                onChanged(v);
            };
            Grid.SetColumn(sl, 1); Grid.SetColumn(vt, 2);
            g.Children.Add(sl); g.Children.Add(vt);
            slider = sl; valText = vt;
            return g;
        }

        private void SelectFanTab(int idx)
        {
            _selectedFanTab = idx;
            System.Windows.Media.Color[] colors = { Theme.CyanColor, Theme.EmeraldColor, Theme.PurpleColor };
            for (int i = 0; i < 3; i++)
            {
                bool a = (i == idx);
                _fanTabBtns[i].Background = a ? Theme.AlphaBrush(colors[i], 200) : Theme.AlphaBrush(colors[i], 24);
                ((TextBlock)_fanTabBtns[i].Child).Foreground = a ? System.Windows.Media.Brushes.White : new SolidColorBrush(colors[i]);
            }
            int[] speeds = idx == 0 ? _cfg.FanCurve.CpuSpeeds : (idx == 1 ? _cfg.FanCurve.GpuSpeeds : _cfg.FanCurve.SysSpeeds);
            _curveEditor.SetCurve(_cfg.FanCurve.Temperatures, speeds, colors[idx]);
        }

        private void ApplyFanPreset(int[] preset)
        {
            Array.Copy(preset, _cfg.FanCurve.CpuSpeeds, 8);
            Array.Copy(preset, _cfg.FanCurve.GpuSpeeds, 8);
            Array.Copy(preset, _cfg.FanCurve.SysSpeeds, 8);
            _cfg.Save();
            _fan.Reset();
            SelectFanTab(_selectedFanTab);
            ShowToast("已应用风扇曲线预设");
        }

        private void UpdateFanModeVisibility()
        {
            _curvePanel.Visibility = _cfg.FixedFanMode ? Visibility.Collapsed : Visibility.Visible;
            _fixedPanel.Visibility = _cfg.FixedFanMode ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateMaxBoostBtn()
        {
            bool active = _fan.IsMaxBoostActive;
            _maxBoostBtn.Background = active ? new SolidColorBrush(Theme.CrimsonColor) : Theme.AlphaBrush(Theme.CrimsonColor, 30);
            ((TextBlock)_maxBoostBtn.Child).Foreground = active ? System.Windows.Media.Brushes.White : Theme.Crimson;
            ((TextBlock)_maxBoostBtn.Child).Text = active ? "退出满速 100%" : "一键狂暴满速 100%";
        }

        // ==================== PAGE 3: LED & KEYBOARD ====================

        private UIElement BuildLedPage()
        {
            var sp = new StackPanel();
            sp.Children.Add(UiFactory.MakeTitle("灯效与键盘"));
            sp.Children.Add(UiFactory.MakeSub("兼容官方 MY_DATA_LED 32 位编码协议，支持全区同步或三区键盘 / Logo / 灯带独立设色", 12));

            // Live zone preview bar
            var previewGrid = new Grid { Margin = new Thickness(0, 6, 0, 4) };
            string[] zNames = { "键盘左区", "键盘中区", "键盘右区", "A面 Logo", "机身灯带" };
            for (int i = 0; i < 5; i++)
            {
                previewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var zb = new Border
                {
                    Height = 36,
                    CornerRadius = new CornerRadius(7),
                    Margin = new Thickness(i == 0 ? 0 : 4, 0, i == 4 ? 0 : 4, 0),
                    BorderBrush = Theme.BorderStrong,
                    BorderThickness = new Thickness(1),
                    Child = new TextBlock
                    {
                        Text = zNames[i],
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = System.Windows.Media.Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                _ledPreviewZones[i] = zb;
                Grid.SetColumn(zb, i);
                previewGrid.Children.Add(zb);
            }
            sp.Children.Add(UiFactory.MakeCard(previewGrid, new Thickness(14), new Thickness(0, 16, 0, 0)));

            _ledDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            _ledDebounceTimer.Tick += (s, e) => { _ledDebounceTimer.Stop(); _cfg.Save(); PushLedToHardware(false); };

            // Mode & sync card
            var ctrlStack = new StackPanel();
            _ledSyncToggle = new ModernToggle { AccentColor = Theme.CyanColor };
            _ledSyncToggle.Toggled += val =>
            {
                _cfg.Led.SyncAllZones = val;
                _cfg.Save();
                UpdateLedPreview();
                ScheduleLedApply();
            };
            ctrlStack.Children.Add(UiFactory.MakeSettingRow("同步全部灯区", "关闭后可分别为键盘三区、Logo、灯带设置不同颜色（调整时自动实时下发）", _ledSyncToggle));

            ctrlStack.Children.Add(new TextBlock { Text = "灯效模式", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextSecondary, Margin = new Thickness(0, 14, 0, 8) });
            var modeRow = new WrapPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < _ledModeCodes.Length; i++)
            {
                int idx = i;
                var b = UiFactory.MakeButton(_ledModeNames[i], Theme.CyanColor, () =>
                {
                    _cfg.Led.Mode = _ledModeCodes[idx];
                    if (_cfg.Led.Mode != 0 && (_cfg.Led.Brightness < 0 || _cfg.Led.Brightness > 2))
                    {
                        _cfg.Led.Brightness = 2;
                        _suppressLedEvents = true;
                        _ledBrightSlider.Value = 2;
                        _ledBrightVal.Text = FormatLedBrightness(2);
                        _suppressLedEvents = false;
                    }
                    _cfg.Save();
                    UpdateLedModeBtns();
                    UpdateLedPreview();
                    ScheduleLedApply();
                });
                b.Margin = new Thickness(0, 0, 8, 6);
                _ledModeBtns[i] = b;
                modeRow.Children.Add(b);
            }
            ctrlStack.Children.Add(modeRow);
            ctrlStack.Children.Add(new TextBlock
            {
                Text = "注: 全部 4 种模式均由笔记本 EC 硬件驱动（亮度 0=5% / 1=50% / 2=100%）。「氛围灯」为平滑渐变效果。",
                FontSize = 11,
                Foreground = Theme.TextMuted,
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });

            // Brightness (official 3-level scale: 0=5%, 1=50%, 2=100%)
            var bGrid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            bGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            bGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            bGrid.Children.Add(new TextBlock { Text = "亮度等级", FontSize = 12.5, Foreground = Theme.TextSecondary, VerticalAlignment = VerticalAlignment.Center });
            _ledBrightSlider = new Slider { Minimum = 0, Maximum = 2, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
            _ledBrightSlider.ValueChanged += (s, e) =>
            {
                if (_suppressLedEvents) return;
                _cfg.Led.Brightness = (int)Math.Round(_ledBrightSlider.Value);
                if (_cfg.Led.Mode == 0)
                {
                    _cfg.Led.Mode = 1;
                    UpdateLedModeBtns();
                }
                _ledBrightVal.Text = FormatLedBrightness(_cfg.Led.Brightness);
                _cfg.Save();
                UpdateLedPreview();
                ScheduleLedApply();
            };
            Grid.SetColumn(_ledBrightSlider, 1);
            bGrid.Children.Add(_ledBrightSlider);
            _ledBrightVal = new TextBlock { Text = "100%", FontFamily = Theme.MonoFont, FontSize = 12.5, Foreground = Theme.TextPrimary, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_ledBrightVal, 2);
            bGrid.Children.Add(_ledBrightVal);
            ctrlStack.Children.Add(bGrid);
            sp.Children.Add(UiFactory.MakeCard(ctrlStack, new Thickness(16), new Thickness(0, 14, 0, 0)));

            // Color picker card
            var colorStack = new StackPanel();
            var zRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                var zb = UiFactory.MakeButton(zNames[i], Theme.BlueColor, () => SelectLedZone(idx));
                zb.Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0);
                _ledZoneBtns[i] = zb;
                zRow.Children.Add(zb);
            }
            colorStack.Children.Add(zRow);

            // Preset swatches
            var swRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            string[] presets = { "#00D4FF", "#3B82F6", "#8B5CF6", "#EC4899", "#EF4444", "#F59E0B", "#10B981", "#FFFFFF" };
            foreach (var hex in presets)
            {
                byte r, g, b;
                LedConfig.TryParseHex(hex, out r, out g, out b);
                string hCopy = hex;
                var sw = new Border
                {
                    Width = 28,
                    Height = 28,
                    CornerRadius = new CornerRadius(14),
                    Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b)),
                    BorderBrush = Theme.BorderStrong,
                    BorderThickness = new Thickness(1.5),
                    Margin = new Thickness(0, 0, 10, 0),
                    Cursor = Cursors.Hand
                };
                sw.MouseLeftButtonUp += (s, e) => SetCurrentZoneHex(hCopy);
                swRow.Children.Add(sw);
            }
            _ledHexVal = new TextBlock { Text = "#00D4FF", FontFamily = Theme.MonoFont, FontSize = 13, Foreground = Theme.TextPrimary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            swRow.Children.Add(_ledHexVal);
            colorStack.Children.Add(swRow);

            // RGB Sliders
            colorStack.Children.Add(MakeRgbRow("R", Theme.CrimsonColor, out _ledRSlider));
            colorStack.Children.Add(MakeRgbRow("G", Theme.EmeraldColor, out _ledGSlider));
            colorStack.Children.Add(MakeRgbRow("B", Theme.BlueColor, out _ledBSlider));

            var applyRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            applyRow.Children.Add(UiFactory.MakeButton("应用灯效到硬件", Theme.CyanColor, () => PushLedToHardware(true), true));
            _ledStatusText = new TextBlock
            {
                Text = "调整参数时会自动实时下发到硬件",
                FontSize = 12,
                Foreground = Theme.TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 0, 0)
            };
            applyRow.Children.Add(_ledStatusText);
            colorStack.Children.Add(applyRow);
            sp.Children.Add(UiFactory.MakeCard(colorStack, new Thickness(16), new Thickness(0, 14, 0, 0)));

            return sp;
        }

        private void ScheduleLedApply()
        {
            if (_ledDebounceTimer == null) return;
            _ledDebounceTimer.Stop();
            _ledDebounceTimer.Start();
        }

        private void PushLedToHardware(bool showToast)
        {
            // Snapshot config and dispatch on background thread with latest-wins coalescing
            // so dragging RGB sliders stays buttery-smooth and never blocks the WPF UI thread.
            var snap = new LedConfig
            {
                Mode = _cfg.Led.Mode,
                Brightness = _cfg.Led.Brightness,
                SyncAllZones = _cfg.Led.SyncAllZones,
                Zone1Hex = _cfg.Led.Zone1Hex,
                Zone2Hex = _cfg.Led.Zone2Hex,
                Zone3Hex = _cfg.Led.Zone3Hex,
                LogoHex = _cfg.Led.LogoHex,
                TrunkHex = _cfg.Led.TrunkHex
            };

            lock (_ledWorkerLock)
            {
                _pendingLedSnapshot = snap;
                _pendingLedForce = _pendingLedForce || showToast;
                _pendingLedToast = _pendingLedToast || showToast;
                if (_ledWorkerBusy) return;
                _ledWorkerBusy = true;
            }

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                while (true)
                {
                    LedConfig cur;
                    bool force, toast;
                    lock (_ledWorkerLock)
                    {
                        cur = _pendingLedSnapshot;
                        force = _pendingLedForce;
                        toast = _pendingLedToast;
                        _pendingLedSnapshot = null;
                        _pendingLedForce = false;
                        _pendingLedToast = false;
                        if (cur == null)
                        {
                            _ledWorkerBusy = false;
                            return;
                        }
                    }

                    int okCnt, totCnt;
                    bool ok = _wmi.ApplyLedConfig(cur, out okCnt, out totCnt, force);
                    string msg = !_wmi.IsConnected
                        ? "未连接 WMI 硬件，仅已保存配置"
                        : (ok ? string.Format("已下发灯效 ({0}/{1} 区, 0x{2:X8})", okCnt, totCnt, LedConfig.PackLedData(cur.Mode, cur.Brightness, cur.Zone1Hex)) : "灯效下发失败");

                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_ledStatusText != null)
                        {
                            _ledStatusText.Text = msg;
                            _ledStatusText.Foreground = ok ? Theme.Emerald : Theme.Amber;
                        }
                        if (toast) ShowToast(msg);
                    }));
                }
            });
        }

        private UIElement MakeRgbRow(string ch, System.Windows.Media.Color accent, out Slider slider)
        {
            var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new TextBlock { Text = ch, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(accent), VerticalAlignment = VerticalAlignment.Center });
            var sl = new Slider { Minimum = 0, Maximum = 255, TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            sl.ValueChanged += (s, e) =>
            {
                if (_suppressLedEvents) return;
                string hex = string.Format("#{0:X2}{1:X2}{2:X2}",
                    (int)_ledRSlider.Value, (int)_ledGSlider.Value, (int)_ledBSlider.Value);
                SetCurrentZoneHex(hex, false);
            };
            Grid.SetColumn(sl, 1);
            g.Children.Add(sl);
            slider = sl;
            return g;
        }

        private void SelectLedZone(int idx)
        {
            _selectedLedZone = idx;
            for (int i = 0; i < 5; i++)
            {
                bool a = (i == idx);
                _ledZoneBtns[i].Background = a ? Theme.AlphaBrush(Theme.BlueColor, 200) : Theme.AlphaBrush(Theme.BlueColor, 24);
                ((TextBlock)_ledZoneBtns[i].Child).Foreground = a ? System.Windows.Media.Brushes.White : Theme.Blue;
            }
            string hex = GetZoneHex(idx);
            byte r, g, b;
            LedConfig.TryParseHex(hex, out r, out g, out b);
            _suppressLedEvents = true;
            _ledRSlider.Value = r; _ledGSlider.Value = g; _ledBSlider.Value = b;
            _ledHexVal.Text = hex;
            _suppressLedEvents = false;
        }

        private string GetZoneHex(int idx)
        {
            switch (idx)
            {
                case 0: return _cfg.Led.Zone1Hex;
                case 1: return _cfg.Led.Zone2Hex;
                case 2: return _cfg.Led.Zone3Hex;
                case 3: return _cfg.Led.LogoHex;
                case 4: return _cfg.Led.TrunkHex;
                default: return _cfg.Led.Zone1Hex;
            }
        }

        private void SetCurrentZoneHex(string hex, bool updateSliders = true)
        {
            if (_cfg.Led.SyncAllZones)
            {
                _cfg.Led.Zone1Hex = _cfg.Led.Zone2Hex = _cfg.Led.Zone3Hex = _cfg.Led.LogoHex = _cfg.Led.TrunkHex = hex;
            }
            else
            {
                switch (_selectedLedZone)
                {
                    case 0: _cfg.Led.Zone1Hex = hex; break;
                    case 1: _cfg.Led.Zone2Hex = hex; break;
                    case 2: _cfg.Led.Zone3Hex = hex; break;
                    case 3: _cfg.Led.LogoHex = hex; break;
                    case 4: _cfg.Led.TrunkHex = hex; break;
                }
            }
            _ledHexVal.Text = hex;
            if (updateSliders)
            {
                byte r, g, b;
                LedConfig.TryParseHex(hex, out r, out g, out b);
                _suppressLedEvents = true;
                _ledRSlider.Value = r; _ledGSlider.Value = g; _ledBSlider.Value = b;
                _suppressLedEvents = false;
            }
            UpdateLedPreview();
            ScheduleLedApply();
        }

        private void UpdateLedModeBtns()
        {
            for (int i = 0; i < _ledModeCodes.Length; i++)
            {
                bool a = (_ledModeCodes[i] == _cfg.Led.Mode);
                _ledModeBtns[i].Background = a ? Theme.AlphaBrush(Theme.CyanColor, 200) : Theme.AlphaBrush(Theme.CyanColor, 24);
                ((TextBlock)_ledModeBtns[i].Child).Foreground = a ? System.Windows.Media.Brushes.White : Theme.Cyan;
            }
        }

        private static string FormatLedBrightness(int level)
        {
            if (level <= 0) return "5%";
            if (level == 1) return "50%";
            return "100%";
        }

        private void UpdateLedPreview()
        {
            byte alpha = _cfg.Led.Mode == 0 ? (byte)30 : (byte)(_cfg.Led.Brightness == 0 ? 90 : (_cfg.Led.Brightness == 1 ? 170 : 255));
            for (int i = 0; i < 5; i++)
            {
                byte r, g, b;
                string hex = _cfg.Led.SyncAllZones ? _cfg.Led.Zone1Hex : GetZoneHex(i);
                LedConfig.TryParseHex(hex, out r, out g, out b);
                _ledPreviewZones[i].Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(alpha, r, g, b));
            }
        }

        // ==================== PAGE 4: WINDOWS OPTIMIZATION ====================

        private UIElement BuildOptimizePage()
        {
            var sp = new StackPanel();

            // Header
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel();
            titleStack.Children.Add(UiFactory.MakeTitle("系统优化"));
            titleStack.Children.Add(UiFactory.MakeSub("默认读取并保留 Windows 当前状态 · 修改前自动备份原值 · 不碰电源计划与安全中心", 12));
            _optBackupBadge = new TextBlock
            {
                Text = "已备份 0 项原始设置",
                FontSize = 11,
                Foreground = Theme.Cyan,
                Margin = new Thickness(0, 5, 0, 0)
            };
            titleStack.Children.Add(_optBackupBadge);
            Grid.SetColumn(titleStack, 0);
            head.Children.Add(titleStack);

            var headBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var refreshBtn = UiFactory.MakeButton("刷新状态", Theme.BlueColor, () => RefreshOptimizePage(true));
            var restoreBtn = UiFactory.MakeButton("一键恢复默认", Theme.AmberColor, () =>
            {
                var dlg = new OptConfirmDialog(
                    "恢复默认设置",
                    "确定恢复所有通过本工具修改过的 Windows 注册表与 netsh 设置吗？",
                    string.Format("已备份 {0} 项", SystemOptimizer.GetBackupCount()),
                    null, "部分项需重启生效",
                    "确认恢复", null, null, false) { Owner = this };
                dlg.ShowDialog();
                if (dlg.Choice != OptDialogChoice.Enable) return;
                string msg = SystemOptimizer.RestoreAllDefaults();
                AppendLog("[系统优化] " + msg);
                ShowToast(msg);
                RefreshOptimizePage(false);
            });
            restoreBtn.Margin = new Thickness(8, 0, 0, 0);
            headBtns.Children.Add(refreshBtn);
            headBtns.Children.Add(restoreBtn);
            Grid.SetColumn(headBtns, 1);
            head.Children.Add(headBtns);
            sp.Children.Add(head);

            // Category tab bar
            string[] tabNames = { "游戏与性能", "清理与内存", "响应与外观", "启动项", "网络与延迟", "隐私与精简", "快捷操作", "运行库" };
            var tabBar = new WrapPanel { Margin = new Thickness(0, 14, 0, 12) };
            for (int i = 0; i < tabNames.Length; i++)
            {
                int idx = i;
                var tb = new TextBlock
                {
                    Text = tabNames[i],
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.TextSecondary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var btn = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(13, 7, 13, 7),
                    Margin = new Thickness(0, 0, 8, 6),
                    BorderThickness = new Thickness(1),
                    BorderBrush = Theme.Border,
                    Background = Theme.BgCard,
                    Cursor = Cursors.Hand,
                    Child = tb
                };
                btn.MouseEnter += (s, e) => { if (_optSelectedTab != idx) btn.Background = Theme.BgCardHover; };
                btn.MouseLeave += (s, e) => { if (_optSelectedTab != idx) btn.Background = Theme.BgCard; };
                btn.MouseLeftButtonUp += (s, e) => SwitchOptTab(idx);
                _optTabBtns[i] = btn;
                tabBar.Children.Add(btn);
            }
            sp.Children.Add(tabBar);

            // Build tweak catalog once
            _optTweaks = SystemOptimizer.BuildTweaks();
            _optToggles.Clear();

            _optTabPanels[0] = BuildOptTweakCard("游戏与性能调优", "针对游戏帧稳定性、低延迟调度与后台录屏占用进行可控优化。", OptCategory.Gaming, null);
            _optTabPanels[1] = BuildOptCleanupPanel();
            _optTabPanels[2] = BuildOptVisualPanel();
            _optTabPanels[3] = BuildOptStartupPanel();
            _optTabPanels[4] = BuildOptNetworkPanel();
            _optTabPanels[5] = BuildOptPrivacyPanel();
            _optTabPanels[6] = BuildOptQuickActionsPanel();
            _optTabPanels[7] = BuildOptRuntimesPanel();

            _optTabHost = new ContentPresenter();
            sp.Children.Add(_optTabHost);

            SwitchOptTab(0);
            return sp;
        }

        private void SwitchOptTab(int idx)
        {
            _optSelectedTab = idx;
            _optTabHost.Content = _optTabPanels[idx];
            for (int i = 0; i < _optTabBtns.Length; i++)
            {
                bool active = (i == idx);
                var b = _optTabBtns[i];
                if (b == null) continue;
                b.Background = active ? Theme.AlphaBrush(Theme.CyanColor, 34) : Theme.BgCard;
                b.BorderBrush = active ? Theme.AlphaBrush(Theme.CyanColor, 150) : Theme.Border;
                ((TextBlock)b.Child).Foreground = active ? Theme.Cyan : Theme.TextSecondary;
            }
        }

        private UIElement BuildOptTweakCard(string title, string sub, OptCategory cat, UIElement headerRight)
        {
            var stack = new StackPanel();
            var header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            hLeft.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary });
            hLeft.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Foreground = Theme.TextSecondary, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(hLeft, 0);
            header.Children.Add(hLeft);

            if (headerRight != null)
            {
                var rWrap = new ContentPresenter { Content = headerRight, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                Grid.SetColumn(rWrap, 1);
                header.Children.Add(rWrap);
            }
            stack.Children.Add(header);

            bool first = true;
            foreach (var tw in _optTweaks.Where(x => x.Category == cat && x.IsAvailable))
            {
                stack.Children.Add(BuildOptTweakRow(tw, !first));
                first = false;
            }

            return UiFactory.MakeCard(stack, new Thickness(18));
        }

        private Border BuildOptTweakRow(OptTweakInfo tw, bool topMargin)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            var titleRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = tw.Title,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = tw.IsAvailable ? Theme.TextPrimary : Theme.TextMuted
            });
            if (!string.IsNullOrEmpty(tw.HintTag))
            {
                titleRow.Children.Add(MakeOptPill(tw.HintTag, Theme.AmberColor));
            }
            if (tw.RequiresAdmin)
            {
                titleRow.Children.Add(MakeOptPill("管理员", Theme.BlueColor));
            }
            left.Children.Add(titleRow);
            left.Children.Add(new TextBlock
            {
                Text = tw.Description,
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var toggle = new ModernToggle { AccentColor = Theme.CyanColor, IsEnabled = tw.IsAvailable };
            if (!tw.IsAvailable) toggle.Opacity = 0.4;
            OptTweakInfo captured = tw;
            toggle.Toggled += val =>
            {
                if (!captured.IsAvailable) return;
                bool curState = !val;
                var dlg = new OptConfirmDialog(
                    captured.Title,
                    captured.Description,
                    curState ? "当前：已开启" : "当前：已关闭",
                    curState,
                    captured.HintTag,
                    "开启",
                    "关闭",
                    captured.RequiresAdmin ? "此项修改系统级设置（HKLM / netsh），需要管理员权限，修改前将自动备份原值。" : "修改前将自动备份原始值，可随时在顶部「一键恢复默认」。",
                    true) { Owner = this };
                dlg.ShowDialog();

                if (dlg.Choice == OptDialogChoice.Cancel)
                {
                    toggle.SetCheckedSilent(curState);
                    return;
                }

                bool targetVal = (dlg.Choice == OptDialogChoice.Enable);
                if (targetVal == curState)
                {
                    toggle.SetCheckedSilent(curState);
                    return;
                }

                string err = captured.ApplyState(targetVal);
                if (err != null)
                {
                    toggle.SetCheckedSilent(curState);
                    AppendLog("[系统优化] " + captured.Title + " 失败: " + err);
                    ShowToast(captured.Title + " 失败: " + err);
                }
                else
                {
                    toggle.SetCheckedSilent(targetVal);
                    string tag = string.IsNullOrEmpty(captured.HintTag) ? "" : "（" + captured.HintTag + "）";
                    string msg = (targetVal ? "已开启: " : "已关闭: ") + captured.Title + tag;
                    AppendLog("[系统优化] " + msg);
                    ShowToast(msg);
                    UpdateOptBackupBadge();
                }
            };
            _optToggles[tw.Id] = toggle;
            var rWrap = new ContentPresenter { Content = toggle, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(rWrap, 1);
            grid.Children.Add(rWrap);

            return new Border
            {
                Background = Theme.BgInput,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, topMargin ? 10 : 0, 0, 0),
                Child = grid
            };
        }

        private static Border MakeOptPill(string text, System.Windows.Media.Color color)
        {
            return new Border
            {
                Background = Theme.AlphaBrush(color, 34),
                BorderBrush = Theme.AlphaBrush(color, 110),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(color)
                }
            };
        }

        private UIElement BuildOptCleanupPanel()
        {
            var outer = new StackPanel();

            // Memory release card
            var memGrid = new Grid();
            memGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            memGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var memLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            memLeft.Children.Add(new TextBlock { Text = "释放空闲工作集内存", FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary });
            memLeft.Children.Add(new TextBlock { Text = "调用系统 EmptyWorkingSet 临时回收后台进程暂未使用的内存页（若进程仍需使用会重新载入，不增加物理内存容量）。", FontSize = 11.5, Foreground = Theme.TextSecondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            _optRamText = new TextBlock { Text = "当前可用物理内存: 读取中...", FontSize = 12, Foreground = Theme.Cyan, FontFamily = Theme.MonoFont, Margin = new Thickness(0, 7, 0, 0) };
            _optRamResultText = new TextBlock { Text = "", FontSize = 11.5, Foreground = Theme.Emerald, Margin = new Thickness(0, 2, 0, 0) };
            memLeft.Children.Add(_optRamText);
            memLeft.Children.Add(_optRamResultText);
            Grid.SetColumn(memLeft, 0);
            memGrid.Children.Add(memLeft);

            Border ramBtn = null;
            ramBtn = UiFactory.MakeButton("立即释放内存", Theme.EmeraldColor, () =>
            {
                if (_optBusy) return;
                _optBusy = true;
                ((TextBlock)ramBtn.Child).Text = "释放中...";
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    double freed, before, after;
                    double count = SystemOptimizer.TrimWorkingSets(out freed, out before, out after);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _optBusy = false;
                        ((TextBlock)ramBtn.Child).Text = "立即释放内存";
                        _optRamText.Text = string.Format("当前可用物理内存: {0:0} MB", after);
                        string msg = string.Format("已修剪 {0:0} 个进程工作集，可用内存 {1:0} → {2:0} MB（释放约 {3:0} MB）", count, before, after, freed);
                        _optRamResultText.Text = msg;
                        AppendLog("[系统优化] " + msg);
                        ShowToast(string.Format("已释放约 {0:0} MB 内存", freed));
                    }));
                });
            }, true);
            ramBtn.VerticalAlignment = VerticalAlignment.Center;
            ramBtn.Margin = new Thickness(14, 0, 0, 0);
            Grid.SetColumn(ramBtn, 1);
            memGrid.Children.Add(ramBtn);
            outer.Children.Add(UiFactory.MakeCard(memGrid, new Thickness(18), new Thickness(0, 0, 0, 12)));

            // Disk cache cleanup card
            var diskStack = new StackPanel();
            var diskHead = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            diskHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            diskHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dhLeft = new StackPanel();
            dhLeft.Children.Add(new TextBlock { Text = "磁盘与缓存清理", FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary });
            _optCleanSummaryText = new TextBlock { Text = "点击「扫描缓存」预览各分类可清理空间，默认仅勾选安全临时文件。", FontSize = 11.5, Foreground = Theme.TextSecondary, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
            dhLeft.Children.Add(_optCleanSummaryText);
            Grid.SetColumn(dhLeft, 0);
            diskHead.Children.Add(dhLeft);

            var dBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            dBtns.Children.Add(UiFactory.MakeButton("扫描缓存", Theme.BlueColor, StartCleanupScan));
            var cleanBtn = UiFactory.MakeButton("清理所选", Theme.CyanColor, StartCleanupRun, true);
            cleanBtn.Margin = new Thickness(8, 0, 0, 0);
            dBtns.Children.Add(cleanBtn);
            Grid.SetColumn(dBtns, 1);
            diskHead.Children.Add(dBtns);
            diskStack.Children.Add(diskHead);

            _optCleanListPanel = new StackPanel();
            diskStack.Children.Add(_optCleanListPanel);
            outer.Children.Add(UiFactory.MakeCard(diskStack, new Thickness(18)));
            return outer;
        }

        private void StartCleanupScan()
        {
            if (_optBusy) return;
            _optBusy = true;
            _optCleanSummaryText.Text = "正在后台安全扫描缓存目录，请稍候...";
            _optCleanSummaryText.Foreground = Theme.Cyan;

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var items = SystemOptimizer.ScanCleanupItems();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _optBusy = false;
                    _optCleanupItems = items;
                    RenderCleanupList();
                }));
            });
        }

        private void RenderCleanupList()
        {
            _optCleanListPanel.Children.Clear();
            long selBytes = 0;
            long totBytes = 0;
            for (int i = 0; i < _optCleanupItems.Count; i++)
            {
                var item = _optCleanupItems[i];
                totBytes += item.SizeBytes;
                if (item.Selected) selBytes += item.SizeBytes;

                var rowGrid = new Grid();
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var cb = new CheckBox { IsChecked = item.Selected, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                CleanupItemInfo captured = item;
                cb.Checked += (s, e) => { captured.Selected = true; UpdateCleanSummary(); };
                cb.Unchecked += (s, e) => { captured.Selected = false; UpdateCleanSummary(); };
                Grid.SetColumn(cb, 0);
                rowGrid.Children.Add(cb);

                var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                var titleRow = new WrapPanel();
                titleRow.Children.Add(new TextBlock { Text = item.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary });
                if (item.RequiresAdmin) titleRow.Children.Add(MakeOptPill("管理员", Theme.BlueColor));
                mid.Children.Add(titleRow);
                mid.Children.Add(new TextBlock { Text = item.Description, FontSize = 11.5, Foreground = Theme.TextSecondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
                Grid.SetColumn(mid, 1);
                rowGrid.Children.Add(mid);

                var szCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
                szCol.Children.Add(new TextBlock
                {
                    Text = SystemOptimizer.FormatBytes(item.SizeBytes),
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    FontFamily = Theme.MonoFont,
                    Foreground = item.SizeBytes > 0 ? Theme.Cyan : Theme.TextMuted,
                    HorizontalAlignment = HorizontalAlignment.Right
                });
                szCol.Children.Add(new TextBlock
                {
                    Text = item.FileCount + " 项",
                    FontSize = 10.5,
                    Foreground = Theme.TextMuted,
                    HorizontalAlignment = HorizontalAlignment.Right
                });
                Grid.SetColumn(szCol, 2);
                rowGrid.Children.Add(szCol);

                _optCleanListPanel.Children.Add(new Border
                {
                    Background = Theme.BgInput,
                    BorderBrush = Theme.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 10, 14, 10),
                    Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0),
                    Child = rowGrid
                });
            }

            _optCleanSummaryText.Text = string.Format("共发现 {0}，当前已勾选可清理 {1}（自动跳过正在占用的文件）。",
                SystemOptimizer.FormatBytes(totBytes), SystemOptimizer.FormatBytes(selBytes));
            _optCleanSummaryText.Foreground = Theme.TextSecondary;
        }

        private void UpdateCleanSummary()
        {
            long selBytes = _optCleanupItems.Where(x => x.Selected).Sum(x => x.SizeBytes);
            long totBytes = _optCleanupItems.Sum(x => x.SizeBytes);
            _optCleanSummaryText.Text = string.Format("共发现 {0}，当前已勾选可清理 {1}（自动跳过正在占用的文件）。",
                SystemOptimizer.FormatBytes(totBytes), SystemOptimizer.FormatBytes(selBytes));
        }

        private void StartCleanupRun()
        {
            if (_optBusy) return;
            if (_optCleanupItems.Count == 0) { StartCleanupScan(); return; }
            var selected = _optCleanupItems.Where(x => x.Selected).ToList();
            if (selected.Count == 0) { ShowToast("请至少勾选一个清理项"); return; }

            if (selected.Any(x => x.Id == "recycle"))
            {
                var r = MessageBox.Show("已勾选「回收站」，清空后文件无法直接恢复，确定继续？", "确认清空回收站",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return;
            }

            _optBusy = true;
            _optCleanSummaryText.Text = "正在清理所选项目...";
            _optCleanSummaryText.Foreground = Theme.Cyan;

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                long freed;
                int del, skip;
                string msg = SystemOptimizer.CleanSelectedItems(selected, out freed, out del, out skip);
                var rescanned = SystemOptimizer.ScanCleanupItems();
                // Keep user selection state after rescan
                foreach (var n in rescanned)
                {
                    var old = _optCleanupItems.FirstOrDefault(x => x.Id == n.Id);
                    if (old != null) n.Selected = old.Selected;
                }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _optBusy = false;
                    _optCleanupItems = rescanned;
                    RenderCleanupList();
                    _optCleanSummaryText.Text = msg;
                    _optCleanSummaryText.Foreground = Theme.Emerald;
                    AppendLog("[系统优化] " + msg);
                    ShowToast("已释放 " + SystemOptimizer.FormatBytes(freed));
                }));
            });
        }

        private UIElement BuildOptStartupPanel()
        {
            var stack = new StackPanel();
            var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hLeft = new StackPanel();
            hLeft.Children.Add(new TextBlock { Text = "开机启动项管理", FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary });
            hLeft.Children.Add(new TextBlock { Text = "采用与任务管理器一致的 StartupApproved 状态位，禁用不会删除原启动项，可随时恢复。", FontSize = 11.5, Foreground = Theme.TextSecondary, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            _optTaskHintText = new TextBlock { Text = "第三方计划任务: 检测中...", FontSize = 11.5, Foreground = Theme.Cyan, Margin = new Thickness(0, 5, 0, 0) };
            hLeft.Children.Add(_optTaskHintText);
            Grid.SetColumn(hLeft, 0);
            head.Children.Add(hLeft);

            var rBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            rBtns.Children.Add(UiFactory.MakeButton("启动文件夹", Theme.BlueColor, () =>
            {
                string dir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                SystemIntegration.OpenProcessSafe(dir);
            }));
            var taskBtn = UiFactory.MakeButton("任务计划程序", Theme.TextSecondaryColor, () => SystemIntegration.OpenProcessSafe("taskschd.msc"));
            taskBtn.Margin = new Thickness(8, 0, 0, 0);
            rBtns.Children.Add(taskBtn);
            Grid.SetColumn(rBtns, 1);
            head.Children.Add(rBtns);
            stack.Children.Add(head);

            _optStartupListPanel = new StackPanel();
            stack.Children.Add(_optStartupListPanel);
            return UiFactory.MakeCard(stack, new Thickness(18));
        }

        private void RenderStartupList()
        {
            _optStartupListPanel.Children.Clear();
            if (_optStartupItems.Count == 0)
            {
                _optStartupListPanel.Children.Add(new TextBlock { Text = "未发现注册表 Run 启动项。", FontSize = 12, Foreground = Theme.TextMuted, Margin = new Thickness(0, 6, 0, 6) });
                return;
            }
            for (int i = 0; i < _optStartupItems.Count; i++)
            {
                var item = _optStartupItems[i];
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
                var tRow = new WrapPanel();
                tRow.Children.Add(new TextBlock { Text = item.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary });
                tRow.Children.Add(MakeOptPill(item.ScopeLabel, item.RequiresAdmin ? Theme.BlueColor : Theme.EmeraldColor));
                left.Children.Add(tRow);
                string cmdShort = item.Command.Length > 92 ? item.Command.Substring(0, 92) + "..." : item.Command;
                left.Children.Add(new TextBlock
                {
                    Text = cmdShort,
                    ToolTip = item.Command,
                    FontSize = 10.5,
                    FontFamily = Theme.MonoFont,
                    Foreground = Theme.TextMuted,
                    Margin = new Thickness(0, 3, 0, 0)
                });
                Grid.SetColumn(left, 0);
                grid.Children.Add(left);

                var toggle = new ModernToggle { AccentColor = Theme.EmeraldColor };
                toggle.SetCheckedSilent(item.IsEnabled);
                StartupItemInfo captured = item;
                toggle.Toggled += val =>
                {
                    string err = SystemOptimizer.SetStartupItemEnabled(captured, val);
                    if (err != null)
                    {
                        toggle.SetCheckedSilent(!val);
                        ShowToast("切换启动项失败: " + err);
                        AppendLog("[系统优化] 启动项 " + captured.Name + " 切换失败: " + err);
                    }
                    else
                    {
                        string msg = (val ? "已启用启动项: " : "已禁用启动项: ") + captured.Name;
                        ShowToast(msg);
                        AppendLog("[系统优化] " + msg);
                    }
                };
                var rWrap = new ContentPresenter { Content = toggle, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(rWrap, 1);
                grid.Children.Add(rWrap);

                _optStartupListPanel.Children.Add(new Border
                {
                    Background = Theme.BgInput,
                    BorderBrush = Theme.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 9, 14, 9),
                    Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0),
                    Child = grid
                });
            }
        }

        private UIElement BuildOptNetworkPanel()
        {
            var outer = new StackPanel();
            outer.Children.Add(BuildOptTweakCard("网络栈与延迟调优", "降低多线程多媒体限速及网游 TCP 小包等待延迟。", OptCategory.Network, null));

            var dnsStack = new StackPanel();
            dnsStack.Children.Add(new TextBlock { Text = "DNS 缓存与解析切换", FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary });
            _optDnsText = new TextBlock { Text = "当前活动网卡: 读取中...", FontSize = 12, FontFamily = Theme.MonoFont, Foreground = Theme.Cyan, Margin = new Thickness(0, 5, 0, 10) };
            dnsStack.Children.Add(_optDnsText);

            var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            _optDnsBox = new ComboBox { Width = 290, Margin = new Thickness(0, 0, 10, 6) };
            foreach (var p in SystemOptimizer.DnsPresets) _optDnsBox.Items.Add(p);
            _optDnsBox.SelectedIndex = 0;
            row.Children.Add(_optDnsBox);

            var applyDnsBtn = UiFactory.MakeButton("应用 DNS", Theme.CyanColor, () =>
            {
                var preset = _optDnsBox.SelectedItem as DnsPreset;
                string msg = SystemOptimizer.ApplyDnsPreset(preset);
                _optDnsText.Text = "当前活动网卡: " + SystemOptimizer.GetActiveNicDnsSummary();
                AppendLog("[系统优化] " + msg);
                ShowToast(msg);
            }, true);
            applyDnsBtn.Margin = new Thickness(0, 0, 8, 6);
            row.Children.Add(applyDnsBtn);

            var flushBtn = UiFactory.MakeButton("刷新 DNS 缓存", Theme.BlueColor, () =>
            {
                string msg = SystemOptimizer.FlushDnsCache();
                AppendLog("[系统优化] " + msg);
                ShowToast(msg);
            });
            flushBtn.Margin = new Thickness(0, 0, 8, 6);
            row.Children.Add(flushBtn);

            Border benchBtn = null;
            benchBtn = UiFactory.MakeButton("DNS 测速", Theme.EmeraldColor, () =>
            {
                if (_optBusy) return;
                _optBusy = true;
                ((TextBlock)benchBtn.Child).Text = "测速中...";
                _optDnsBenchText.Text = "正在并发向各公共 DNS 发送真实 UDP 53 解析请求（每组 3 轮）...";
                _optDnsBenchText.Foreground = Theme.Cyan;

                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    var results = SystemOptimizer.BenchmarkDnsPresets();
                    string currentPrimary = SystemOptimizer.GetActiveNicPrimaryDns();
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _optBusy = false;
                        ((TextBlock)benchBtn.Child).Text = "DNS 测速";

                        var best = results.FirstOrDefault(r => r.IsReachable);
                        if (best == null)
                        {
                            _optDnsBenchText.Text = "测速完成：所有候选 DNS 均超时，请检查网络连接。";
                            _optDnsBenchText.Foreground = Theme.Amber;
                            MessageBox.Show("所有候选 DNS 均未在超时内响应，请检查当前网络连接。", "DNS 延迟测试",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }

                        _optDnsBenchText.Text = string.Format("推荐 DNS: {0}（平均 {1:0.0} ms，最快 {2:0.0} ms，成功率 {3}/{4}）",
                            best.Preset.Name, best.AvgMs, best.MinMs, best.SuccessCount, best.TotalRounds);
                        _optDnsBenchText.Foreground = Theme.Emerald;
                        AppendLog("[系统优化] DNS 测速完成，最快: " + best.Preset.Name + string.Format(" ({0:0.0} ms)", best.AvgMs));

                        var dlg = new DnsTestDialog(results, currentPrimary) { Owner = this };
                        dlg.ShowDialog();
                        if (dlg.ShouldApply && dlg.RecommendedPreset != null)
                        {
                            string msg = SystemOptimizer.ApplyDnsPreset(dlg.RecommendedPreset);
                            _optDnsText.Text = "当前活动网卡: " + SystemOptimizer.GetActiveNicDnsSummary();
                            for (int i = 0; i < _optDnsBox.Items.Count; i++)
                            {
                                var p = _optDnsBox.Items[i] as DnsPreset;
                                if (p != null && p.Id == dlg.RecommendedPreset.Id) { _optDnsBox.SelectedIndex = i; break; }
                            }
                            AppendLog("[系统优化] " + msg);
                            ShowToast(msg);
                        }
                    }));
                });
            }, false);
            benchBtn.Margin = new Thickness(0, 0, 0, 6);
            row.Children.Add(benchBtn);

            dnsStack.Children.Add(row);
            _optDnsBenchText = new TextBlock
            {
                Text = "提示：点击「DNS 测速」会使用真实 UDP 53 查询测试各 DNS 延迟，并弹窗推荐最快方案。",
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            };
            dnsStack.Children.Add(_optDnsBenchText);
            dnsStack.Children.Add(new TextBlock
            {
                Text = "修改 DNS 需要管理员权限，切换后会自动刷新本地解析缓存。",
                FontSize = 11,
                Foreground = Theme.TextMuted,
                Margin = new Thickness(0, 3, 0, 0)
            });

            outer.Children.Add(UiFactory.MakeCard(dnsStack, new Thickness(18), new Thickness(0, 12, 0, 0)));
            return outer;
        }

        private UIElement BuildOptVisualPanel()
        {
            var outer = new StackPanel();
            outer.Children.Add(BuildOptTweakCard("响应速度与视觉特效", "减少菜单与动画等待，或恢复 Win11 经典右键菜单与完整关机。", OptCategory.Visual,
                UiFactory.MakeButton("重启资源管理器", Theme.BlueColor, () =>
                {
                    string msg = SystemOptimizer.RestartExplorer();
                    AppendLog("[系统优化] " + msg);
                    ShowToast(msg);
                })));

            // Native win32kbase.sys RawMouseThrottle control
            var mrStack = new StackPanel();
            var mrHead = new Grid();
            mrHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mrHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var mrLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            var mrTitleRow = new WrapPanel();
            mrTitleRow.Children.Add(new TextBlock
            {
                Text = "后台鼠标消息速率限制（RawMouseThrottle）",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary
            });
            mrTitleRow.Children.Add(MakeOptPill("注销/重启生效", Theme.AmberColor));
            mrLeft.Children.Add(mrTitleRow);
            mrLeft.Children.Add(new TextBlock
            {
                Text = "控制 Windows 11 内核 win32kbase.sys 对后台窗口原始鼠标消息的节流频率（HKCU\\Control Panel\\Mouse）。",
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
            _optMouseRateText = new TextBlock
            {
                Text = "当前值: 读取中...",
                FontSize = 12,
                FontFamily = Theme.MonoFont,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.Emerald,
                Margin = new Thickness(0, 6, 0, 0)
            };
            mrLeft.Children.Add(_optMouseRateText);
            Grid.SetColumn(mrLeft, 0);
            mrHead.Children.Add(mrLeft);

            var mrRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _optMouseRateBox = new ComboBox { Width = 196, VerticalAlignment = VerticalAlignment.Center };
            foreach (var p in SystemOptimizer.MouseThrottlePresets) _optMouseRateBox.Items.Add(p);
            _optMouseRateBox.SelectedIndex = 1; // 125 Hz default
            mrRight.Children.Add(_optMouseRateBox);

            var applyBtn = UiFactory.MakeButton("应用", Theme.CyanColor, () =>
            {
                var preset = _optMouseRateBox.SelectedItem as MouseThrottlePreset;
                if (preset == null) return;
                string err = SystemOptimizer.ApplyMouseThrottle(preset);
                if (err != null)
                {
                    AppendLog("[系统优化] 后台鼠标消息速率设置失败: " + err);
                    ShowToast("设置失败: " + err);
                }
                else
                {
                    SyncMouseThrottleUi();
                    string msg = "后台鼠标消息速率已设为: " + preset.Label + "（注销或重启生效）";
                    AppendLog("[系统优化] " + msg);
                    ShowToast(msg);
                    UpdateOptBackupBadge();
                }
            }, true);
            applyBtn.Margin = new Thickness(8, 0, 0, 0);
            mrRight.Children.Add(applyBtn);

            Grid.SetColumn(mrRight, 1);
            mrHead.Children.Add(mrRight);
            mrStack.Children.Add(mrHead);

            outer.Children.Add(UiFactory.MakeCard(mrStack, new Thickness(18), new Thickness(0, 12, 0, 0)));
            return outer;
        }

        private void SyncMouseThrottleUi()
        {
            if (_optMouseRateText == null || _optMouseRateBox == null) return;
            int dur;
            bool forced;
            bool enabled = SystemOptimizer.GetMouseThrottleState(out dur, out forced);
            _optMouseRateText.Text = "当前值: " + SystemOptimizer.GetMouseThrottleSummary();
            _optMouseRateText.Foreground = enabled ? Theme.Emerald : Theme.TextSecondary;

            for (int i = 0; i < _optMouseRateBox.Items.Count; i++)
            {
                var p = _optMouseRateBox.Items[i] as MouseThrottlePreset;
                if (p == null) continue;
                if (!enabled && !p.Enabled) { _optMouseRateBox.SelectedIndex = i; return; }
                if (enabled && p.Enabled && p.DurationMs == dur) { _optMouseRateBox.SelectedIndex = i; return; }
            }
        }

        private UIElement BuildOptQuickActionsPanel()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Card 1: 软件相关
            var c1 = MakeQuickGroupCard("软件相关", new[]
            {
                MakeQuickActionBtn("加速器 / 拨号修复", "恢复 RasMan / NlaSvc / netprofm 等拨号网络服务并刷新 DNS", Theme.CyanColor, () =>
                    RunQuickActionWithConfirm("加速器 / 拨号修复", "将恢复 RasMan、RasAuto、SstpSvc、TapiSrv、Dhcp、Dnscache、NlaSvc、netprofm 服务启动类型并刷新 DNS 缓存。", null, SystemOptimizer.RepairAcceleratorDialup)),
                MakeQuickActionBtn("Hypervisor 引导（VT-X/D）", "开关 bcdedit hypervisorlaunchtype（需重启，影响 Hyper-V/WSL2）", Theme.AmberColor, () =>
                {
                    string st = SystemOptimizer.GetHypervisorLaunchState();
                    bool? curOn = st == "auto" ? (bool?)true : (st == "off" ? (bool?)false : null);
                    var dlg = new OptConfirmDialog(
                        "Hypervisor 引导（VT-X/D 冲突切换）",
                        "关闭（off）可释放虚拟化占用以解决部分游戏 VT-X/D 弹窗；开启（auto）用于 Hyper-V、WSL2、Docker 与部分模拟器。",
                        "当前：" + st,
                        curOn, "需重启",
                        "开启 (auto)",
                        "关闭 (off)",
                        "切换后必须重启电脑才会生效；若平时使用 WSL2 或虚拟机请保持开启。",
                        true) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.Choice == OptDialogChoice.Cancel) return;
                    bool en = (dlg.Choice == OptDialogChoice.Enable);
                    RunQuickActionAsync("Hypervisor 引导", () => SystemOptimizer.SetHypervisorLaunchType(en));
                }),
                MakeQuickActionBtn("模拟器 / VT 修复", "启用虚拟机平台与 Hypervisor 启动项（需重启）", Theme.EmeraldColor, () =>
                    RunQuickActionWithConfirm("模拟器 / VT 修复", "将执行 hypervisorlaunchtype auto 并启用 VirtualMachinePlatform / HypervisorPlatform 功能。", "需重启", SystemOptimizer.EnableEmulatorVirtualization)),
                MakeQuickActionBtn("内存完整性 (HVCI)", "开启或关闭 HVCI（部分外服反作弊要求开启，关闭会降低安全性）", Theme.EmeraldColor, () =>
                {
                    bool cur = SystemOptimizer.GetHvciEnabled();
                    var dlg = new OptConfirmDialog(
                        "内存完整性 (HVCI)",
                        "控制 Windows 内核隔离中的「内存完整性」开关。部分外服游戏（如无畏契约国际服）要求开启；部分老旧驱动或反作弊可能要求关闭。",
                        cur ? "当前：已开启" : "当前：已关闭",
                        cur, "需重启",
                        "开启 HVCI",
                        "关闭 HVCI",
                        "关闭内存完整性会降低系统内核防护能力；修改前会自动备份原值。",
                        true) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.Choice == OptDialogChoice.Cancel) return;
                    bool en = (dlg.Choice == OptDialogChoice.Enable);
                    RunQuickActionAsync("内存完整性 (HVCI)", () => SystemOptimizer.SetHvciEnabled(en));
                }),
                MakeQuickActionBtn("Hyper-V 全功能修复", "启用 Hyper-V 全部功能与 Hypervisor 引导（需专业版及重启）", Theme.BlueColor, () =>
                    RunQuickActionWithConfirm("Hyper-V 全功能修复", "将启用 Microsoft-Hyper-V 全部功能并设置 hypervisorlaunchtype auto，耗时可能较长。", "需专业版/重启", SystemOptimizer.EnableHyperVFull))
            });
            Grid.SetRow(c1, 0); Grid.SetColumn(c1, 0); grid.Children.Add(c1);

            // Card 2: 系统相关
            var c2 = MakeQuickGroupCard("系统相关", new[]
            {
                MakeQuickActionBtn("即插即用设备检测 (PlugPlay)", "将 PlugPlay 与 ShellHWDetection 设为自动并启动", Theme.CyanColor, () =>
                {
                    var dlg = new OptConfirmDialog(
                        "启用即插即用设备检测",
                        "将 Windows PlugPlay 与 ShellHWDetection 服务设为自动启动并立即启动（此服务为设备正常工作所必需，不提供关闭选项）。",
                        "系统关键服务",
                        true, "安全",
                        "确认开启", null, null, false) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.Choice == OptDialogChoice.Enable)
                        RunQuickActionAsync("启用即插即用设备检测", SystemOptimizer.EnablePlugAndPlay);
                }),
                MakeQuickActionBtn("数据执行保护 (DEP)", "开启或关闭系统 DEP 保护（默认推荐 OptIn 开启，需重启）", Theme.EmeraldColor, () =>
                {
                    string dep = SystemOptimizer.GetDepState();
                    bool? curOn = string.Equals(dep, "AlwaysOff", StringComparison.OrdinalIgnoreCase) ? (bool?)false
                        : (dep == "未知" ? (bool?)null : (bool?)true);
                    var dlg = new OptConfirmDialog(
                        "数据执行保护 (DEP)",
                        "DEP 可防止恶意代码在数据内存页中执行。请选择将其设为标准保护模式 (OptIn) 或关闭 (AlwaysOff)。",
                        "当前：" + dep,
                        curOn, "需重启",
                        "开启 (OptIn)",
                        "关闭 (AlwaysOff)",
                        "注意：关闭 DEP 会显著降低系统安全性，仅建议用于排查极少数老旧程序兼容性。",
                        true) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.Choice == OptDialogChoice.Cancel) return;
                    bool en = (dlg.Choice == OptDialogChoice.Enable);
                    RunQuickActionAsync("数据执行保护 (DEP)", () => SystemOptimizer.SetDepEnabled(en));
                }),
                MakeQuickActionBtn("控制流保护 (CFG)", "开启或关闭系统级 Control Flow Guard（需重启）", Theme.EmeraldColor, () =>
                {
                    var dlg = new OptConfirmDialog(
                        "控制流保护 (CFG)",
                        "通过 Set-ProcessMitigation 控制 Windows 系统级控制流保护 (CFG)。",
                        "系统安全缓解",
                        null, "需重启",
                        "开启 CFG",
                        "关闭 CFG",
                        "注意：关闭 CFG 会降低系统防漏洞利用能力，如无明确兼容性问题请保持开启。",
                        true) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.Choice == OptDialogChoice.Cancel) return;
                    bool en = (dlg.Choice == OptDialogChoice.Enable);
                    RunQuickActionAsync("控制流保护 (CFG)", () => SystemOptimizer.SetCfgEnabled(en));
                }),
                MakeQuickActionBtn("修复网络图标", "恢复主动探测并重启 NlaSvc / netprofm / Wcmsvc", Theme.BlueColor, () =>
                    RunQuickActionWithConfirm("修复网络图标", "将恢复 EnableActiveProbing=1 并重启 NlaSvc、netprofm 与 Wcmsvc 服务。", null, SystemOptimizer.RepairNetworkIcon)),
                MakeQuickActionBtn("同步系统时间", "启动 w32time 服务并强制同步 NTP 时间", Theme.CyanColor, () =>
                    RunQuickActionWithConfirm("同步系统时间", "将启动 w32time 时间服务并强制执行一次 NTP 网络校时。", null, SystemOptimizer.SyncSystemTime)),
                MakeQuickActionBtn("重置 hosts", "先自动备份原文件，再恢复默认 hosts 并刷新 DNS", Theme.AmberColor, () =>
                    RunQuickActionWithConfirm("重置 hosts", "将先备份当前 hosts 文件到同目录（hosts.bak.<时间戳>），然后重置为系统默认内容并刷新 DNS 缓存。", "自动备份", SystemOptimizer.ResetHostsFile))
            });
            Grid.SetRow(c2, 0); Grid.SetColumn(c2, 2); grid.Children.Add(c2);

            // Card 3: 快捷入口
            var c3 = MakeQuickGroupCard("快捷入口", new[]
            {
                MakeQuickActionBtn("调整声音设置", "打开 Windows 声音设置", Theme.BlueColor, () => SystemIntegration.OpenProcessSafe("ms-settings:sound")),
                MakeQuickActionBtn("更改分辨率和刷新率", "打开显示设置与刷新率入口", Theme.BlueColor, () => SystemIntegration.OpenProcessSafe("ms-settings:display")),
                MakeQuickActionBtn("打开显示卡设置", "打开 Windows 图形性能设置（通用）", Theme.BlueColor, () => SystemIntegration.OpenProcessSafe("ms-settings:display-advancedgraphics")),
                MakeQuickActionBtn("更改日期和时间", "打开日期、时间与时区设置", Theme.BlueColor, () => SystemIntegration.OpenProcessSafe("ms-settings:dateandtime")),
                MakeQuickActionBtn("更改语言和区域", "打开语言与区域格式设置", Theme.BlueColor, () => SystemIntegration.OpenProcessSafe("ms-settings:regionformatting")),
                MakeQuickActionBtn("打开内核隔离（安全中心）", "直达 Windows 安全中心内核隔离 / 内存完整性设置页", Theme.BlueColor, () => SystemIntegration.OpenProcessSafe("windowsdefender://coreisolation")),
                MakeQuickActionBtn("重启进入 BIOS", "通过 UEFI 固件命令直接重启进入 BIOS", Theme.CrimsonColor, () =>
                {
                    var dlg = new OptConfirmDialog(
                        "重启进入 BIOS",
                        "电脑将立即重启并进入 UEFI / BIOS 设置界面！",
                        "高风险操作",
                        null, "立即重启",
                        "立即重启", null,
                        "请确保已保存所有未完成的工作与打开的文档。",
                        false) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.Choice != OptDialogChoice.Enable) return;
                    string msg = SystemOptimizer.RebootToBios();
                    AppendLog("[快捷操作] " + msg);
                    ShowToast(msg);
                })
            });
            Grid.SetRow(c3, 2); Grid.SetColumn(c3, 0); grid.Children.Add(c3);

            // Card 4: 实用工具 (only genuinely working built-in tools)
            var c4 = MakeQuickGroupCard("实用工具", new[]
            {
                MakeQuickActionBtn("启动项管理", "跳转至内置「启动项」标签页", Theme.EmeraldColor, () => SwitchOptTab(3)),
                MakeQuickActionBtn("中断亲和状态查看", "内置只读检测 PCI 设备 MSI 与中断亲和策略", Theme.CyanColor, () =>
                {
                    var items = SystemOptimizer.ReadPciInterruptStatus();
                    var dlg = new InterruptStatusDialog(items) { Owner = this };
                    dlg.ShowDialog();
                })
            });
            c4.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetRow(c4, 2); Grid.SetColumn(c4, 2); grid.Children.Add(c4);

            return grid;
        }

        private Border MakeQuickGroupCard(string title, Border[] buttons)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary,
                Margin = new Thickness(0, 0, 0, 12)
            });
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i].Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0);
                stack.Children.Add(buttons[i]);
            }
            return UiFactory.MakeCard(stack, new Thickness(16));
        }

        private Border MakeQuickActionBtn(string title, string tooltip, System.Windows.Media.Color accent, Action onClick)
        {
            var normalBg = Theme.BgInput;
            var hoverBg = Theme.AlphaBrush(accent, 32);
            var normalBorder = Theme.Border;
            var hoverBorder = Theme.AlphaBrush(accent, 140);

            var tb = new TextBlock
            {
                Text = title,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = accent == Theme.TextMutedColor ? Theme.TextSecondary : Theme.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var b = new Border
            {
                Background = normalBg,
                BorderBrush = normalBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 9, 12, 9),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Child = tb
            };
            b.MouseEnter += (s, e) => { b.Background = hoverBg; b.BorderBrush = hoverBorder; };
            b.MouseLeave += (s, e) => { b.Background = normalBg; b.BorderBrush = normalBorder; };
            b.MouseLeftButtonUp += (s, e) => { if (onClick != null) onClick(); };
            return b;
        }

        private void RunQuickActionWithConfirm(string title, string confirmMsg, string hintTag, Func<string> action)
        {
            var dlg = new OptConfirmDialog(
                title, confirmMsg, null, null, hintTag,
                "确认执行", null, null, false) { Owner = this };
            dlg.ShowDialog();
            if (dlg.Choice != OptDialogChoice.Enable) return;
            RunQuickActionAsync(title, action);
        }

        private void RunQuickActionAsync(string title, Func<string> action)
        {
            if (_optBusy) { ShowToast("有其他操作正在执行，请稍候"); return; }
            _optBusy = true;
            ShowToast("正在执行: " + title + "...");
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string msg;
                try { msg = action(); }
                catch (Exception ex) { msg = "执行失败: " + ex.Message; }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _optBusy = false;
                    AppendLog("[快捷操作] " + msg);
                    ShowToast(msg);
                    MessageBox.Show(msg, title, MessageBoxButton.OK, MessageBoxImage.Information);
                }));
            });
        }

        private UIElement BuildOptRuntimesPanel()
        {
            var stack = new StackPanel();
            var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            hLeft.Children.Add(new TextBlock { Text = "运行库检测与安装", FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary });
            _optRuntimeSummaryText = new TextBlock
            {
                Text = "正在检测 Visual C++ / DirectX / WebView2 / .NET 安装状态...",
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                Margin = new Thickness(0, 3, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            hLeft.Children.Add(_optRuntimeSummaryText);
            Grid.SetColumn(hLeft, 0);
            head.Children.Add(hLeft);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            btns.Children.Add(UiFactory.MakeButton("重新检测", Theme.BlueColor, RefreshRuntimesUi));
            var installAllBtn = UiFactory.MakeButton("一键安装全部缺失", Theme.CyanColor, StartInstallMissingRuntimes, true);
            installAllBtn.Margin = new Thickness(8, 0, 0, 0);
            btns.Children.Add(installAllBtn);
            Grid.SetColumn(btns, 1);
            head.Children.Add(btns);
            stack.Children.Add(head);

            _optRuntimeListPanel = new StackPanel();
            stack.Children.Add(_optRuntimeListPanel);

            stack.Children.Add(new TextBlock
            {
                Text = "说明：安装包直连微软官方 HTTPS（TLS 1.2 + 域名与签名校验）。DirectX 旧版运行库与系统自带 .NET Framework 无官方卸载器，故不显示卸载按钮。",
                FontSize = 11,
                Foreground = Theme.TextMuted,
                Margin = new Thickness(0, 12, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });

            return UiFactory.MakeCard(stack, new Thickness(18));
        }

        private void RefreshRuntimesUi()
        {
            if (_optRuntimeListPanel == null) return;
            _optRuntimeItems = RuntimeManager.DetectAll();
            int installedCnt = _optRuntimeItems.Count(x => x.Installed);
            int missingCnt = _optRuntimeItems.Count - installedCnt;
            _optRuntimeSummaryText.Text = missingCnt == 0
                ? string.Format("已安装全部 {0}/{1} 项常见运行库，状态完整。", installedCnt, _optRuntimeItems.Count)
                : string.Format("已安装 {0}/{1} 项，缺失 {2} 项（建议按需安装）。", installedCnt, _optRuntimeItems.Count, missingCnt);
            _optRuntimeSummaryText.Foreground = missingCnt == 0 ? Theme.Emerald : Theme.Amber;

            _optRuntimeListPanel.Children.Clear();
            for (int i = 0; i < _optRuntimeItems.Count; i++)
            {
                var item = _optRuntimeItems[i];
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
                var titleRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                titleRow.Children.Add(new TextBlock
                {
                    Text = item.Name,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.TextPrimary
                });
                titleRow.Children.Add(MakeOptPill(item.Category, item.Category == "C++" ? Theme.BlueColor : (item.Category == "DirectX" ? Theme.PurpleColor : (item.Category == "WebView2" ? Theme.CyanColor : Theme.EmeraldColor))));
                titleRow.Children.Add(MakeOptPill(item.Installed ? ("已安装 · " + item.StatusDetail) : ("缺失 · " + item.StatusDetail),
                    item.Installed ? Theme.EmeraldColor : Theme.AmberColor));
                left.Children.Add(titleRow);

                var descTb = new TextBlock
                {
                    Text = item.Description,
                    FontSize = 11.5,
                    Foreground = Theme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0)
                };
                left.Children.Add(descTb);
                Grid.SetColumn(left, 0);
                row.Children.Add(left);

                var btnRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                RuntimeItemInfo captured = item;
                TextBlock capturedDesc = descTb;

                if (item.Installed && item.CanUninstall)
                {
                    Border unBtn = null;
                    unBtn = UiFactory.MakeButton("卸载", Theme.AmberColor, () =>
                    {
                        StartUninstallSingleRuntime(captured, capturedDesc, unBtn);
                    });
                    unBtn.Margin = new Thickness(0, 0, 8, 0);
                    btnRow.Children.Add(unBtn);
                }

                Border actBtn = null;
                actBtn = UiFactory.MakeButton(item.Installed ? "修复/重装" : "安装", item.Installed ? Theme.TextSecondaryColor : Theme.CyanColor, () =>
                {
                    StartInstallSingleRuntime(captured, capturedDesc, actBtn);
                }, !item.Installed);
                btnRow.Children.Add(actBtn);
                Grid.SetColumn(btnRow, 1);
                row.Children.Add(btnRow);

                _optRuntimeListPanel.Children.Add(new Border
                {
                    Background = Theme.BgInput,
                    BorderBrush = item.Installed ? Theme.Border : Theme.AlphaBrush(Theme.AmberColor, 100),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 10, 14, 10),
                    Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0),
                    Child = row
                });
            }
        }

        private void StartUninstallSingleRuntime(RuntimeItemInfo item, TextBlock statusLine, Border btn)
        {
            if (_optBusy) { ShowToast("有其他任务正在执行，请稍候"); return; }
            string warn = item.Id == "webview2"
                ? "警告：大量 Windows 应用与系统组件依赖 WebView2，卸载后相关界面可能无法打开！"
                : "警告：卸载后依赖此运行库的游戏或软件可能报错无法启动！";
            var dlg = new OptConfirmDialog(
                "卸载 " + item.Name,
                string.Format("将调用系统注册的官方卸载程序移除：\n{0}（{1}）", item.Name, item.StatusDetail),
                "已安装",
                true,
                "需管理员",
                "确认卸载",
                null, warn, false) { Owner = this };
            dlg.ShowDialog();
            if (dlg.Choice != OptDialogChoice.Enable) return;

            _optBusy = true;
            ((TextBlock)btn.Child).Text = "卸载中...";
            statusLine.Foreground = Theme.Amber;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string msg;
                bool ok = RuntimeManager.Uninstall(item, prog =>
                {
                    Dispatcher.BeginInvoke(new Action(() => { statusLine.Text = prog; }));
                }, out msg);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _optBusy = false;
                    AppendLog("[运行库] " + msg);
                    ShowToast(msg);
                    RefreshRuntimesUi();
                    if (!ok)
                    {
                        var errDlg = new OptConfirmDialog("运行库卸载提示", msg, "未完成", null, null, "知道了", null, null, false) { Owner = this };
                        errDlg.ShowDialog();
                    }
                }));
            });
        }

        private void StartInstallSingleRuntime(RuntimeItemInfo item, TextBlock statusLine, Border btn)
        {
            if (_optBusy) { ShowToast("有其他任务正在执行，请稍候"); return; }
            var dlg = new OptConfirmDialog(
                (item.Installed ? "修复 / 重装 " : "安装 ") + item.Name,
                string.Format("{0}\n\n来源：微软官方下载（{1}）\n当前状态：{2}", item.Description, item.DownloadUrl, item.StatusDetail),
                item.Installed ? "已安装" : "未安装",
                item.Installed,
                "需联网/管理员",
                item.Installed ? "确认重装" : "立即安装",
                null, null, false) { Owner = this };
            dlg.ShowDialog();
            if (dlg.Choice != OptDialogChoice.Enable) return;

            _optBusy = true;
            ((TextBlock)btn.Child).Text = "执行中...";
            statusLine.Foreground = Theme.Cyan;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string msg;
                bool ok = RuntimeManager.DownloadAndInstall(item, prog =>
                {
                    Dispatcher.BeginInvoke(new Action(() => { statusLine.Text = prog; }));
                }, out msg);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _optBusy = false;
                    AppendLog("[运行库] " + msg);
                    ShowToast(msg);
                    RefreshRuntimesUi();
                    if (!ok)
                    {
                        var errDlg = new OptConfirmDialog("运行库安装提示", msg, "未完成", false, null, "知道了", null, null, false) { Owner = this };
                        errDlg.ShowDialog();
                    }
                }));
            });
        }

        private void StartInstallMissingRuntimes()
        {
            if (_optBusy) { ShowToast("有其他任务正在执行，请稍候"); return; }
            var missing = _optRuntimeItems.Where(x => !x.Installed).ToList();
            if (missing.Count == 0) { ShowToast("所有常见运行库均已安装，无需操作"); return; }

            string names = string.Join("\n", missing.Select(m => "• " + m.Name).ToArray());
            var dlg = new OptConfirmDialog(
                string.Format("一键安装全部缺失运行库（{0} 项）", missing.Count),
                "将从微软官方地址依次下载并静默安装以下缺失项：\n\n" + names,
                "缺失 " + missing.Count + " 项",
                false, "需联网/管理员",
                "开始安装", null, null, false) { Owner = this };
            dlg.ShowDialog();
            if (dlg.Choice != OptDialogChoice.Enable) return;

            _optBusy = true;
            _optRuntimeSummaryText.Foreground = Theme.Cyan;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                int okCnt = 0;
                var errors = new List<string>();
                for (int i = 0; i < missing.Count; i++)
                {
                    var it = missing[i];
                    int curIdx = i + 1;
                    string msg;
                    bool ok = RuntimeManager.DownloadAndInstall(it, prog =>
                    {
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            _optRuntimeSummaryText.Text = string.Format("正在处理 ({0}/{1}) {2}：{3}", curIdx, missing.Count, it.Name, prog);
                        }));
                    }, out msg);
                    if (ok) okCnt++;
                    else errors.Add("• " + it.Name + "：" + msg);
                }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _optBusy = false;
                    string summary = errors.Count == 0
                        ? string.Format("已成功安装全部 {0} 项缺失运行库。", okCnt)
                        : string.Format("已完成 {0}/{1} 项，失败 {2} 项：\n{3}", okCnt, missing.Count, errors.Count, string.Join("\n", errors.ToArray()));
                    AppendLog("[运行库] " + summary);
                    ShowToast(string.Format("运行库安装完成：{0}/{1}", okCnt, missing.Count));
                    RefreshRuntimesUi();
                    var resDlg = new OptConfirmDialog("批量安装结果", summary, null, null, null, "知道了", null, null, false) { Owner = this };
                    resDlg.ShowDialog();
                }));
            });
        }

        private UIElement BuildOptPrivacyPanel()
        {
            var outer = new StackPanel();

            // Feedback frequency selector (matches Windows Settings: Privacy > Diagnostics & feedback > Feedback frequency)
            var fbGrid = new Grid();
            fbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fbGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var fbLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            fbLeft.Children.Add(new TextBlock
            {
                Text = "反馈频率（同步 Windows 设置）",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary
            });
            fbLeft.Children.Add(new TextBlock
            {
                Text = "选择 Windows 要求你提供反馈的频率，直接读写 HKCU\\Software\\Microsoft\\Siuf\\Rules。",
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            });
            Grid.SetColumn(fbLeft, 0);
            fbGrid.Children.Add(fbLeft);

            var fbRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _optFeedbackBox = new ComboBox { Width = 148, VerticalAlignment = VerticalAlignment.Center };
            foreach (var opt in SystemOptimizer.FeedbackOptions) _optFeedbackBox.Items.Add(opt);
            _optFeedbackBox.SelectedIndex = 0;
            _optFeedbackBox.SelectionChanged += (s, e) =>
            {
                if (_suppressOptEvents) return;
                var sel = _optFeedbackBox.SelectedItem as FeedbackOption;
                if (sel == null) return;
                string err = SystemOptimizer.SetFeedbackFrequency(sel.Value);
                if (err != null)
                {
                    AppendLog("[系统优化] 反馈频率设置失败: " + err);
                    ShowToast("反馈频率设置失败: " + err);
                    SyncFeedbackDropdown();
                }
                else
                {
                    string msg = "反馈频率已设为: " + sel.Label;
                    AppendLog("[系统优化] " + msg);
                    ShowToast(msg);
                    UpdateOptBackupBadge();
                }
            };
            fbRight.Children.Add(_optFeedbackBox);

            var openSetBtn = UiFactory.MakeButton("系统设置", Theme.BlueColor, () =>
            {
                SystemIntegration.OpenProcessSafe("ms-settings:privacy-feedback");
            });
            openSetBtn.Margin = new Thickness(8, 0, 0, 0);
            fbRight.Children.Add(openSetBtn);

            Grid.SetColumn(fbRight, 1);
            fbGrid.Children.Add(fbRight);
            outer.Children.Add(UiFactory.MakeCard(fbGrid, new Thickness(18), new Thickness(0, 0, 0, 12)));

            outer.Children.Add(BuildOptTweakCard("隐私与遥测精简", "减少广告追踪、联网搜索建议与不必要的后台驻留，不影响安全防护。", OptCategory.Privacy, null));
            return outer;
        }

        private void SyncFeedbackDropdown()
        {
            if (_optFeedbackBox == null) return;
            _suppressOptEvents = true;
            try
            {
                var cur = SystemOptimizer.GetFeedbackFrequency();
                for (int i = 0; i < _optFeedbackBox.Items.Count; i++)
                {
                    var opt = _optFeedbackBox.Items[i] as FeedbackOption;
                    if (opt != null && opt.Value == cur)
                    {
                        _optFeedbackBox.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally
            {
                _suppressOptEvents = false;
            }
        }

        private void RefreshOptimizePage(bool scanCleanup)
        {
            _optLoadedOnce = true;
            UpdateOptBackupBadge();

            // Sync all registry tweak toggles from live Windows state
            foreach (var tw in _optTweaks)
            {
                ModernToggle t;
                if (_optToggles.TryGetValue(tw.Id, out t))
                {
                    bool on = false;
                    try { on = tw.ReadState(); } catch { }
                    t.SetCheckedSilent(on);
                }
            }

            // Live RAM, DNS, Mouse Throttle, Runtimes & Feedback frequency
            SyncMouseThrottleUi();
            SyncFeedbackDropdown();
            RefreshRuntimesUi();
            if (_optRamText != null)
                _optRamText.Text = string.Format("当前可用物理内存: {0:0} MB", SystemOptimizer.GetAvailablePhysicalMb());
            if (_optDnsText != null)
                _optDnsText.Text = "当前活动网卡: " + SystemOptimizer.GetActiveNicDnsSummary();

            // Startup items (fast local registry read)
            _optStartupItems = SystemOptimizer.GetStartupItems();
            RenderStartupList();

            // Scheduled task count (async so UI stays instant)
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                int cnt = SystemOptimizer.GetThirdPartyScheduledTaskCount();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_optTaskHintText != null)
                        _optTaskHintText.Text = cnt >= 0
                            ? string.Format("检测到约 {0} 个第三方计划任务（点击右侧打开「任务计划程序」排查）。", cnt)
                            : "无法读取计划任务列表。";
                }));
            });

            if (scanCleanup) StartCleanupScan();
        }

        private void UpdateOptBackupBadge()
        {
            if (_optBackupBadge != null)
                _optBackupBadge.Text = string.Format("已备份 {0} 项原始设置", SystemOptimizer.GetBackupCount());
        }

        // ==================== PAGE 5: DEVICES & SETTINGS ====================

        private UIElement BuildSettingsPage()
        {
            var sp = new StackPanel();
            sp.Children.Add(UiFactory.MakeTitle("设备与设置"));
            sp.Children.Add(UiFactory.MakeSub("自启动、系统托盘、显卡显示模式、WMI 硬件诊断与实时指令日志", 12));

            // App settings
            var appStack = new StackPanel();
            _autoStartToggle = new ModernToggle { AccentColor = Theme.CyanColor };
            _autoStartToggle.Toggled += val =>
            {
                string err;
                if (SystemIntegration.SetAutoStart(val, out err))
                {
                    _cfg.StartWithWindows = val;
                    _cfg.Save();
                    ShowToast(val ? "已设置随 Windows 登录启动（托盘静默）" : "已取消开机自启动");
                }
                else
                {
                    _autoStartToggle.SetCheckedSilent(!val);
                    ShowToast("设置自启动失败: " + err);
                }
            };
            appStack.Children.Add(UiFactory.MakeSettingRow("随 Windows 登录自动启动", "注册管理员计划任务（登录后免 UAC 弹窗静默启动到托盘，不限制电池运行）", _autoStartToggle));

            _minToTrayToggle = new ModernToggle { AccentColor = Theme.BlueColor };
            _minToTrayToggle.Toggled += val => { _cfg.MinimizeToTray = val; _cfg.Save(); };
            appStack.Children.Add(UiFactory.MakeSettingRow("关闭窗口时最小化到托盘", "关闭时继续在后台执行风扇温控与热键监听", _minToTrayToggle, true));

            _pollBox = new ComboBox { Width = 140 };
            _pollBox.Items.Add("1000 ms");
            _pollBox.Items.Add("1500 ms");
            _pollBox.Items.Add("2500 ms");
            _pollBox.Items.Add("5000 ms");
            _pollBox.SelectionChanged += (s, e) =>
            {
                int[] vals = { 1000, 1500, 2500, 5000 };
                if (_pollBox.SelectedIndex >= 0 && _pollBox.SelectedIndex < vals.Length)
                {
                    _cfg.PollIntervalMs = vals[_pollBox.SelectedIndex];
                    _cfg.Save();
                    _pollTimer.Interval = TimeSpan.FromMilliseconds(_cfg.PollIntervalMs);
                }
            };
            appStack.Children.Add(UiFactory.MakeSettingRow("监控采样间隔", "间隔越大占用越低（最小化到托盘时自动暂停 UI 重绘）", _pollBox, true));

            _autoUpdateToggle = new ModernToggle { AccentColor = Theme.EmeraldColor };
            _autoUpdateToggle.Toggled += val => { _cfg.AutoCheckUpdates = val; _cfg.Save(); };
            appStack.Children.Add(UiFactory.MakeSettingRow("启动时自动检测 GitHub 更新", "仅在发现新版本时弹窗询问，静默检查不打扰日常使用", _autoUpdateToggle, true));

            var updBtns = new StackPanel { Orientation = Orientation.Horizontal };
            updBtns.Children.Add(UiFactory.MakeButton("检查更新", Theme.CyanColor, () => RunUpdateCheck(true), false));
            var relPage = UiFactory.MakeButton("打开发布页", Theme.TextSecondaryColor, () => SystemIntegration.OpenProcessSafe(UpdateChecker.ReleasesPageUrl));
            relPage.Margin = new Thickness(8, 0, 0, 0);
            updBtns.Children.Add(relPage);
            var updRow = UiFactory.MakeSettingRow("版本更新 (" + UpdateChecker.GetCurrentVersionString() + ")", "检查 GitHub Releases 最新版本", updBtns, true);
            _updateStatusText = (TextBlock)((StackPanel)((Grid)updRow.Child).Children[0]).Children[1];
            appStack.Children.Add(updRow);
            sp.Children.Add(UiFactory.MakeCard(appStack, new Thickness(16), new Thickness(0, 16, 0, 0)));

            // Display / GPU hardware capabilities
            var hwStack = new StackPanel();
            hwStack.Children.Add(new TextBlock { Text = "硬件扩展开关", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimary, Margin = new Thickness(0, 0, 0, 10) });

            // Official DDS codes verified via LeishenCC & live RW_GMWMI: 1=Hybrid, 2=Discrete, 3=UMA
            var ddsBtns = new StackPanel { Orientation = Orientation.Horizontal };
            _ddsModeBtns[0] = UiFactory.MakeButton("混合输出", Theme.CyanColor, () => { _wmi.SetDisplayMode(1); UpdateDisplayModeUi(); ShowToast("已发送 DDS 切换: 混合输出 (1)，部分机型需重启"); });
            _ddsModeBtns[0].Tag = Theme.CyanColor;
            _ddsModeBtns[1] = UiFactory.MakeButton("独显直连", Theme.AmberColor, () => { _wmi.SetDisplayMode(2); UpdateDisplayModeUi(); ShowToast("已发送 DDS 切换: 独显直连 (2)，部分机型需重启"); });
            _ddsModeBtns[1].Tag = Theme.AmberColor;
            _ddsModeBtns[1].Margin = new Thickness(8, 0, 0, 0);
            _ddsModeBtns[2] = UiFactory.MakeButton("核显 UMA", Theme.BlueColor, () => { _wmi.SetDisplayMode(3); UpdateDisplayModeUi(); ShowToast("已发送 DDS 切换: 核显 UMA (3)，部分机型需重启"); });
            _ddsModeBtns[2].Tag = Theme.BlueColor;
            _ddsModeBtns[2].Margin = new Thickness(8, 0, 0, 0);
            for (int di = 0; di < 3; di++)
                _ddsModeBtns[di].MouseLeave += (s, e) => UpdateDisplayModeUi();
            ddsBtns.Children.Add(_ddsModeBtns[0]);
            ddsBtns.Children.Add(_ddsModeBtns[1]);
            ddsBtns.Children.Add(_ddsModeBtns[2]);
            var ddsRow = UiFactory.MakeSettingRow("显卡输出模式 (DDS / MUX)", "启动时自动读取当前模式（1=混合 / 2=独显直连 / 3=核显 UMA）", ddsBtns);
            _ddsInfoText = (TextBlock)((StackPanel)((Grid)ddsRow.Child).Children[0]).Children[1];
            hwStack.Children.Add(ddsRow);

            var hsrBtns = new StackPanel { Orientation = Orientation.Horizontal };
            hsrBtns.Children.Add(UiFactory.MakeButton("档位 1", Theme.BlueColor, () => { _wmi.SetHsrMode(1); ShowToast("已切换 HSR: 档位 1"); }));
            var hsrOn = UiFactory.MakeButton("档位 2", Theme.EmeraldColor, () => { _wmi.SetHsrMode(2); ShowToast("已切换 HSR: 档位 2"); });
            hsrOn.Margin = new Thickness(8, 0, 0, 0);
            hsrBtns.Children.Add(hsrOn);
            var hsrRow = UiFactory.MakeSettingRow("HSR 刷新率模式", "通过 BIOS WMI 切换屏幕高刷状态", hsrBtns, true);
            _hsrInfoText = (TextBlock)((StackPanel)((Grid)hsrRow.Child).Children[0]).Children[1];
            hwStack.Children.Add(hsrRow);

            var camBtns = new StackPanel { Orientation = Orientation.Horizontal };
            camBtns.Children.Add(UiFactory.MakeButton("启用摄像头", Theme.EmeraldColor, () => { string m; SystemIntegration.SetCameraEnabled(true, out m); AppendLog(m); ShowToast(m); }));
            var camOff = UiFactory.MakeButton("禁用摄像头", Theme.CrimsonColor, () => { string m; SystemIntegration.SetCameraEnabled(false, out m); AppendLog(m); ShowToast(m); });
            camOff.Margin = new Thickness(8, 0, 0, 0);
            camBtns.Children.Add(camOff);
            hwStack.Children.Add(UiFactory.MakeSettingRow("摄像头设备开关", "通过系统 pnputil.exe 启用/禁用（需要管理员权限）", camBtns, true));
            sp.Children.Add(UiFactory.MakeCard(hwStack, new Thickness(16), new Thickness(0, 14, 0, 0)));

            // Diagnostics + Log viewer
            var diagStack = new StackPanel();
            var diagHdr = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            diagHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            diagHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            diagHdr.Children.Add(new TextBlock { Text = "WMI 硬件诊断与日志", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimary, VerticalAlignment = VerticalAlignment.Center });

            var diagBtns = new StackPanel { Orientation = Orientation.Horizontal };
            diagBtns.Children.Add(UiFactory.MakeButton("重连 WMI", Theme.CyanColor, () => { ReconnectWmi(true); ShowToast(_wmi.IsConnected ? "WMI 已重新连接" : "未检测到 RW_GMWMI"); }));
            var cfgBtn = UiFactory.MakeButton("打开配置目录", Theme.TextSecondaryColor, () => { System.IO.Directory.CreateDirectory(AppConfig.ConfigDir); SystemIntegration.OpenProcessSafe("explorer.exe", AppConfig.ConfigDir); });
            cfgBtn.Margin = new Thickness(8, 0, 0, 0);
            diagBtns.Children.Add(cfgBtn);
            Grid.SetColumn(diagBtns, 1);
            diagHdr.Children.Add(diagBtns);
            diagStack.Children.Add(diagHdr);

            _diagText = new TextBlock
            {
                FontFamily = Theme.MonoFont,
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            diagStack.Children.Add(_diagText);

            _logBox = new TextBlock
            {
                FontFamily = Theme.MonoFont,
                FontSize = 11,
                Foreground = Theme.TextPrimary,
                TextWrapping = TextWrapping.Wrap
            };
            diagStack.Children.Add(new Border
            {
                Background = Theme.BgInput,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                MaxHeight = 180,
                Child = new ScrollViewer { Content = _logBox, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            });
            sp.Children.Add(UiFactory.MakeCard(diagStack, new Thickness(16), new Thickness(0, 14, 0, 0)));

            return sp;
        }

        private void UpdateDiagnosticsPanel()
        {
            if (_diagText == null) return;
            var c = _wmi.Capabilities;
            var sb = new StringBuilder();
            sb.AppendLine("WMI 状态: " + (c.Connected ? "已连接 (" + c.InstanceName + ")" : "未连接 (" + (_wmi.LastError ?? "无") + ")"));
            sb.AppendLine(string.Format("管理员权限: {0}  |  GPU NVML: {1}",
                SystemIntegration.IsAdministrator() ? "是" : "否",
                string.IsNullOrEmpty(_telemetry.GpuName) ? "未加载" : _telemetry.GpuName));
            sb.AppendLine(string.Format("硬件能力: 3风扇={0}  DDS={1}  HSR={2}  摄像头={3}  TypeC={4}",
                c.Support3Fan ? "是" : "否", c.SupportDds ? "是" : "否", c.SupportHsr ? "是" : "否",
                c.SupportCamera ? "是" : "否", c.IsTypeCAdapter ? "是" : "否"));
            sb.AppendLine("配置文件: " + AppConfig.ConfigPath);
            _diagText.Text = sb.ToString().TrimEnd();

            UpdateDisplayModeUi();
            if (_hsrInfoText != null)
                _hsrInfoText.Text = c.SupportHsr ? "检测到硬件支持 HSR（当前值: " + c.HsrStatus + "）" : "当前未检测到 HSR 支持标志";
        }

        private static string FormatDisplayModeName(int mode)
        {
            switch (mode)
            {
                case 1: return "混合输出";
                case 2: return "独显直连";
                case 3: return "核显 UMA";
                default: return "未知 (" + mode + ")";
            }
        }

        private void UpdateDisplayModeUi()
        {
            var c = _wmi.Capabilities;
            for (int i = 0; i < 3; i++)
            {
                if (_ddsModeBtns[i] == null) continue;
                bool active = c.Connected && (c.DisplayStatus == i + 1);
                var accent = (System.Windows.Media.Color)_ddsModeBtns[i].Tag;
                _ddsModeBtns[i].Background = active ? Theme.AlphaBrush(accent, 215) : Theme.AlphaBrush(accent, 26);
                _ddsModeBtns[i].BorderBrush = Theme.AlphaBrush(accent, active ? (byte)255 : (byte)110);
                ((TextBlock)_ddsModeBtns[i].Child).Foreground = active ? System.Windows.Media.Brushes.White : new SolidColorBrush(accent);
            }
            if (_ddsInfoText != null)
            {
                if (!c.Connected)
                {
                    _ddsInfoText.Text = "未连接 WMI，无法检测当前显卡输出模式";
                    _ddsInfoText.Foreground = Theme.TextSecondary;
                }
                else if (c.DisplayStatus >= 1 && c.DisplayStatus <= 3)
                {
                    string txt = "当前模式: " + FormatDisplayModeName(c.DisplayStatus) + " (" + c.DisplayStatus + ")";
                    if (c.InitDisplayStatus >= 1 && c.InitDisplayStatus <= 3 && c.InitDisplayStatus != c.DisplayStatus)
                        txt += "  ·  待生效: " + FormatDisplayModeName(c.InitDisplayStatus);
                    if (!c.SupportDds)
                        txt += "  ·  （固件未置 DDS 标志，仅作参考）";
                    _ddsInfoText.Text = txt;
                    _ddsInfoText.Foreground = Theme.Cyan;
                }
                else
                {
                    _ddsInfoText.Text = "未检测到有效显示模式标志 (返回值: " + c.DisplayStatus + ")";
                    _ddsInfoText.Foreground = Theme.TextSecondary;
                }
            }
        }

        private void SyncAllControlsFromConfig()
        {
            _suppressPowerEvents = true;
            _suppressLedEvents = true;
            try
            {
                _dashAutoBootToggle.SetCheckedSilent(_cfg.AutoApplyPowerPlanOnBoot);
                _dashWinKeyToggle.SetCheckedSilent(_cfg.WinKeyLocked);
                _pwrAutoBootToggle.SetCheckedSilent(_cfg.AutoApplyPowerPlanOnBoot);
                _pwrBootHwToggle.SetCheckedSilent(_cfg.ApplyHardwareModeOnBoot);
                _pwrAcDcToggle.SetCheckedSilent(_cfg.AutoSwitchOnPowerLineChange);
                _pwrSyncToggle.SetCheckedSilent(_cfg.SyncWindowsPowerPlanWithMode);
                _pwrTypeCToggle.SetCheckedSilent(_cfg.ForceOfficeOnTypeC);
                _bootModeBox.SelectedIndex = _cfg.BootTargetMode;
                _acModeBox.SelectedIndex = _cfg.AcTargetMode;
                _dcModeBox.SelectedIndex = _cfg.DcTargetMode;

                _fanEnableToggle.SetCheckedSilent(_cfg.CustomFanEnabled);
                _fanFixedToggle.SetCheckedSilent(_cfg.FixedFanMode);
                _fixedCpuSlider.Value = _cfg.FixedCpuFanSpeed;
                _fixedGpuSlider.Value = _cfg.FixedGpuFanSpeed;
                _fixedSysSlider.Value = _cfg.FixedSysFanSpeed;
                _hystSlider.Value = _cfg.FanHysteresisC;
                _hystVal.Text = _cfg.FanHysteresisC + " °C";
                UpdateFanModeVisibility();
                UpdateMaxBoostBtn();

                _ledSyncToggle.SetCheckedSilent(_cfg.Led.SyncAllZones);
                _ledBrightSlider.Value = Math.Max(0, Math.Min(2, _cfg.Led.Brightness));
                _ledBrightVal.Text = FormatLedBrightness(_cfg.Led.Brightness);
                UpdateLedModeBtns();
                SelectLedZone(0);
                UpdateLedPreview();

                _autoStartToggle.SetCheckedSilent(_cfg.StartWithWindows);
                _minToTrayToggle.SetCheckedSilent(_cfg.MinimizeToTray);
                if (_autoUpdateToggle != null) _autoUpdateToggle.SetCheckedSilent(_cfg.AutoCheckUpdates);
                int[] pVals = { 1000, 1500, 2500, 5000 };
                int pIdx = Array.IndexOf(pVals, _cfg.PollIntervalMs);
                _pollBox.SelectedIndex = pIdx >= 0 ? pIdx : 1;

                UpdateModeCardsVisual();
                UpdateTrayLabels();
            }
            finally
            {
                _suppressPowerEvents = false;
                _suppressLedEvents = false;
            }
        }

        // ==================== SYSTEM TRAY ====================

        private void ApplyWindowIcon()
        {
            try
            {
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("ThunderControl.ico"))
                {
                    if (s != null)
                    {
                        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(
                            s,
                            System.Windows.Media.Imaging.BitmapCreateOptions.None,
                            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                        var best = decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
                        if (best != null)
                        {
                            best.Freeze();
                            Icon = best;
                            return;
                        }
                    }
                }
            }
            catch { }

            try
            {
                using (var ic = SystemIntegration.CreateAppIcon(48))
                {
                    if (ic != null)
                    {
                        var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                            ic.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        Icon = src;
                    }
                }
            }
            catch { }
        }

        private void InitTrayIcon()
        {
            _appIcon = SystemIntegration.CreateAppIcon(32);
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("打开 ThunderControl", null, (s, e) => RestoreFromTray());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("模式: 狂暴高性能", null, (s, e) => SetPerformanceMode(PerformanceMode.HighPerformance));
            menu.Items.Add("模式: 均衡游戏", null, (s, e) => SetPerformanceMode(PerformanceMode.Gaming));
            menu.Items.Add("模式: 静音办公", null, (s, e) => SetPerformanceMode(PerformanceMode.Office));
            menu.Items.Add(new Forms.ToolStripSeparator());
            _trayAutoPlanItem = new Forms.ToolStripMenuItem("开机自动修改电源计划");
            _trayAutoPlanItem.Click += (s, e) =>
            {
                _cfg.AutoApplyPowerPlanOnBoot = !_cfg.AutoApplyPowerPlanOnBoot;
                _cfg.Save();
                _dashAutoBootToggle.SetCheckedSilent(_cfg.AutoApplyPowerPlanOnBoot);
                _pwrAutoBootToggle.SetCheckedSilent(_cfg.AutoApplyPowerPlanOnBoot);
                UpdateTrayLabels();
            };
            menu.Items.Add(_trayAutoPlanItem);

            _trayWinKeyItem = new Forms.ToolStripMenuItem("锁定 Win 键");
            _trayWinKeyItem.Click += (s, e) =>
            {
                _cfg.WinKeyLocked = !_cfg.WinKeyLocked;
                _cfg.Save();
                _wmi.SetWinKeyLock(_cfg.WinKeyLocked);
                _dashWinKeyToggle.SetCheckedSilent(_cfg.WinKeyLocked);
                UpdateTrayLabels();
            };
            menu.Items.Add(_trayWinKeyItem);

            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出", null, (s, e) => { _forceExit = true; Close(); });

            _trayIcon = new Forms.NotifyIcon
            {
                Icon = _appIcon,
                Text = "ThunderControl",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();
            _trayIcon.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) RestoreFromTray(); };
        }

        private void UpdateTrayLabels()
        {
            if (_trayAutoPlanItem != null) _trayAutoPlanItem.Checked = _cfg.AutoApplyPowerPlanOnBoot;
            if (_trayWinKeyItem != null) _trayWinKeyItem.Checked = _cfg.WinKeyLocked;
        }

        private void RestoreFromTray()
        {
            ShowInTaskbar = true;
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            OnPollTick();
        }

        private void OnWindowStateChanged(object sender, EventArgs e)
        {
            // Keep minimized window visible in the taskbar so users can always find its icon.
            // Only clicking the Close (X) button hides the app into the system tray when MinimizeToTray is enabled.
            if (WindowState == WindowState.Normal)
            {
                ShowInTaskbar = true;
            }
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_forceExit && _cfg.MinimizeToTray)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
            _pollTimer.Stop();
            _ipcStopping = true;
            if (_toastTimer != null) _toastTimer.Stop();
            if (_ledDebounceTimer != null) _ledDebounceTimer.Stop();
            // Always hand fan control back to EC on exit so fans never stay stuck at last manual speed
            try { _fan.HandBackToEc(_wmi); } catch { }
            _cfg.Save();
            _wmi.Dispose();
            _telemetry.Dispose();
            if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
            if (_appIcon != null) _appIcon.Dispose();
        }

        // ==================== DARK CONTROL TEMPLATES ====================

        private void ApplyDarkStyles()
        {
            // Dark ComboBox styling
            var cbStyle = new Style(typeof(ComboBox));
            cbStyle.Setters.Add(new Setter(Control.ForegroundProperty, Theme.TextPrimary));
            cbStyle.Setters.Add(new Setter(Control.BackgroundProperty, Theme.BgInput));
            cbStyle.Setters.Add(new Setter(Control.BorderBrushProperty, Theme.BorderStrong));
            cbStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            cbStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
            cbStyle.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
            cbStyle.Setters.Add(new Setter(Control.FontFamilyProperty, Theme.UiFont));

            var cbItemStyle = new Style(typeof(ComboBoxItem));
            cbItemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Theme.BgCard));
            cbItemStyle.Setters.Add(new Setter(Control.ForegroundProperty, Theme.TextPrimary));
            cbItemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 7, 10, 7)));
            var hoverTrig = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
            hoverTrig.Setters.Add(new Setter(Control.BackgroundProperty, Theme.AlphaBrush(Theme.CyanColor, 55)));
            cbItemStyle.Triggers.Add(hoverTrig);
            Resources.Add(typeof(ComboBoxItem), cbItemStyle);

            // Clean ComboBox ControlTemplate (dark background + cyan arrow)
            var tpl = new ControlTemplate(typeof(ComboBox));
            var root = new FrameworkElementFactory(typeof(Grid));
            var toggle = new FrameworkElementFactory(typeof(ToggleButton));
            toggle.Name = "ToggleButton";
            toggle.SetValue(ToggleButton.FocusableProperty, false);
            toggle.SetValue(ToggleButton.ClickModeProperty, ClickMode.Press);
            toggle.SetBinding(ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding("IsDropDownOpen") { Mode = System.Windows.Data.BindingMode.TwoWay, RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var tbTpl = new ControlTemplate(typeof(ToggleButton));
            var tbBorder = new FrameworkElementFactory(typeof(Border));
            tbBorder.SetValue(Border.BackgroundProperty, Theme.BgInput);
            tbBorder.SetValue(Border.BorderBrushProperty, Theme.BorderStrong);
            tbBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            tbBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            var tbGrid = new FrameworkElementFactory(typeof(Grid));
            var c1 = new FrameworkElementFactory(typeof(ColumnDefinition));
            var c2 = new FrameworkElementFactory(typeof(ColumnDefinition)); c2.SetValue(ColumnDefinition.WidthProperty, new GridLength(28));
            tbGrid.AppendChild(c1); tbGrid.AppendChild(c2);
            var arrow = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            arrow.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M0,0 L4,4 L8,0"));
            arrow.SetValue(System.Windows.Shapes.Path.StrokeProperty, Theme.TextSecondary);
            arrow.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.5);
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(Grid.ColumnProperty, 1);
            tbGrid.AppendChild(arrow);
            tbBorder.AppendChild(tbGrid);
            tbTpl.VisualTree = tbBorder;
            toggle.SetValue(Control.TemplateProperty, tbTpl);
            root.AppendChild(toggle);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.Name = "ContentSite";
            cp.SetValue(UIElement.IsHitTestVisibleProperty, false);
            cp.SetBinding(ContentPresenter.ContentProperty, new System.Windows.Data.Binding("SelectionBoxItem") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 6, 30, 6));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            root.AppendChild(cp);

            var popup = new FrameworkElementFactory(typeof(Popup));
            popup.Name = "Popup";
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
            popup.SetBinding(Popup.IsOpenProperty, new System.Windows.Data.Binding("IsDropDownOpen") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(Popup.FocusableProperty, false);
            var popBorder = new FrameworkElementFactory(typeof(Border));
            popBorder.SetValue(Border.BackgroundProperty, Theme.BgCard);
            popBorder.SetValue(Border.BorderBrushProperty, Theme.BorderStrong);
            popBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            popBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            popBorder.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 3, 0, 0));
            popBorder.SetBinding(FrameworkElement.MinWidthProperty, new System.Windows.Data.Binding("ActualWidth") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.SetValue(FrameworkElement.MaxHeightProperty, 260.0);
            var ih = new FrameworkElementFactory(typeof(ItemsPresenter));
            sv.AppendChild(ih);
            popBorder.AppendChild(sv);
            popup.AppendChild(popBorder);
            root.AppendChild(popup);

            tpl.VisualTree = root;
            cbStyle.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            Resources.Add(typeof(ComboBox), cbStyle);

            // Sleek dark overlay-style ScrollBar (no grey arrow buttons, pill thumb expands with cyan highlight)
            Resources.Add(typeof(ScrollBar), UiFactory.CreateDarkScrollBarStyle());

            // Sleek dark CheckBox style via XamlReader
            const string cbXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
                "<Setter Property='Cursor' Value='Hand'/>" +
                "<Setter Property='Foreground' Value='#ECF2FA'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='CheckBox'>" +
                "<StackPanel Orientation='Horizontal' VerticalAlignment='Center'>" +
                "<Border x:Name='Box' Width='18' Height='18' CornerRadius='5' Background='#0F1623' BorderBrush='#2F405C' BorderThickness='1.5'>" +
                "<Path x:Name='Mark' Data='M3,9 L7,13 L15,5' Stroke='White' StrokeThickness='2.2' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Stretch='Uniform' Margin='3' Visibility='Collapsed'/>" +
                "</Border>" +
                "<ContentPresenter Margin='6,0,0,0' VerticalAlignment='Center'/>" +
                "</StackPanel>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsMouseOver' Value='true'>" +
                "<Setter TargetName='Box' Property='BorderBrush' Value='#00D4FF'/>" +
                "</Trigger>" +
                "<Trigger Property='IsChecked' Value='true'>" +
                "<Setter TargetName='Box' Property='Background' Value='#00B8E6'/>" +
                "<Setter TargetName='Box' Property='BorderBrush' Value='#00D4FF'/>" +
                "<Setter TargetName='Mark' Property='Visibility' Value='Visible'/>" +
                "</Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate></Setter.Value></Setter></Style>";
            Resources.Add(typeof(CheckBox), (Style)System.Windows.Markup.XamlReader.Parse(cbXaml));

            // Sleek dark Slider style via XamlReader (ensures PART_Track properties bind cleanly)
            const string sliderXaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>" +
                "<Setter Property='SnapsToDevicePixels' Value='true'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='Slider'>" +
                "<Grid Height='22'>" +
                "<Border Height='4' CornerRadius='2' Background='#2F405C' VerticalAlignment='Center'/>" +
                "<Track x:Name='PART_Track'>" +
                "<Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Focusable='False'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>" +
                "<Border Height='4' CornerRadius='2' Background='#00D4FF' VerticalAlignment='Center'/>" +
                "</ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Focusable='False'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>" +
                "<Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>" +
                "<Track.Thumb><Thumb Cursor='Hand'><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Ellipse Width='14' Height='14' Fill='White' Stroke='#00D4FF' StrokeThickness='2.5'/>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></Grid></ControlTemplate></Setter.Value></Setter></Style>";
            Resources.Add(typeof(Slider), (Style)System.Windows.Markup.XamlReader.Parse(sliderXaml));
        }
    }

    /// <summary>
    /// Dark themed DNS latency benchmark result dialog prompting the user to switch to the fastest DNS.
    /// </summary>
    public sealed class DnsTestDialog : Window
    {
        public bool ShouldApply { get; private set; }
        public DnsPreset RecommendedPreset { get; private set; }

        public DnsTestDialog(List<DnsBenchResult> results, string currentPrimary)
        {
            Title = "DNS 延迟测试结果";
            Width = 520;
            Height = 420;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Theme.BgBase;
            FontFamily = Theme.UiFont;
            Resources.Add(typeof(ScrollBar), UiFactory.CreateDarkScrollBarStyle());

            var best = results.FirstOrDefault(r => r.IsReachable);
            RecommendedPreset = best != null ? best.Preset : null;
            bool alreadyUsingBest = best != null && !string.IsNullOrEmpty(currentPrimary) &&
                string.Equals(currentPrimary.Trim(), best.Preset.Primary.Trim(), StringComparison.OrdinalIgnoreCase);

            var root = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };

            var header = new StackPanel();
            DockPanel.SetDock(header, Dock.Top);
            header.Children.Add(new TextBlock
            {
                Text = "DNS 延迟测试完成",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary
            });

            if (best != null)
            {
                string recText = alreadyUsingBest
                    ? string.Format("当前已在使用延迟最低的 DNS：{0}（平均 {1:0.0} ms）", best.Preset.Name, best.AvgMs)
                    : string.Format("推荐使用延迟最低的 DNS：{0}（平均 {1:0.0} ms）", best.Preset.Name, best.AvgMs);
                header.Children.Add(new Border
                {
                    Background = Theme.AlphaBrush(Theme.EmeraldColor, 26),
                    BorderBrush = Theme.AlphaBrush(Theme.EmeraldColor, 110),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 8, 12, 8),
                    Margin = new Thickness(0, 10, 0, 12),
                    Child = new TextBlock
                    {
                        Text = recText,
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Theme.Emerald,
                        TextWrapping = TextWrapping.Wrap
                    }
                });
            }
            root.Children.Add(header);

            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            footer.Children.Add(UiFactory.MakeButton(alreadyUsingBest ? "知道了" : "暂不切换", Theme.TextSecondaryColor, () => Close()));

            if (best != null && !alreadyUsingBest)
            {
                var applyBtn = UiFactory.MakeButton("立即使用推荐 DNS", Theme.CyanColor, () =>
                {
                    ShouldApply = true;
                    Close();
                }, true);
                applyBtn.Margin = new Thickness(10, 0, 0, 0);
                footer.Children.Add(applyBtn);
            }
            root.Children.Add(footer);

            // Results list
            double maxAvg = results.Where(r => r.IsReachable).Select(r => r.AvgMs).DefaultIfEmpty(100).Max();
            if (maxAvg < 1) maxAvg = 1;

            var listStack = new StackPanel();
            for (int i = 0; i < results.Count; i++)
            {
                var r = results[i];
                bool isBest = (best != null && r == best);
                bool isCurrent = !string.IsNullOrEmpty(currentPrimary) &&
                    string.Equals(currentPrimary.Trim(), r.Preset.Primary.Trim(), StringComparison.OrdinalIgnoreCase);

                var rowStack = new StackPanel();
                var topGrid = new Grid();
                topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var nameRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                nameRow.Children.Add(new TextBlock
                {
                    Text = string.Format("{0}. {1}", i + 1, r.Preset.Name),
                    FontSize = 12.5,
                    FontWeight = isBest ? FontWeights.Bold : FontWeights.SemiBold,
                    Foreground = isBest ? Theme.TextPrimary : Theme.TextSecondary
                });
                if (isBest)
                {
                    nameRow.Children.Add(new Border
                    {
                        Background = Theme.AlphaBrush(Theme.EmeraldColor, 36),
                        BorderBrush = Theme.AlphaBrush(Theme.EmeraldColor, 130),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(5, 1, 5, 1),
                        Margin = new Thickness(6, 0, 0, 0),
                        Child = new TextBlock { Text = "最快", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Theme.Emerald }
                    });
                }
                if (isCurrent)
                {
                    nameRow.Children.Add(new Border
                    {
                        Background = Theme.AlphaBrush(Theme.CyanColor, 30),
                        BorderBrush = Theme.AlphaBrush(Theme.CyanColor, 120),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(5, 1, 5, 1),
                        Margin = new Thickness(6, 0, 0, 0),
                        Child = new TextBlock { Text = "当前", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Theme.Cyan }
                    });
                }
                Grid.SetColumn(nameRow, 0);
                topGrid.Children.Add(nameRow);

                var statText = new TextBlock
                {
                    Text = r.IsReachable
                        ? string.Format("{0:0.0} ms  ({1}/{2})", r.AvgMs, r.SuccessCount, r.TotalRounds)
                        : "超时",
                    FontSize = 12,
                    FontFamily = Theme.MonoFont,
                    FontWeight = FontWeights.Bold,
                    Foreground = !r.IsReachable ? Theme.Crimson : (isBest ? Theme.Emerald : (r.AvgMs < 80 ? Theme.Cyan : Theme.Amber)),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(statText, 1);
                topGrid.Children.Add(statText);
                rowStack.Children.Add(topGrid);

                // Latency bar
                double pct = r.IsReachable ? Math.Max(0.06, Math.Min(1.0, r.AvgMs / maxAvg)) : 1.0;
                var barColor = !r.IsReachable ? Theme.CrimsonColor : (isBest ? Theme.EmeraldColor : (r.AvgMs < 80 ? Theme.CyanColor : Theme.AmberColor));
                var barTrack = new Grid { Height = 5, Margin = new Thickness(0, 7, 0, 0) };
                barTrack.Children.Add(new Border { Background = Theme.AlphaBrush(Theme.BorderStrongColor, 90), CornerRadius = new CornerRadius(2.5) });
                var barFill = new Border
                {
                    Background = new SolidColorBrush(barColor),
                    CornerRadius = new CornerRadius(2.5),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Width = 440 * pct
                };
                barTrack.Children.Add(barFill);
                rowStack.Children.Add(barTrack);

                listStack.Children.Add(new Border
                {
                    Background = Theme.BgCard,
                    BorderBrush = isBest ? Theme.AlphaBrush(Theme.EmeraldColor, 120) : Theme.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(12, 10, 12, 10),
                    Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0),
                    Child = rowStack
                });
            }

            root.Children.Add(new ScrollViewer
            {
                Content = listStack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });

            Content = root;
        }
    }

    /// <summary>
    /// Built-in read-only PCI MSI & Interrupt Affinity viewer.
    /// </summary>
    public sealed class InterruptStatusDialog : Window
    {
        public InterruptStatusDialog(List<SystemOptimizer.PciInterruptInfo> items)
        {
            Title = "PCI 设备 MSI 与中断亲和状态（只读）";
            Width = 720;
            Height = 490;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 600;
            MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Theme.BgBase;
            FontFamily = Theme.UiFont;
            Resources.Add(typeof(ScrollBar), UiFactory.CreateDarkScrollBarStyle());

            var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };

            var header = new StackPanel();
            DockPanel.SetDock(header, Dock.Top);
            header.Children.Add(new TextBlock { Text = "PCI 中断与 MSI 状态查看（只读）", FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimary });
            header.Children.Add(new TextBlock
            {
                Text = string.Format("共检测到 {0} 个核心 PCI 设备（Display / Net / SCSI / USB / MEDIA），仅读取注册表状态。", items.Count),
                FontSize = 11.5,
                Foreground = Theme.TextSecondary,
                Margin = new Thickness(0, 4, 0, 12)
            });
            root.Children.Add(header);

            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(footer, Dock.Bottom);
            footer.Children.Add(UiFactory.MakeButton("关闭", Theme.CyanColor, () => Close(), true));
            root.Children.Add(footer);

            var list = new StackPanel();
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });

                var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                left.Children.Add(new TextBlock { Text = it.DeviceName, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = it.DeviceName });
                left.Children.Add(new TextBlock { Text = it.Category, FontSize = 10.5, Foreground = Theme.TextMuted });
                Grid.SetColumn(left, 0); g.Children.Add(left);

                var msiTb = new TextBlock
                {
                    Text = it.MsiSupported ? "MSI 开" : "Line/IRQ",
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = it.MsiSupported ? Theme.Emerald : Theme.Amber,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                Grid.SetColumn(msiTb, 1); g.Children.Add(msiTb);

                var polTb = new TextBlock
                {
                    Text = it.PolicyText,
                    FontSize = 11.5,
                    Foreground = Theme.TextSecondary,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                Grid.SetColumn(polTb, 2); g.Children.Add(polTb);

                var affTb = new TextBlock
                {
                    Text = it.AffinityHex,
                    FontSize = 11,
                    FontFamily = Theme.MonoFont,
                    Foreground = Theme.Cyan,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                Grid.SetColumn(affTb, 3); g.Children.Add(affTb);

                list.Children.Add(new Border
                {
                    Background = Theme.BgCard,
                    BorderBrush = Theme.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 8, 12, 8),
                    Margin = new Thickness(0, i == 0 ? 0 : 6, 0, 0),
                    Child = g
                });
            }

            root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Content = root;
        }
    }

    public enum OptDialogChoice
    {
        Cancel = 0,
        Enable = 1,
        Disable = 2
    }

    /// <summary>
    /// Sleek dark obsidian/cyan confirmation dialog offering Enable / Disable / Cancel (or Confirm / Cancel).
    /// </summary>
    public sealed class OptConfirmDialog : Window
    {
        public OptDialogChoice Choice { get; private set; }

        public OptConfirmDialog(
            string title,
            string description,
            string currentStateText,
            bool? currentEnabled,
            string hintTag,
            string enableText,
            string disableText,
            string warningText,
            bool showDisableButton)
        {
            Choice = OptDialogChoice.Cancel;
            Title = title;
            Width = 460;
            SizeToContent = SizeToContent.Height;
            MinHeight = 200;
            MaxHeight = 520;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Theme.BgBase;
            FontFamily = Theme.UiFont;

            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };

            // Title row + pills
            var titleRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 8, 4)
            });

            if (!string.IsNullOrEmpty(currentStateText))
            {
                var stColor = currentEnabled.HasValue
                    ? (currentEnabled.Value ? Theme.EmeraldColor : Theme.TextSecondaryColor)
                    : Theme.CyanColor;
                titleRow.Children.Add(new Border
                {
                    Background = Theme.AlphaBrush(stColor, 30),
                    BorderBrush = Theme.AlphaBrush(stColor, 120),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(7, 2, 7, 2),
                    Margin = new Thickness(0, 0, 6, 4),
                    Child = new TextBlock
                    {
                        Text = currentStateText,
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(stColor)
                    }
                });
            }

            if (!string.IsNullOrEmpty(hintTag))
            {
                titleRow.Children.Add(new Border
                {
                    Background = Theme.AlphaBrush(Theme.AmberColor, 30),
                    BorderBrush = Theme.AlphaBrush(Theme.AmberColor, 120),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(7, 2, 7, 2),
                    Margin = new Thickness(0, 0, 0, 4),
                    Child = new TextBlock
                    {
                        Text = hintTag,
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Theme.Amber
                    }
                });
            }
            root.Children.Add(titleRow);

            // Description card
            root.Children.Add(new Border
            {
                Background = Theme.BgCard,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 10, 0, 0),
                Child = new TextBlock
                {
                    Text = description,
                    FontSize = 12.5,
                    LineHeight = 19,
                    Foreground = Theme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap
                }
            });

            // Optional warning banner
            if (!string.IsNullOrEmpty(warningText))
            {
                root.Children.Add(new Border
                {
                    Background = Theme.AlphaBrush(Theme.AmberColor, 22),
                    BorderBrush = Theme.AlphaBrush(Theme.AmberColor, 95),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 8, 12, 8),
                    Margin = new Thickness(0, 10, 0, 0),
                    Child = new TextBlock
                    {
                        Text = warningText,
                        FontSize = 11.5,
                        Foreground = Theme.Amber,
                        TextWrapping = TextWrapping.Wrap
                    }
                });
            }

            // Action buttons
            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0)
            };

            var cancelBtn = UiFactory.MakeButton("取消", Theme.TextSecondaryColor, () =>
            {
                Choice = OptDialogChoice.Cancel;
                Close();
            });
            btnRow.Children.Add(cancelBtn);

            if (showDisableButton && !string.IsNullOrEmpty(disableText))
            {
                var offBtn = UiFactory.MakeButton(disableText, Theme.AmberColor, () =>
                {
                    Choice = OptDialogChoice.Disable;
                    Close();
                }, currentEnabled.HasValue && currentEnabled.Value);
                offBtn.Margin = new Thickness(10, 0, 0, 0);
                btnRow.Children.Add(offBtn);
            }

            var onBtn = UiFactory.MakeButton(enableText ?? "开启", Theme.CyanColor, () =>
            {
                Choice = OptDialogChoice.Enable;
                Close();
            }, !showDisableButton || !(currentEnabled.HasValue && currentEnabled.Value));
            onBtn.Margin = new Thickness(10, 0, 0, 0);
            btnRow.Children.Add(onBtn);

            root.Children.Add(btnRow);
            Content = root;
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Choice = OptDialogChoice.Cancel; Close(); } };
        }
    }
}
