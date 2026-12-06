using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BeeXFlow.Models;
using BeeXFlow.Services;

namespace BeeXFlow.Views;

public partial class MainWindow : Window
{
    private readonly AppConfigData _config;
    private readonly SingBoxManager _core = new();
    private readonly ObservableCollection<ScenarioItem> _scenarios = new();
    private readonly ObservableCollection<ProxyNode> _filteredNodes = new();
    private readonly ConcurrentQueue<string> _pendingLogs = new();
    private readonly List<FormattedLogEntry> _allLogEntries = new();
    private readonly ObservableCollection<FormattedLogEntry> _visibleLogEntries = new();
    private Dictionary<string, string> _nodeNameLookup = new(StringComparer.OrdinalIgnoreCase);
    private bool _logsDirty;
    private readonly DispatcherTimer _logFlushTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _uptimeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _dailySubTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _searchDebounceTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private DateOnly _lastDailySubDate;
    private volatile bool _isUpdatingSubs;

    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private TrayMenuWindow? _activeTrayMenu;
    private Icon? _trayIconStopped;
    private Icon? _trayIconRunning;
    private bool _forceExit;
    private readonly bool _isAutoStart;
    private bool _startupAutomationDone;
    private DateTime _lastZipImportTime = DateTime.MinValue;
    private string _lastZipImportPath = "";

    public bool ShouldStartMinimized => _config.Settings.StartMinimizedToTray;

    public MainWindow(bool isAutoStart = false)
    {
        _isAutoStart = isAutoStart;
        _config = ConfigStore.Load();
        _config.Settings ??= new AppSettings();

        LocalizationManager.ApplyLanguage(_config.Settings.Language);
        ThemeManager.ApplyTheme(_config.Settings.Theme);
        InitializeComponent();

        // If started at or after 07:00 today, mark today as already passed for the 7AM daily timer
        // (startup update is handled separately by AutoUpdateSubsOnStartup)
        _lastDailySubDate = DateTime.Now.TimeOfDay >= TimeSpan.FromHours(7)
            ? DateOnly.FromDateTime(DateTime.Today)
            : DateOnly.FromDateTime(DateTime.Today.AddDays(-1));

        SetupTrayIcon();
        WireEvents();
        BindInitialData();

        // Check actual Task Scheduler status off the UI thread so window opens instantly
        _ = Task.Run(() =>
        {
            var enabled = AutoStartService.IsEnabled();
            _config.Settings.LaunchOnBoot = enabled;
            Dispatcher.BeginInvoke(() =>
            {
                if (SetLaunchOnBootCheck != null)
                    SetLaunchOnBootCheck.IsChecked = enabled;
            });
        });

        Loaded += async (_, _) => await RunStartupAutomationAsync();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ThemeManager.ApplyWindowTitleBar(this);
        EnableElevatedDragAndDrop();
    }

    #region Elevated Drag & Drop (Win32 UIPI Bypass + WPF DragDrop)

    private const int WM_DROPFILES = 0x0233;
    private const uint WM_COPYDATA = 0x004A;
    private const uint WM_COPYGLOBALDATA = 0x0049;
    private const uint MSGFLT_ALLOW = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct CHANGEFILTERSTRUCT
    {
        public uint cbSize;
        public uint ExtStatus;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action, ref CHANGEFILTERSTRUCT changeInfo);

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr hwnd, bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);

    [DllImport("ole32.dll")]
    private static extern int RevokeDragDrop(IntPtr hwnd);

    private void EnableElevatedDragAndDrop()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        // Revoke any OLE drop target so Windows UIPI won't block Explorer -> Admin drag-and-drop;
        // then explicitly allow WM_DROPFILES + WM_COPYGLOBALDATA and enable Win32 DragAcceptFiles.
        try { RevokeDragDrop(hwnd); } catch { }
        var filter = new CHANGEFILTERSTRUCT { cbSize = (uint)Marshal.SizeOf<CHANGEFILTERSTRUCT>() };
        ChangeWindowMessageFilterEx(hwnd, WM_DROPFILES, MSGFLT_ALLOW, ref filter);
        ChangeWindowMessageFilterEx(hwnd, WM_COPYDATA, MSGFLT_ALLOW, ref filter);
        ChangeWindowMessageFilterEx(hwnd, WM_COPYGLOBALDATA, MSGFLT_ALLOW, ref filter);
        DragAcceptFiles(hwnd, true);

        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(WndProcHook);
    }

    private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_DROPFILES)
        {
            var files = new List<string>();
            try
            {
                uint count = DragQueryFile(wParam, 0xFFFFFFFF, null, 0);
                for (uint i = 0; i < count; i++)
                {
                    uint len = DragQueryFile(wParam, i, null, 0);
                    var sb = new StringBuilder((int)len + 2);
                    DragQueryFile(wParam, i, sb, (uint)sb.Capacity);
                    var path = sb.ToString();
                    if (!string.IsNullOrWhiteSpace(path))
                        files.Add(path);
                }
            }
            finally
            {
                DragFinish(wParam);
            }

            if (files.Count > 0)
            {
                Dispatcher.BeginInvoke(() => HandleDroppedFiles(files));
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private void HandleDroppedFiles(IEnumerable<string> filePaths)
    {
        var zipFiles = filePaths.Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        if (zipFiles.Count == 0)
        {
            System.Windows.MessageBox.Show("请拖入 BeeX Flow 导出的 .zip 配置压缩包。", "不支持的文件类型",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        foreach (var zip in zipFiles)
        {
            ImportBackupFromZipPath(zip);
        }
    }

    private void ExportBackupZip_Click(object sender, RoutedEventArgs e)
    {
        var sfd = new Microsoft.Win32.SaveFileDialog
        {
            Title = "一键导出 BeeX Flow 全部配置",
            Filter = "BeeX Flow 配置压缩包 (*.zip)|*.zip",
            FileName = $"BeeXFlow-Backup-{DateTime.Now:yyyyMMdd-HHmmss}.zip"
        };
        if (sfd.ShowDialog() != true) return;

        try
        {
            ConfigStore.Save(_config);
            ConfigBackupService.ExportToZip(_config, sfd.FileName);
            AppendLog($"[INFO] 已一键导出全部配置到：{sfd.FileName}");
            System.Windows.MessageBox.Show(
                $"全部配置已成功导出！\n\n文件位置：{sfd.FileName}\n\n" +
                $"包含内容：{_config.Nodes.Count} 个节点、{_config.Scenarios.Count} 个场景、{_config.Subscriptions.Count} 条订阅及全部系统设置。\n" +
                "下次只需直接将该 .zip 文件拖入软件窗口即可一键导入。",
                "导出成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"导出配置失败：\n{ex.Message}", "导出错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportBackupZip_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择要导入的配置压缩包 (.zip)",
            Filter = "BeeX Flow 配置压缩包 (*.zip)|*.zip"
        };
        if (ofd.ShowDialog() == true)
        {
            ImportBackupFromZipPath(ofd.FileName);
        }
    }

    private void ImportBackupFromZipPath(string zipPath)
    {
        // Guard against duplicate drop firing from both OLE and WM_DROPFILES within 500ms
        if (_lastZipImportPath.Equals(zipPath, StringComparison.OrdinalIgnoreCase) &&
            (DateTime.Now - _lastZipImportTime).TotalMilliseconds < 600)
            return;
        _lastZipImportPath = zipPath;
        _lastZipImportTime = DateTime.Now;

        try
        {
            var result = ConfigBackupService.ImportFromZip(zipPath, _config);

            // Sync Windows Task Scheduler autostart with imported Settings.LaunchOnBoot
            if (result.SettingsUpdated)
            {
                LocalizationManager.ApplyLanguage(_config.Settings.Language);
                ThemeManager.ApplyTheme(_config.Settings.Theme);
                ApplyLocalizedDynamicStrings();
                UpdateThemeOrbUi(animate: false);
                var (bootOk, bootMsg) = AutoStartService.SetEnabled(_config.Settings.LaunchOnBoot);
                if (!bootOk)
                    AppendLog($"[WARN] 同步开机自启状态失败：{bootMsg}");
            }

            ConfigStore.Save(_config);
            RefreshNodesList();
            RefreshScenariosList();
            LoadSettingsPage();
            MarkDirtyIfRunning();

            AppendLog($"[INFO] 已免解压导入配置包：{Path.GetFileName(zipPath)}（节点覆盖{result.NodesOverwritten}/新增{result.NodesAdded}，场景覆盖{result.ScenariosOverwritten}/新增{result.ScenariosAdded}）");

            if (_core.IsRunning)
            {
                var ask = System.Windows.MessageBox.Show(
                    result.ToSummaryText() + "\n\n当前核心正在运行，是否立即重载使新配置生效？",
                    "配置导入成功", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (ask == MessageBoxResult.Yes)
                    _ = StartCoreAsync();
            }
            else
            {
                System.Windows.MessageBox.Show(result.ToSummaryText(), "配置导入成功",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] 导入配置包失败：{ex.Message}");
            System.Windows.MessageBox.Show($"导入配置包失败：\n{ex.Message}", "导入失败",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    #endregion

    public void InitializeInBackground()
    {
        _ = RunStartupAutomationAsync();
    }

    private async Task RunStartupAutomationAsync()
    {
        if (_startupAutomationDone) return;
        _startupAutomationDone = true;

        _logFlushTimer.Start();
        _dailySubTimer.Start();

        bool shouldAutoStart = _config.Settings.AutoStartScenariosOnLaunch ||
                               (_isAutoStart && _config.Settings.AutoStartScenariosOnBoot);
        if (shouldAutoStart && _config.Scenarios.Any(s => s.Enabled))
        {
            AppendLog(_isAutoStart
                ? "[INFO] 检测到开机自启，正在自动启动全部已启用的场景..."
                : "[INFO] 打开软件自动启动已开启，正在自动启动全部已启用的场景...");
            await StartCoreAsync(silentOnError: true);
        }

        // Auto-update subscriptions on startup in background (direct first, fallback to 127.0.0.1:10808)
        if (_config.Settings.AutoUpdateSubsOnStartup && _config.Subscriptions.Any(s => s.Enabled))
        {
            _ = RunBackgroundSubscriptionUpdateAsync("启动自动更新");
        }
    }

    private async Task RunBackgroundSubscriptionUpdateAsync(string reason)
    {
        if (_isUpdatingSubs) return;
        _isUpdatingSubs = true;
        try
        {
            AppendLog($"[订阅] 开始执行「{reason}」（直连失败将自动走 127.0.0.1:10808）...");
            var (updatedSubs, totalNodes, anyChanged) = await Task.Run(() =>
                SubscriptionService.UpdateAllEnabledSubscriptionsAsync(_config, AppendLog));

            if (anyChanged)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    RefreshNodesList();
                    RefreshScenariosList();
                });

                AppendLog($"[订阅] 「{reason}」完成：共更新 {updatedSubs} 条订阅（{totalNodes} 个节点）。");

                if (_core.IsRunning)
                {
                    AppendLog("[订阅] 检测到核心正在运行，自动热重载以应用最新订阅节点...");
                    await Dispatcher.InvokeAsync(() => StartCoreAsync(silentOnError: true));
                }
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[订阅][WARN] 「{reason}」异常：{ex.Message}");
        }
        finally
        {
            _isUpdatingSubs = false;
        }
    }

    private void WireEvents()
    {
        // Enqueue logs off-UI thread — flushed in batches every 300ms to keep UI silky smooth!
        _core.LogReceived += AppendLog;
        _core.StateChanged += running => Dispatcher.BeginInvoke(() => UpdateRunningUi(running));

        _logFlushTimer.Tick += (_, _) => FlushPendingLogs(forceRender: false);

        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            ApplyNodeFilter();
        };

        _dailySubTimer.Tick += (_, _) =>
        {
            if (!_config.Settings.AutoUpdateSubsDaily7Am) return;
            var now = DateTime.Now;
            var today = DateOnly.FromDateTime(now);
            if (now.TimeOfDay >= TimeSpan.FromHours(7) && _lastDailySubDate < today)
            {
                _lastDailySubDate = today;
                if (_config.Subscriptions.Any(s => s.Enabled))
                {
                    _ = RunBackgroundSubscriptionUpdateAsync("每日早 7:00 定时更新");
                }
            }
        };

        _uptimeTimer.Tick += (_, _) =>
        {
            if (_core.IsRunning && _core.StartedAt.HasValue)
            {
                var span = DateTime.Now - _core.StartedAt.Value;
                StatusSubText.Text = $"并发 {_core.ActiveScenarioCount} 个场景 · 已运行 {span:hh\\:mm\\:ss}";
            }
        };
    }

    private void BindInitialData()
    {
        SetTunStackCombo.ItemsSource = new[] { "system", "gvisor", "mixed" };
        SetLanguageCombo.ItemsSource = new[] { "English", "简体中文", "繁體中文" };

        LogsGrid.ItemsSource = _visibleLogEntries;

        ApplyLocalizedDynamicStrings();
        UpdateThemeOrbUi(animate: false);

        RefreshNodeNameLookup();
        RefreshScenariosList();
        RefreshNodesList();
        LoadSettingsPage();
        UpdateRunningUi(false);
    }

    private void ApplyLocalizedDynamicStrings()
    {
        if (ColNodeSelect != null) ColNodeSelect.Header = LocalizationManager.L("ColSelect");
        if (ColNodeProto != null) ColNodeProto.Header = LocalizationManager.L("ColProtocol");
        if (ColNodeName != null) ColNodeName.Header = LocalizationManager.L("ColNodeName");
        if (ColNodeEndpoint != null) ColNodeEndpoint.Header = LocalizationManager.L("ColEndpoint");
        if (ColNodeGroup != null) ColNodeGroup.Header = LocalizationManager.L("ColGroup");
        if (ColNodeLatency != null) ColNodeLatency.Header = LocalizationManager.L("ColLatency");
        if (ColLogTime != null) ColLogTime.Header = LocalizationManager.L("ColTime");
        if (ColLogCategory != null) ColLogCategory.Header = LocalizationManager.L("ColCategory");
        if (ColLogDetail != null) ColLogDetail.Header = LocalizationManager.L("ColDetail");

        _syncingThemeUi = true;
        if (SetThemeCombo != null)
        {
            SetThemeCombo.ItemsSource = new[]
            {
                LocalizationManager.L("ThemeSystem"),
                LocalizationManager.L("ThemeLight"),
                LocalizationManager.L("ThemeDark")
            };
            SetThemeCombo.SelectedIndex = ThemeManager.NormalizeMode(_config.Settings.Theme) switch
            {
                "Light" => 1,
                "Dark" => 2,
                _ => 0
            };
        }
        if (SetLanguageCombo != null)
        {
            SetLanguageCombo.SelectedIndex = LocalizationManager.NormalizeLanguage(_config.Settings.Language) switch
            {
                "zh-CN" => 1,
                "zh-TW" => 2,
                _ => 0
            };
        }
        _syncingThemeUi = false;

        if (LogCategoryFilterCombo != null)
        {
            var prevIdx = Math.Max(0, LogCategoryFilterCombo.SelectedIndex);
            LogCategoryFilterCombo.ItemsSource = LocalizationManager.CurrentLanguage switch
            {
                "zh-CN" => new[] { "全部日志", "仅重要事件 (隐藏连接)", "仅代理/直连连接", "仅订阅更新", "仅警告与错误" },
                "zh-TW" => new[] { "全部日誌", "僅重要事件 (隱藏連線)", "僅代理/直連連線", "僅訂閱更新", "僅警告與錯誤" },
                _ => new[] { "All Logs", "Important Only", "Connections Only", "Subscriptions Only", "Warnings & Errors" }
            };
            LogCategoryFilterCombo.SelectedIndex = Math.Min(prevIdx, 4);
        }

        UpdateThemeOrbTooltip();
        UpdateRunningUi(_core.IsRunning);
        UpdateNodeCountLabel();
    }

    private void RefreshNodeNameLookup()
    {
        _nodeNameLookup = _config.Nodes
            .GroupBy(n => n.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
    }

    #region Tray Icon

    private void SetupTrayIcon()
    {
        _trayIconStopped = CreateTrayIconBitmap(false);
        _trayIconRunning = CreateTrayIconBitmap(true);

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "BeeX Flow - 已停止",
            Icon = _trayIconStopped,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowAndActivate);
        _trayIcon.MouseUp += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Right)
            {
                Dispatcher.Invoke(ShowWpfTrayMenu);
            }
        };
    }

    private void ShowWpfTrayMenu()
    {
        try { _activeTrayMenu?.Close(); } catch { }

        _activeTrayMenu = new TrayMenuWindow(
            stateProvider: () => (
                _core.IsRunning,
                _core.ActiveScenarioCount,
                _config.Scenarios.Where(s => s.PinToTray).ToList()
            ),
            onToggleScenario: async sc => await ToggleScenarioLiveAsync(sc, startCoreIfStopped: true),
            onShowMain: ShowAndActivate,
            onToggleCore: async () =>
            {
                if (_core.IsRunning)
                    await Task.Run(() => _core.Stop());
                else
                    await StartCoreAsync();
            },
            onToggleTheme: () => ApplyAndSaveTheme(ThemeManager.GetNextMode(_config.Settings.Theme), animateOrb: true),
            onExitApp: ExitCompletely);

        _activeTrayMenu.ShowAtCursor();
    }

    private static Icon CreateTrayIconBitmap(bool running)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(System.Drawing.Color.Transparent);

        try
        {
            var res = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/beexflow_logo.png"));
            if (res != null)
            {
                using var stream = res.Stream;
                using var logoImg = System.Drawing.Image.FromStream(stream);
                g.DrawImage(logoImg, 0, 0, 32, 32);
            }
        }
        catch
        {
            var bgColor = running ? System.Drawing.Color.FromArgb(34, 197, 94) : System.Drawing.Color.FromArgb(59, 130, 246);
            using var brush = new SolidBrush(bgColor);
            g.FillEllipse(brush, 2, 2, 28, 28);
        }

        // Draw crisp status dot badge at bottom-right when running
        if (running)
        {
            using var ringBrush = new SolidBrush(System.Drawing.Color.White);
            using var dotBrush = new SolidBrush(System.Drawing.Color.FromArgb(34, 197, 94));
            g.FillEllipse(ringBrush, 19, 19, 12, 12);
            g.FillEllipse(dotBrush, 21, 21, 8, 8);
        }

        var hIcon = bmp.GetHicon();
        return System.Drawing.Icon.FromHandle(hIcon);
    }

    public void ShowAndActivate()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (!_forceExit && _config.Settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        ShutdownCleanly();
    }

    private void ExitCompletely()
    {
        _forceExit = true;
        ShutdownCleanly();
        System.Windows.Application.Current.Shutdown();
    }

    private int _shutdownOnce;

    public void ShutdownCleanly()
    {
        if (Interlocked.Exchange(ref _shutdownOnce, 1) != 0)
            return;

        try { _core.Stop(); } catch { }
        try { _activeTrayMenu?.Close(); } catch { }
        try { _uptimeTimer.Stop(); } catch { }
        try { _logFlushTimer.Stop(); } catch { }
        try { _dailySubTimer.Stop(); } catch { }
        try { _searchDebounceTimer.Stop(); } catch { }
        try
        {
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
        }
        catch { }
    }

    #endregion

    #region Navigation

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (ScenariosView == null) return;
        ScenariosView.Visibility = NavScenarios.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        NodesView.Visibility = NavNodes.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        LogsView.Visibility = NavLogs.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        AboutView.Visibility = NavAbout.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (NavSettings.IsChecked == true) LoadSettingsPage();
        if (NavLogs.IsChecked == true) FlushPendingLogs(forceRender: true);
    }

    #endregion

    #region Core Start / Stop / Reload

    private async void MainToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_core.IsRunning)
        {
            MainToggleBtn.IsEnabled = false;
            try { await Task.Run(() => _core.Stop()); }
            finally { MainToggleBtn.IsEnabled = true; }
        }
        else
        {
            await StartCoreAsync();
        }
    }

    private async void ReloadCore_Click(object sender, RoutedEventArgs e)
    {
        await StartCoreAsync();
    }

    private async Task StartCoreAsync(bool silentOnError = false)
    {
        // Offer 1-click official core install if sing-box.exe is missing
        if (!File.Exists(ConfigStore.SingBoxExePath))
        {
            if (silentOnError)
            {
                AppendLog("[WARN] 未检测到 bin/sing-box.exe，请在「系统设置」点击一键安装官方内核。");
                return;
            }
            var ask = System.Windows.MessageBox.Show(
                "未检测到官方 sing-box.exe 核心文件。\n\n是否立即自动从 SagerNet/sing-box 官方下载并安装纯净内核？（直连失败将自动走 127.0.0.1:10808）",
                "缺少内核文件", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (ask == MessageBoxResult.Yes)
            {
                await RunCoreUpdateAsync(autoStartAfter: true);
            }
            return;
        }

        // Warn if another TUN adapter (e.g. v2rayN singbox_tun 172.18.0.1) is currently active (off UI thread!)
        var conflictingTuns = await Task.Run(() => NetworkHelper.DetectConflictingTunAdapters());
        if (conflictingTuns.Count > 0)
        {
            var tunList = string.Join("、", conflictingTuns);
            AppendLog($"[WARN] 检测到系统中已开启其他 TUN 虚拟网卡：{tunList}。两个 TUN 同时开启会导致路由冲突！");
            if (!silentOnError)
            {
                var choice = System.Windows.MessageBox.Show(
                    $"检测到系统已开启其他代理软件的 TUN 虚拟网卡：\n  {tunList}\n\n" +
                    "同时开启两个 TUN 虚拟网卡会导致默认路由冲突，导致分流规则无法生效。\n\n" +
                    "建议先关闭其他客户端的「TUN 模式」（保留普通系统代理模式不受影响）。\n\n是否仍要继续启动？",
                    "检测到 TUN 网卡冲突",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (choice != MessageBoxResult.Yes)
                    return;
            }
        }

        MainToggleBtn.IsEnabled = false;
        ReloadBtn.IsEnabled = false;
        try
        {
            ConfigStore.Save(_config);
            var (ok, msg) = await _core.StartAsync(_config);
            if (!ok)
            {
                if (!silentOnError)
                    System.Windows.MessageBox.Show(msg, "启动失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                else
                    AppendLog($"[WARN] 自动启动未成功：{msg}");
                return;
            }

            DirtyBanner.Visibility = Visibility.Collapsed;
        }
        finally
        {
            MainToggleBtn.IsEnabled = true;
            ReloadBtn.IsEnabled = true;
        }
    }

    private void UpdateRunningUi(bool running)
    {
        if (running)
        {
            StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 197, 94));
            StatusTitleText.Text = LocalizationManager.L("StatusRunning");
            StatusSubText.Text = LocalizationManager.CurrentLanguage == "en"
                ? $"Active: {_core.ActiveScenarioCount} scenario(s) · TUN"
                : $"并发 {_core.ActiveScenarioCount} 个场景 · TUN 已接管";
            MainToggleBtn.Style = (Style)FindResource("DangerBtn");
            MainToggleBtn.Content = LocalizationManager.L("BtnStopCore");
            _uptimeTimer.Start();
            if (_trayIcon != null)
            {
                _trayIcon.Text = $"BeeX Flow - {LocalizationManager.L("StatusRunning")} ({_core.ActiveScenarioCount})";
                _trayIcon.Icon = _trayIconRunning;
            }
        }
        else
        {
            _uptimeTimer.Stop();
            StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(100, 116, 139));
            StatusTitleText.Text = LocalizationManager.L("StatusStopped");
            StatusSubText.Text = LocalizationManager.L("StatusReady");
            MainToggleBtn.Style = (Style)FindResource("SuccessBtn");
            MainToggleBtn.Content = LocalizationManager.L("BtnStartAll");
            DirtyBanner.Visibility = Visibility.Collapsed;
            if (_trayIcon != null)
            {
                _trayIcon.Text = $"BeeX Flow - {LocalizationManager.L("StatusStopped")}";
                _trayIcon.Icon = _trayIconStopped;
            }
        }
    }

    private void MarkDirtyIfRunning()
    {
        if (_core.IsRunning)
            DirtyBanner.Visibility = Visibility.Visible;
    }

    #endregion

    #region Scenarios Page

    private void RefreshScenariosList()
    {
        var nodeMap = _config.Nodes.ToDictionary(n => n.Id, n => n);
        _scenarios.Clear();
        foreach (var sc in _config.Scenarios)
        {
            sc.NodeDisplayName = sc.NodeId switch
            {
                ScenarioItem.DirectNodeId => "直连 (DIRECT)",
                ScenarioItem.BlockNodeId => "拦截 (BLOCK)",
                _ => nodeMap.TryGetValue(sc.NodeId, out var node) ? node.DisplayTitle : "⚠ 节点已失效"
            };
            sc.NotifyRuleSummaries();
            _scenarios.Add(sc);
        }
        ScenariosList.ItemsSource = _scenarios;
    }

    private async void ScenarioToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ScenarioItem sc)
        {
            await ToggleScenarioLiveAsync(sc, startCoreIfStopped: false);
        }
        else
        {
            ConfigStore.Save(_config);
            MarkDirtyIfRunning();
        }
    }

    private async Task ToggleScenarioLiveAsync(ScenarioItem sc, bool startCoreIfStopped)
    {
        ConfigStore.Save(_config);

        if (!_core.IsRunning)
        {
            if (startCoreIfStopped && sc.Enabled)
            {
                await StartCoreAsync();
            }
            return;
        }

        if (_core.CanHotToggleScenario(sc))
        {
            var (ok, msg) = await _core.HotSwitchScenarioAsync(sc);
            if (ok)
            {
                var enabledCount = _config.Scenarios.Count(s => s.Enabled);
                _core.UpdateActiveScenarioCount(enabledCount);
                if (_trayIcon != null)
                    _trayIcon.Text = $"BeeX Flow - 运行中 ({enabledCount} 个场景)";
                return;
            }
            AppendLog($"[WARN] 场景「{sc.Name}」热切换回退提示：{msg}");
        }

        MarkDirtyIfRunning();
    }

    private void AddScenario_Click(object sender, RoutedEventArgs e)
    {
        var defaultNodeId = _config.Nodes.FirstOrDefault()?.Id ?? ScenarioItem.DirectNodeId;
        var draft = new ScenarioItem { Name = $"场景 {_config.Scenarios.Count + 1}", Enabled = true, NodeId = defaultNodeId };
        var dlg = new ScenarioEditorDialog(draft, _config.Nodes) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _config.Scenarios.Add(dlg.ResultScenario);
            ConfigStore.Save(_config);
            RefreshScenariosList();
            MarkDirtyIfRunning();
        }
    }

    private async void EditScenario_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ScenarioItem sc) return;
        var prevRulesKey = $"{string.Join("|", sc.ProcessNames)}##{string.Join("|", sc.FolderPaths)}##{string.Join("|", sc.Domains)}##{string.Join("|", sc.IpCidrs)}##{sc.UseRemoteDns}";
        var dlg = new ScenarioEditorDialog(sc, _config.Nodes) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            var updated = dlg.ResultScenario;
            var idx = _config.Scenarios.FindIndex(x => x.Id == sc.Id);
            if (idx >= 0) _config.Scenarios[idx] = updated;
            ConfigStore.Save(_config);
            RefreshScenariosList();

            var newRulesKey = $"{string.Join("|", updated.ProcessNames)}##{string.Join("|", updated.FolderPaths)}##{string.Join("|", updated.Domains)}##{string.Join("|", updated.IpCidrs)}##{updated.UseRemoteDns}";
            if (_core.IsRunning && prevRulesKey == newRulesKey && _core.CanHotToggleScenario(updated))
            {
                // Rules didn't change (only node/name/pin changed) -> hot-switch this scenario independently!
                await _core.HotSwitchScenarioAsync(updated);
            }
            else if (prevRulesKey != newRulesKey)
            {
                MarkDirtyIfRunning();
            }
        }
    }

    private void DeleteScenario_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ScenarioItem sc) return;
        if (System.Windows.MessageBox.Show($"确定删除场景「{sc.Name}」吗？", "确认删除",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        _config.Scenarios.RemoveAll(x => x.Id == sc.Id);
        ConfigStore.Save(_config);
        RefreshScenariosList();
        MarkDirtyIfRunning();
    }

    private async void EnableAllScenarios_Click(object sender, RoutedEventArgs e)
    {
        bool anyNeedReload = false;
        foreach (var sc in _config.Scenarios)
        {
            sc.Enabled = true;
            if (_core.IsRunning)
            {
                if (_core.CanHotToggleScenario(sc))
                    await _core.HotSwitchScenarioAsync(sc);
                else
                    anyNeedReload = true;
            }
        }
        ConfigStore.Save(_config);
        if (_core.IsRunning)
            _core.UpdateActiveScenarioCount(_config.Scenarios.Count(s => s.Enabled));
        if (anyNeedReload) MarkDirtyIfRunning();
    }

    private async void DisableAllScenarios_Click(object sender, RoutedEventArgs e)
    {
        bool anyNeedReload = false;
        foreach (var sc in _config.Scenarios)
        {
            sc.Enabled = false;
            if (_core.IsRunning)
            {
                if (_core.CanHotToggleScenario(sc))
                    await _core.HotSwitchScenarioAsync(sc);
                else
                    anyNeedReload = true;
            }
        }
        ConfigStore.Save(_config);
        if (_core.IsRunning)
            _core.UpdateActiveScenarioCount(0);
        if (anyNeedReload) MarkDirtyIfRunning();
    }

    #endregion

    #region Nodes Page

    private void RefreshNodesList()
    {
        RefreshNodeNameLookup();
        var groups = new List<string> { "全部分组" };
        groups.AddRange(_config.Nodes.Select(n => n.Group).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct().OrderBy(g => g));

        var prevGroup = NodeGroupFilterCombo.SelectedItem as string;
        NodeGroupFilterCombo.ItemsSource = groups;
        NodeGroupFilterCombo.SelectedItem = prevGroup != null && groups.Contains(prevGroup) ? prevGroup : "全部分组";

        ApplyNodeFilter();
    }

    private void ApplyNodeFilter()
    {
        var q = (NodeSearchBox?.Text ?? "").Trim();
        var group = NodeGroupFilterCombo?.SelectedItem as string;

        _filteredNodes.Clear();
        foreach (var n in _config.Nodes)
        {
            if (!string.IsNullOrEmpty(group) && group != "全部分组" && n.Group != group)
                continue;
            if (!string.IsNullOrEmpty(q) &&
                !n.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !n.Server.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !n.ProtocolLabel.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            _filteredNodes.Add(n);
        }
        NodesGrid.ItemsSource = _filteredNodes;
        UpdateNodeCountLabel();
    }

    private void UpdateNodeCountLabel()
    {
        int checkedCount = _filteredNodes.Count(n => n.IsSelected);
        NodeCountText.Text = checkedCount > 0
            ? $"已勾选 {checkedCount} 个  |  共 {_filteredNodes.Count} / {_config.Nodes.Count} 个节点"
            : $"共 {_filteredNodes.Count} / {_config.Nodes.Count} 个节点";
        if (SelectAllNodesCheck != null)
            SelectAllNodesCheck.IsChecked = _filteredNodes.Count > 0 && checkedCount == _filteredNodes.Count;
    }

    private void NodeFilter_Changed(object sender, EventArgs e) => ApplyNodeFilter();

    private void NodeSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void SelectAllNodes_Click(object sender, RoutedEventArgs e)
    {
        bool checkAll = SelectAllNodesCheck.IsChecked == true;
        foreach (var n in _filteredNodes)
            n.IsSelected = checkAll;
        UpdateNodeCountLabel();
    }

    private void SelectAllMenu_Click(object sender, RoutedEventArgs e)
    {
        foreach (var n in _filteredNodes) n.IsSelected = true;
        UpdateNodeCountLabel();
    }

    private void DeselectAllMenu_Click(object sender, RoutedEventArgs e)
    {
        foreach (var n in _filteredNodes) n.IsSelected = false;
        UpdateNodeCountLabel();
    }

    private void NodeRowCheck_Click(object sender, RoutedEventArgs e)
    {
        UpdateNodeCountLabel();
    }

    private void ImportClipboard_Click(object sender, RoutedEventArgs e)
    {
        if (!System.Windows.Clipboard.ContainsText())
        {
            System.Windows.MessageBox.Show("剪贴板中没有文本内容。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var text = System.Windows.Clipboard.GetText();
        var parsed = NodeLinkParser.ParseBatch(text, "剪贴板导入");
        if (parsed.Count == 0)
        {
            System.Windows.MessageBox.Show(
                "未从剪贴板解析出支持的节点链接。\n支持格式：ss://、vless://、vmess://、trojan://、socks5://、hy2:// 以及 Base64 / Clash YAML。",
                "导入失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _config.Nodes.AddRange(parsed);
        ConfigStore.Save(_config);
        RefreshNodesList();
        RefreshScenariosList();
        AppendLog($"[INFO] 从剪贴板成功导入 {parsed.Count} 个节点。");
        System.Windows.MessageBox.Show($"成功导入 {parsed.Count} 个节点！", "导入成功", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ManageSubscriptions_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SubscriptionDialog(_config) { Owner = this };
        dlg.ShowDialog();
        if (dlg.NodesChanged)
        {
            RefreshNodesList();
            RefreshScenariosList();
            MarkDirtyIfRunning();
        }
    }

    private void AddNode_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new NodeEditorDialog { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _config.Nodes.Add(dlg.ResultNode);
            ConfigStore.Save(_config);
            RefreshNodesList();
            RefreshScenariosList();
        }
    }

    private void EditNode_Click(object sender, RoutedEventArgs e) => EditSelectedNode();
    private void NodesGrid_DoubleClick(object sender, MouseButtonEventArgs e) => EditSelectedNode();

    private void EditSelectedNode()
    {
        if (NodesGrid.SelectedItem is not ProxyNode selected) return;
        var dlg = new NodeEditorDialog(selected) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            var idx = _config.Nodes.FindIndex(n => n.Id == selected.Id);
            if (idx >= 0) _config.Nodes[idx] = dlg.ResultNode;
            ConfigStore.Save(_config);
            RefreshNodesList();
            RefreshScenariosList();
            MarkDirtyIfRunning();
        }
    }

    private void DeleteNode_Click(object sender, RoutedEventArgs e)
    {
        // Priority 1: all checked nodes in current view; Priority 2: selected DataGrid rows
        var toDelete = _filteredNodes.Where(n => n.IsSelected).ToList();
        if (toDelete.Count == 0 && NodesGrid.SelectedItems.Count > 0)
        {
            toDelete = NodesGrid.SelectedItems.OfType<ProxyNode>().ToList();
        }

        if (toDelete.Count == 0)
        {
            System.Windows.MessageBox.Show("请先勾选（或全选/选中）要删除的节点。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var prompt = toDelete.Count == 1
            ? $"确定删除节点「{toDelete[0].Name}」吗？"
            : $"确定批量删除已选中的 {toDelete.Count} 个节点吗？";

        if (System.Windows.MessageBox.Show(prompt, "确认删除",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        var deleteIds = new HashSet<string>(toDelete.Select(n => n.Id));
        _config.Nodes.RemoveAll(n => deleteIds.Contains(n.Id));
        ConfigStore.Save(_config);
        RefreshNodesList();
        RefreshScenariosList();
        MarkDirtyIfRunning();
        AppendLog($"[INFO] 已删除 {deleteIds.Count} 个节点。");
    }

    private async void TestSingleLatency_Click(object sender, RoutedEventArgs e)
    {
        if (NodesGrid.SelectedItem is not ProxyNode selected) return;
        await LatencyTester.TestTcpAsync(selected);
    }

    private async void TestAllLatency_Click(object sender, RoutedEventArgs e)
    {
        TestLatencyBtn.IsEnabled = false;
        TestLatencyBtn.Content = "测速中...";
        try
        {
            await LatencyTester.TestAllAsync(_filteredNodes.ToList());
        }
        finally
        {
            TestLatencyBtn.Content = "全部测速";
            TestLatencyBtn.IsEnabled = true;
        }
    }

    #endregion

    #region Logs Page

    private void AppendLog(string line)
    {
        if (!string.IsNullOrWhiteSpace(line))
            _pendingLogs.Enqueue(line);
    }

    private void FlushPendingLogs(bool forceRender)
    {
        bool added = false;
        while (_pendingLogs.TryDequeue(out var raw))
        {
            var entry = LogFormatter.Format(raw, _nodeNameLookup);
            _allLogEntries.Add(entry);
            added = true;
        }

        if (_allLogEntries.Count > 600)
            _allLogEntries.RemoveRange(0, _allLogEntries.Count - 600);

        if (added) _logsDirty = true;

        if ((forceRender || LogsView.Visibility == Visibility.Visible) && _logsDirty)
        {
            _logsDirty = false;
            ApplyLogFilter();
        }
    }

    private void LogFilter_Changed(object sender, EventArgs e) => ApplyLogFilter();

    private void ApplyLogFilter()
    {
        if (LogsGrid == null) return;
        var modeIdx = LogCategoryFilterCombo?.SelectedIndex ?? 0;
        var q = (LogSearchBox?.Text ?? "").Trim();

        _visibleLogEntries.Clear();
        foreach (var item in _allLogEntries)
        {
            bool matchMode = modeIdx switch
            {
                1 => item.IsImportant,
                2 => item.Category == "连接",
                3 => item.Category == "订阅",
                4 => item.IsWarningOrError,
                _ => true
            };
            if (!matchMode) continue;
            if (!string.IsNullOrEmpty(q) &&
                !item.Message.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !item.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;

            _visibleLogEntries.Add(item);
        }

        if (LogAutoScrollCheck?.IsChecked == true && _visibleLogEntries.Count > 0)
        {
            LogsGrid.ScrollIntoView(_visibleLogEntries[^1]);
        }
    }

    private void ClearLogs_Click(object sender, RoutedEventArgs e)
    {
        while (_pendingLogs.TryDequeue(out _)) { }
        _allLogEntries.Clear();
        _visibleLogEntries.Clear();
        _logsDirty = false;
    }

    private void CopyLogs_Click(object sender, RoutedEventArgs e)
    {
        if (_visibleLogEntries.Count == 0) return;
        var text = string.Join(Environment.NewLine,
            _visibleLogEntries.Select(x => $"{x.Time} [{x.Category}] {x.Message}"));
        System.Windows.Clipboard.SetText(text);
    }

    private void ViewGeneratedConfig_Click(object sender, RoutedEventArgs e)
    {
        var build = SingBoxConfigBuilder.Build(_config);
        var preview = new Window
        {
            Title = $"sing-box 运行配置预览（开启 {build.ActiveScenarioCount} 个 / 预注册 {build.RegisteredScenarioIds.Count} 个独立热开关场景）",
            Width = 720,
            Height = 560,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (System.Windows.Media.Brush)FindResource("BgDeepBrush"),
            Foreground = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush"),
            Content = new System.Windows.Controls.TextBox
            {
                Text = build.Json,
                IsReadOnly = true,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 12,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalContentAlignment = VerticalAlignment.Top,
                Margin = new Thickness(12)
            }
        };
        preview.SourceInitialized += (_, _) => ThemeManager.ApplyWindowTitleBar(preview);
        preview.ShowDialog();
    }

    #endregion

    #region Settings Page

    private bool _syncingThemeUi;
    private double _orbAngle;

    private void UpdateThemeOrbTooltip()
    {
        if (ThemeIconBtn == null) return;
        var modeName = ThemeManager.CurrentMode switch
        {
            "Light" => LocalizationManager.L("ThemeLight"),
            "Dark" => LocalizationManager.L("ThemeDark"),
            _ => LocalizationManager.L("ThemeSystem")
        };
        ThemeIconBtn.ToolTip = string.Format(LocalizationManager.L("TipThemeSwitch"), modeName);
    }

    private void UpdateThemeOrbUi(bool animate)
    {
        if (OrbTaiji == null || OrbBlack == null || OrbWhite == null) return;

        var mode = ThemeManager.CurrentMode;
        double targetTaiji = mode == "System" ? 1.0 : 0.0;
        double targetBlack = mode == "Light" ? 1.0 : 0.0;
        double targetWhite = mode == "Dark" ? 1.0 : 0.0;

        if (!animate)
        {
            OrbTaiji.Opacity = targetTaiji;
            OrbBlack.Opacity = targetBlack;
            OrbWhite.Opacity = targetWhite;
        }
        else
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            _orbAngle += 180;
            OrbRotate.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(_orbAngle, TimeSpan.FromMilliseconds(360)) { EasingFunction = ease });

            var scaleAnim = new DoubleAnimationUsingKeyFrames();
            scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.72, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(250)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360)), new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
            OrbScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            OrbScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);

            var fadeDur = TimeSpan.FromMilliseconds(240);
            OrbTaiji.BeginAnimation(OpacityProperty, new DoubleAnimation(targetTaiji, fadeDur));
            OrbBlack.BeginAnimation(OpacityProperty, new DoubleAnimation(targetBlack, fadeDur));
            OrbWhite.BeginAnimation(OpacityProperty, new DoubleAnimation(targetWhite, fadeDur));
        }

        UpdateThemeOrbTooltip();
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeBtn_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (RootChromeBorder != null)
            RootChromeBorder.Padding = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        if (MaximizeIconPath != null)
            MaximizeIconPath.Data = WindowState == WindowState.Maximized
                ? Geometry.Parse("M 2 3 L 9 3 L 9 10 L 2 10 Z M 4 3 L 4 1 L 11 1 L 11 8 L 9 8")
                : Geometry.Parse("M 0 0 L 10 0 L 10 10 L 0 10 Z");
    }

    private void RefreshCoreStatusAsync()
    {
        _ = Task.Run(() =>
        {
            var info = CoreUpdaterService.GetInstalledCoreInfo();
            var text = info.HasSingBox
                ? $"当前 sing-box：{info.SingBoxVersion}  |  Wintun 驱动：{(info.HasWintun ? "已就绪" : "缺失")}（直连失败自动走 10808）"
                : "尚未安装 sing-box.exe，点击右侧按钮一键从官方仓库安装（直连失败自动走 10808）。";
            Dispatcher.BeginInvoke(() =>
            {
                if (CoreStatusText != null) CoreStatusText.Text = text;
            });
        });
    }

    private async void UpdateOfficialCore_Click(object sender, RoutedEventArgs e)
    {
        await RunCoreUpdateAsync(autoStartAfter: false);
    }

    private async Task RunCoreUpdateAsync(bool autoStartAfter)
    {
        if (UpdateCoreBtn != null)
        {
            UpdateCoreBtn.IsEnabled = false;
            UpdateCoreBtn.Content = "下载安装中...";
        }

        bool wasRunning = _core.IsRunning;
        if (wasRunning)
        {
            AppendLog("[INFO] 正在停止当前核心以更新官方内核...");
            await Task.Run(() => _core.Stop());
        }

        try
        {
            var (ok, msg) = await CoreUpdaterService.InstallOrUpdateOfficialCoreAsync(
                _config.Settings.SubscriptionProxy,
                p =>
                {
                    AppendLog($"[内核] {p}");
                    Dispatcher.BeginInvoke(() => { if (CoreStatusText != null) CoreStatusText.Text = p; });
                });

            RefreshCoreStatusAsync();

            if (ok)
            {
                if (wasRunning || autoStartAfter)
                {
                    await StartCoreAsync();
                }
                else
                {
                    System.Windows.MessageBox.Show(msg, "官方内核更新成功", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            else
            {
                System.Windows.MessageBox.Show(msg, "官方内核更新失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (UpdateCoreBtn != null)
            {
                UpdateCoreBtn.Content = "一键安装 / 更新官方内核";
                UpdateCoreBtn.IsEnabled = true;
            }
        }
    }

    private void ThemeToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        var next = ThemeManager.GetNextMode(_config.Settings.Theme);
        ApplyAndSaveTheme(next, animateOrb: true);
    }

    private void SetThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingThemeUi || SetThemeCombo.SelectedIndex < 0) return;
        var next = SetThemeCombo.SelectedIndex switch
        {
            1 => "Light",
            2 => "Dark",
            _ => "System"
        };
        ApplyAndSaveTheme(next, animateOrb: true);
    }

    private void SetLanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingThemeUi || SetLanguageCombo.SelectedIndex < 0) return;
        var lang = SetLanguageCombo.SelectedIndex switch
        {
            1 => "zh-CN",
            2 => "zh-TW",
            _ => "en"
        };
        _config.Settings.Language = lang;
        LocalizationManager.ApplyLanguage(lang);
        ApplyLocalizedDynamicStrings();
        ConfigStore.Save(_config);
    }

    private void ApplyAndSaveTheme(string themeMode, bool animateOrb = true)
    {
        var normalized = ThemeManager.NormalizeMode(themeMode);
        _config.Settings.Theme = normalized;
        ThemeManager.ApplyTheme(normalized);
        UpdateThemeOrbUi(animate: animateOrb);

        _syncingThemeUi = true;
        if (SetThemeCombo != null)
        {
            SetThemeCombo.SelectedIndex = normalized switch
            {
                "Light" => 1,
                "Dark" => 2,
                _ => 0
            };
        }
        _syncingThemeUi = false;

        ConfigStore.Save(_config);
    }

    private void LoadSettingsPage()
    {
        var s = _config.Settings;

        _syncingThemeUi = true;
        SetThemeCombo.SelectedIndex = ThemeManager.NormalizeMode(s.Theme) switch
        {
            "Light" => 1,
            "Dark" => 2,
            _ => 0
        };
        SetLanguageCombo.SelectedIndex = LocalizationManager.NormalizeLanguage(s.Language) switch
        {
            "zh-CN" => 1,
            "zh-TW" => 2,
            _ => 0
        };
        _syncingThemeUi = false;

        SetLaunchOnBootCheck.IsChecked = s.LaunchOnBoot;
        SetAutoStartScenariosCheck.IsChecked = s.AutoStartScenariosOnLaunch;
        SetStartMinimizedCheck.IsChecked = s.StartMinimizedToTray;
        SetMinimizeOnCloseCheck.IsChecked = s.MinimizeToTrayOnClose;
        SetAutoUpdateSubsOnStartupCheck.IsChecked = s.AutoUpdateSubsOnStartup;
        SetAutoUpdateSubsDaily7AmCheck.IsChecked = s.AutoUpdateSubsDaily7Am;
        SetBypassPrivateCheck.IsChecked = s.BypassPrivateIp;
        SetDirectDnsBox.Text = s.DirectDns;
        SetRemoteDnsBox.Text = s.RemoteDns;
        SetTunStackCombo.SelectedItem = string.IsNullOrWhiteSpace(s.TunStack) ? "system" : s.TunStack;
        SetTunMtuBox.Text = s.TunMtu.ToString();
        SetSubProxyBox.Text = s.SubscriptionProxy;
        RefreshCoreStatusAsync();

        // Refresh Task Scheduler status asynchronously without blocking UI tab switch
        _ = Task.Run(() =>
        {
            var actual = AutoStartService.IsEnabled();
            if (actual != s.LaunchOnBoot)
            {
                s.LaunchOnBoot = actual;
                Dispatcher.BeginInvoke(() => SetLaunchOnBootCheck.IsChecked = actual);
            }
        });
    }

    private async void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        var s = _config.Settings;
        bool wantBoot = SetLaunchOnBootCheck.IsChecked == true;
        var (bootOk, bootMsg) = await Task.Run(() => AutoStartService.SetEnabled(wantBoot));
        if (!bootOk)
        {
            System.Windows.MessageBox.Show(bootMsg, "开机自启设置失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetLaunchOnBootCheck.IsChecked = await Task.Run(() => AutoStartService.IsEnabled());
        }
        else
        {
            s.LaunchOnBoot = wantBoot;
            AppendLog($"[INFO] {bootMsg}");
        }

        s.AutoStartScenariosOnLaunch = SetAutoStartScenariosCheck.IsChecked == true;
        s.AutoStartScenariosOnBoot = s.AutoStartScenariosOnLaunch;
        s.StartMinimizedToTray = SetStartMinimizedCheck.IsChecked == true;
        s.MinimizeToTrayOnClose = SetMinimizeOnCloseCheck.IsChecked == true;
        s.AutoUpdateSubsOnStartup = SetAutoUpdateSubsOnStartupCheck.IsChecked == true;
        s.AutoUpdateSubsDaily7Am = SetAutoUpdateSubsDaily7AmCheck.IsChecked == true;
        s.BypassPrivateIp = SetBypassPrivateCheck.IsChecked == true;
        s.DirectDns = string.IsNullOrWhiteSpace(SetDirectDnsBox.Text) ? "223.5.5.5" : SetDirectDnsBox.Text.Trim();
        s.RemoteDns = string.IsNullOrWhiteSpace(SetRemoteDnsBox.Text) ? "1.1.1.1" : SetRemoteDnsBox.Text.Trim();
        s.TunStack = (SetTunStackCombo.SelectedItem as string) ?? "system";
        if (int.TryParse(SetTunMtuBox.Text.Trim(), out int mtu)) s.TunMtu = Math.Clamp(mtu, 1280, 9000);
        s.SubscriptionProxy = SetSubProxyBox.Text.Trim();

        ConfigStore.Save(_config);
        MarkDirtyIfRunning();
        System.Windows.MessageBox.Show("设置已保存！", "保存成功", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OpenDataDir_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ConfigStore.DataDir);
        Process.Start(new ProcessStartInfo { FileName = ConfigStore.DataDir, UseShellExecute = true });
    }

    private void OpenUrl_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string url && !string.IsNullOrWhiteSpace(url))
        {
            try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); }
            catch { }
        }
    }

    private void OpenLicense_Click(object sender, RoutedEventArgs e)
        => OpenLocalDocFile("LICENSE", "https://www.gnu.org/licenses/gpl-3.0.html");

    private void OpenThirdPartyNotices_Click(object sender, RoutedEventArgs e)
        => OpenLocalDocFile("THIRD_PARTY_NOTICES.md", "https://github.com/beex-labs");

    private void OpenLocalDocFile(string fileName, string fallbackUrl)
    {
        var path = Path.Combine(ConfigStore.BaseDir, fileName);
        try
        {
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo { FileName = fallbackUrl, UseShellExecute = true });
        }
        catch { }
    }

    #endregion
}
