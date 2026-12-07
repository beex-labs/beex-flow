using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BeeXFlow.Models;
using BeeXFlow.Services;

namespace BeeXFlow.Views;

public partial class TrayMenuWindow : Window
{
    private readonly Action _onShowMain;
    private readonly Func<Task> _onToggleCore;
    private readonly Action _onToggleTheme;
    private readonly Action _onExitApp;
    private readonly Func<ScenarioItem, Task> _onToggleScenario;
    private readonly Func<ScenarioItem, string, Task> _onSwitchScenarioNode;
    private readonly Func<List<ProxyNode>> _nodesProvider;
    private readonly Func<(bool IsRunning, int ActiveCount, List<ScenarioItem> Pinned)> _stateProvider;

    private TrayNodeSubmenuWindow? _submenu;
    private readonly DispatcherTimer _submenuHideTimer = new() { Interval = TimeSpan.FromMilliseconds(260) };
    private bool _isPointerInSubmenu;
    private bool _isPointerInScenarioRow;
    private bool _closing;

    public TrayMenuWindow(
        Func<(bool IsRunning, int ActiveCount, List<ScenarioItem> Pinned)> stateProvider,
        Func<List<ProxyNode>> nodesProvider,
        Func<ScenarioItem, Task> onToggleScenario,
        Func<ScenarioItem, string, Task> onSwitchScenarioNode,
        Action onShowMain,
        Func<Task> onToggleCore,
        Action onToggleTheme,
        Action onExitApp)
    {
        InitializeComponent();
        _stateProvider = stateProvider;
        _nodesProvider = nodesProvider;
        _onToggleScenario = onToggleScenario;
        _onSwitchScenarioNode = onSwitchScenarioNode;
        _onShowMain = onShowMain;
        _onToggleCore = onToggleCore;
        _onToggleTheme = onToggleTheme;
        _onExitApp = onExitApp;

        _submenuHideTimer.Tick += (_, _) =>
        {
            _submenuHideTimer.Stop();
            if (!_isPointerInScenarioRow && !_isPointerInSubmenu)
                CloseSubmenu();
        };

        Closed += (_, _) =>
        {
            _closing = true;
            _submenuHideTimer.Stop();
            CloseSubmenu();
        };

        RefreshContent();
    }

    public void RefreshContent()
    {
        var (isRunning, activeCount, pinned) = _stateProvider();

        if (isRunning)
        {
            StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 197, 94));
            StatusPillText.Text = LocalizationManager.L("StatusRunning");
            HeaderStatusSub.Text = LocalizationManager.CurrentLanguage == "en"
                ? $"Active: {activeCount} scenario(s)"
                : $"并发 {activeCount} 个启用场景";
            CoreToggleBtn.Content = LocalizationManager.L("BtnStopCore");
        }
        else
        {
            StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(100, 116, 139));
            StatusPillText.Text = LocalizationManager.L("StatusStandby");
            HeaderStatusSub.Text = LocalizationManager.L("StatusStopped");
            CoreToggleBtn.Content = LocalizationManager.L("BtnStartAll");
        }

        PinnedScenariosList.ItemsSource = pinned;
        NoPinnedHint.Visibility = pinned.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var modeLabel = ThemeManager.CurrentMode switch
        {
            "Light" => LocalizationManager.L("ThemeLight"),
            "Dark" => LocalizationManager.L("ThemeDark"),
            _ => LocalizationManager.L("ThemeSystem")
        };
        ThemeBtn.Content = string.Format(LocalizationManager.L("TipThemeSwitch"), modeLabel);
    }

    public void ShowAtCursor()
    {
        RefreshContent();
        Opacity = 0;
        Show();
        UpdateLayout();

        var mouse = System.Windows.Forms.Control.MousePosition;
        var src = PresentationSource.FromVisual(this);
        double dpiX = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        double dipX = mouse.X / dpiX;
        double dipY = mouse.Y / dpiY;

        var wa = SystemParameters.WorkArea;
        double targetLeft = dipX - ActualWidth + 24;
        double targetTop = dipY - ActualHeight + 8;

        if (targetLeft + ActualWidth > wa.Right) targetLeft = wa.Right - ActualWidth;
        if (targetLeft < wa.Left) targetLeft = wa.Left;
        if (targetTop + ActualHeight > wa.Bottom) targetTop = wa.Bottom - ActualHeight;
        if (targetTop < wa.Top) targetTop = wa.Top;

        Left = targetLeft;
        Top = targetTop;
        Opacity = 1;
        Activate();
    }

    private void PinnedScenario_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_closing || sender is not FrameworkElement el || el.Tag is not ScenarioItem sc)
            return;

        _isPointerInScenarioRow = true;
        _submenuHideTimer.Stop();

        if (_submenu != null && _submenu.IsVisible && string.Equals(_submenu.CurrentScenarioId, sc.Id, StringComparison.OrdinalIgnoreCase))
            return;

        var src = PresentationSource.FromVisual(this);
        double dpiY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
        double rowTopDip = el.PointToScreen(new System.Windows.Point(0, 0)).Y / dpiY;

        if (_submenu == null)
        {
            _submenu = new TrayNodeSubmenuWindow(
                onSelectNode: async (scenario, nodeId) =>
                {
                    await _onSwitchScenarioNode(scenario, nodeId);
                    RefreshContent();
                    CloseSubmenu();
                },
                onDeactivatedNotify: ScheduleDeactivationCheck,
                onHoverEntered: () =>
                {
                    _isPointerInSubmenu = true;
                    _submenuHideTimer.Stop();
                },
                onHoverLeft: () =>
                {
                    _isPointerInSubmenu = false;
                    _submenuHideTimer.Stop();
                    _submenuHideTimer.Start();
                });
        }

        _submenu.ShowForScenario(sc, _nodesProvider(), this, rowTopDip);
    }

    private void PinnedScenario_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isPointerInScenarioRow = false;
        _submenuHideTimer.Stop();
        _submenuHideTimer.Start();
    }

    private void CloseSubmenu()
    {
        if (_submenu != null)
        {
            var sub = _submenu;
            _submenu = null;
            _isPointerInSubmenu = false;
            try { sub.Close(); } catch { }
        }
    }

    private void ScheduleDeactivationCheck()
    {
        if (_closing) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_closing) return;
            bool anyActive = IsActive || (_submenu != null && _submenu.IsActive);
            if (!anyActive)
            {
                try { Close(); } catch { }
            }
        });
    }

    private async void PinnedScenarioToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ScenarioItem sc) return;
        await _onToggleScenario(sc);
        RefreshContent();
    }

    private void ShowMain_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _onShowMain();
    }

    private async void ToggleCore_Click(object sender, RoutedEventArgs e)
    {
        Close();
        await _onToggleCore();
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        _onToggleTheme();
        RefreshContent();
    }

    private void ExitApp_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _onExitApp();
    }

    private void Window_Deactivated(object sender, EventArgs e) => ScheduleDeactivationCheck();

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            try { Close(); } catch { }
        }
    }
}
