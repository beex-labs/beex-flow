using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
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
    private readonly Func<(bool IsRunning, int ActiveCount, List<ScenarioItem> Pinned)> _stateProvider;

    public TrayMenuWindow(
        Func<(bool IsRunning, int ActiveCount, List<ScenarioItem> Pinned)> stateProvider,
        Func<ScenarioItem, Task> onToggleScenario,
        Action onShowMain,
        Func<Task> onToggleCore,
        Action onToggleTheme,
        Action onExitApp)
    {
        InitializeComponent();
        _stateProvider = stateProvider;
        _onToggleScenario = onToggleScenario;
        _onShowMain = onShowMain;
        _onToggleCore = onToggleCore;
        _onToggleTheme = onToggleTheme;
        _onExitApp = onExitApp;

        RefreshContent();
    }

    public void RefreshContent()
    {
        var (isRunning, activeCount, pinned) = _stateProvider();

        if (isRunning)
        {
            StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 197, 94));
            StatusPillText.Text = "运行中";
            HeaderStatusSub.Text = $"并发 {activeCount} 个启用场景";
            CoreToggleBtn.Content = "停止全部代理服务";
        }
        else
        {
            StatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(100, 116, 139));
            StatusPillText.Text = "已停止";
            HeaderStatusSub.Text = "点击下方启动或切换场景";
            CoreToggleBtn.Content = "启动全部已启用场景";
        }

        PinnedScenariosList.ItemsSource = pinned;
        NoPinnedHint.Visibility = pinned.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ThemeBtn.Content = ThemeManager.IsDark ? "切换浅色主题" : "切换深色主题";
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

    private void Window_Deactivated(object sender, EventArgs e)
    {
        try { Close(); } catch { }
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            try { Close(); } catch { }
        }
    }
}
