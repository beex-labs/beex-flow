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
