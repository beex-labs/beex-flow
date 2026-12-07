using System.Windows;
using System.Windows.Input;
using BeeXFlow.Models;
using BeeXFlow.Services;

namespace BeeXFlow.Views;

public partial class TrayNodeSubmenuWindow : Window
{
    private readonly Func<ScenarioItem, string, Task> _onSelectNode;
    private readonly Action _onDeactivatedNotify;
    private readonly Action _onHoverEntered;
    private readonly Action _onHoverLeft;
    private readonly List<ScenarioNodeOption> _options = new();
    private CancellationTokenSource? _probeCts;
    private ScenarioItem? _scenario;

    public string? CurrentScenarioId => _scenario?.Id;

    public TrayNodeSubmenuWindow(
        Func<ScenarioItem, string, Task> onSelectNode,
        Action onDeactivatedNotify,
        Action onHoverEntered,
        Action onHoverLeft)
    {
        InitializeComponent();
        _onSelectNode = onSelectNode;
        _onDeactivatedNotify = onDeactivatedNotify;
        _onHoverEntered = onHoverEntered;
        _onHoverLeft = onHoverLeft;
        Closed += (_, _) => Cleanup();
    }

    public void ShowForScenario(ScenarioItem scenario, List<ProxyNode> nodes, Window anchorMenu, double anchorRowTopDip)
    {
        CleanupOptionsAndProbe();
        _scenario = scenario;

        HeaderTitle.Text = $"{scenario.Name} · {LocalizationManager.L("TraySwitchNodeTitle")}";
        HeaderSub.Text = LocalizationManager.L("TrayProbingHint");

        var directOpt = new ScenarioNodeOption(ScenarioItem.DirectNodeId, "直连 (DIRECT)")
        {
            IsCurrent = scenario.NodeId == ScenarioItem.DirectNodeId
        };
        _options.Add(directOpt);

        foreach (var n in nodes)
        {
            _options.Add(new ScenarioNodeOption(n.Id, n.Name, n)
            {
                IsCurrent = string.Equals(scenario.NodeId, n.Id, StringComparison.OrdinalIgnoreCase)
            });
        }

        NodesList.ItemsSource = null;
        NodesList.ItemsSource = _options;

        Opacity = 0;
        if (!IsVisible) Show();
        UpdateLayout();

        var wa = SystemParameters.WorkArea;
        // Prefer placing to the left of TrayMenuWindow (since tray is usually bottom-right); fall back to right if clipped
        double targetLeft = anchorMenu.Left - ActualWidth + 14;
        if (targetLeft < wa.Left)
            targetLeft = anchorMenu.Left + anchorMenu.ActualWidth - 14;
        if (targetLeft + ActualWidth > wa.Right)
            targetLeft = wa.Right - ActualWidth;

        double targetTop = anchorRowTopDip - 16;
        if (targetTop + ActualHeight > wa.Bottom)
            targetTop = wa.Bottom - ActualHeight;
        if (targetTop < wa.Top)
            targetTop = wa.Top;

        Left = targetLeft;
        Top = targetTop;
        Opacity = 1;

        if (nodes.Count > 0)
        {
            _probeCts = new CancellationTokenSource();
            var ct = _probeCts.Token;
            _ = RunProbeAsync(nodes, ct);
        }
        else
        {
            HeaderSub.Text = LocalizationManager.L("TraySwitchReadyHint");
        }
    }

    private async Task RunProbeAsync(List<ProxyNode> nodes, CancellationToken ct)
    {
        try
        {
            await LatencyTester.TestAllLatencyAndCertAsync(nodes, maxConcurrency: 16, ct: ct);
            if (!ct.IsCancellationRequested)
            {
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (!ct.IsCancellationRequested)
                        HeaderSub.Text = LocalizationManager.L("TraySwitchReadyHint");
                });
            }
        }
        catch { }
    }

    private async void NodeItem_Click(object sender, RoutedEventArgs e)
    {
        if (_scenario == null || (sender as FrameworkElement)?.Tag is not ScenarioNodeOption opt)
            return;

        var sc = _scenario;
        foreach (var item in _options)
            item.IsCurrent = item.Id == opt.Id;

        await _onSelectNode(sc, opt.Id);
    }

    private void Window_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => _onHoverEntered();
    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => _onHoverLeft();

    private void Window_Deactivated(object sender, EventArgs e) => _onDeactivatedNotify();

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            try { Close(); } catch { }
        }
    }

    private void CleanupOptionsAndProbe()
    {
        try { _probeCts?.Cancel(); _probeCts?.Dispose(); } catch { }
        _probeCts = null;
        foreach (var opt in _options) opt.Dispose();
        _options.Clear();
    }

    private void Cleanup() => CleanupOptionsAndProbe();
}
