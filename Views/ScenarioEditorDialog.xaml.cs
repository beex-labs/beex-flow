using System.IO;
using System.Windows;
using BeeXFlow.Models;
using BeeXFlow.Services;

namespace BeeXFlow.Views;

public partial class ScenarioEditorDialog : Window
{
    public ScenarioItem ResultScenario { get; private set; }
    private readonly List<ProxyNode> _nodes;
    private readonly List<ScenarioNodeOption> _nodeOptions = new();
    private CancellationTokenSource? _probeCts;

    public ScenarioEditorDialog(ScenarioItem scenario, IEnumerable<ProxyNode> nodes)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Services.ThemeManager.ApplyWindowTitleBar(this);
        Closed += (_, _) => CleanupProbeAndOptions();
        ResultScenario = scenario.Clone();
        _nodes = nodes.ToList();

        _nodeOptions.Add(new ScenarioNodeOption(ScenarioItem.DirectNodeId, "直连 (DIRECT)"));
        _nodeOptions.Add(new ScenarioNodeOption(ScenarioItem.BlockNodeId, "拦截 (BLOCK)"));
        foreach (var n in _nodes)
            _nodeOptions.Add(new ScenarioNodeOption(n.Id, n.Name, n));
        NodeCombo.ItemsSource = _nodeOptions;

        NameBox.Text = ResultScenario.Name;
        NodeCombo.SelectedValue = _nodeOptions.Any(c => c.Id == ResultScenario.NodeId)
            ? ResultScenario.NodeId
            : ScenarioItem.DirectNodeId;
        RemoteDnsCheck.IsChecked = ResultScenario.UseRemoteDns;
        PinToTrayCheck.IsChecked = ResultScenario.PinToTray;
        AutoFailoverCheck.IsChecked = ResultScenario.AutoFailoverSameRegion;
        AutoSelectFastestCheck.IsChecked = ResultScenario.AutoFailoverSameRegion && ResultScenario.AutoSelectFastestInRegion;
        AutoSelectFastestCheck.Visibility = ResultScenario.AutoFailoverSameRegion ? Visibility.Visible : Visibility.Collapsed;
        ProcessNamesBox.Text = string.Join(Environment.NewLine, ResultScenario.ProcessNames);
        FolderPathsBox.Text = string.Join(Environment.NewLine, ResultScenario.FolderPaths);
        DomainsBox.Text = string.Join(Environment.NewLine, ResultScenario.Domains);
        IpsBox.Text = string.Join(Environment.NewLine, ResultScenario.IpCidrs);
        UpdateDetectedRegionHint();
    }

    private void AutoFailoverCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (AutoSelectFastestCheck == null) return;
        bool enabled = AutoFailoverCheck.IsChecked == true;
        AutoSelectFastestCheck.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (!enabled)
            AutoSelectFastestCheck.IsChecked = false;
    }

    private void NodeCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        => UpdateDetectedRegionHint();

    private void UpdateDetectedRegionHint()
    {
        if (DetectedRegionHint == null) return;
        var selectedId = NodeCombo.SelectedValue as string;
        if (string.IsNullOrEmpty(selectedId) || selectedId is ScenarioItem.DirectNodeId or ScenarioItem.BlockNodeId)
        {
            DetectedRegionHint.Text = "当前选择为直连或拦截，不适用同地区节点自动切换。";
            return;
        }

        var node = _nodes.FirstOrDefault(n => string.Equals(n.Id, selectedId, StringComparison.OrdinalIgnoreCase));
        var region = NodeRegionDetector.DetectRegion(node);
        if (!region.IsKnown || node == null)
        {
            DetectedRegionHint.Text = "当前节点识别地区：未识别（节点名称需包含地区名或代码，如 日本 / JP / 香港 / HK 等）";
            return;
        }

        var others = NodeRegionDetector.GetSameRegionCandidates(node, _nodes).Count;
        DetectedRegionHint.Text = $"当前节点识别地区：{region.DisplayName} ({region.Code}) · 同地区其余候选节点：{others} 个（仅当节点断连或 509 证书失效时切换）";
    }

    private void NodeCombo_DropDownOpened(object? sender, EventArgs e)
    {
        if (_nodes.Count == 0) return;
        try { _probeCts?.Cancel(); _probeCts?.Dispose(); } catch { }
        _probeCts = new CancellationTokenSource();
        var ct = _probeCts.Token;
        _ = LatencyTester.TestAllLatencyAndCertAsync(_nodes, maxConcurrency: 16, ct: ct);
    }

    private void CleanupProbeAndOptions()
    {
        try { _probeCts?.Cancel(); _probeCts?.Dispose(); } catch { }
        _probeCts = null;
        foreach (var opt in _nodeOptions) opt.Dispose();
    }

    private void PickRunning_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ProcessPickerDialog { Owner = this };
        if (dlg.ShowDialog() == true && dlg.SelectedExeNames.Count > 0)
        {
            AppendUniqueLines(ProcessNamesBox, dlg.SelectedExeNames);
        }
    }

    private void BrowseExe_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择程序 (.exe)",
            Filter = "可执行程序 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            Multiselect = true
        };
        if (ofd.ShowDialog() == true)
        {
            var names = ofd.FileNames.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Cast<string>();
            AppendUniqueLines(ProcessNamesBox, names);
        }
    }

    private void ScanFolderExe_Click(object sender, RoutedEventArgs e)
    {
        using var fbd = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择软件安装目录（将自动扫描所有 .exe 进程名）"
        };
        if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK && Directory.Exists(fbd.SelectedPath))
        {
            try
            {
                var exes = Directory.EnumerateFiles(fbd.SelectedPath, "*.exe", SearchOption.AllDirectories)
                    .Select(Path.GetFileName)
                    .Where(n => !string.IsNullOrEmpty(n))
                    .Cast<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                AppendUniqueLines(ProcessNamesBox, exes);
                System.Windows.MessageBox.Show($"已扫描并添加 {exes.Count} 个 .exe 进程名。", "扫描完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"扫描目录出错：{ex.Message}", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        using var fbd = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择要整目录接管的软件文件夹"
        };
        if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
        {
            AppendUniqueLines(FolderPathsBox, new[] { fbd.SelectedPath.TrimEnd('\\') });
        }
    }

    private static void AppendUniqueLines(System.Windows.Controls.TextBox box, IEnumerable<string> items)
    {
        var existing = ParseLines(box.Text);
        var set = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (set.Add(item)) existing.Add(item);
        }
        box.Text = string.Join(Environment.NewLine, existing);
    }

    private static List<string> ParseLines(string text)
        => text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
               .Distinct(StringComparer.OrdinalIgnoreCase)
               .ToList();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            System.Windows.MessageBox.Show("请填写场景名称。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ResultScenario.Name = name;
        ResultScenario.NodeId = (NodeCombo.SelectedValue as string) ?? ScenarioItem.DirectNodeId;
        ResultScenario.UseRemoteDns = RemoteDnsCheck.IsChecked == true;
        ResultScenario.PinToTray = PinToTrayCheck.IsChecked == true;
        ResultScenario.AutoFailoverSameRegion = AutoFailoverCheck.IsChecked == true;
        ResultScenario.AutoSelectFastestInRegion = ResultScenario.AutoFailoverSameRegion && AutoSelectFastestCheck.IsChecked == true;
        ResultScenario.ProcessNames = ParseLines(ProcessNamesBox.Text);
        ResultScenario.FolderPaths = ParseLines(FolderPathsBox.Text);
        ResultScenario.Domains = ParseLines(DomainsBox.Text);
        ResultScenario.IpCidrs = ParseLines(IpsBox.Text);

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
