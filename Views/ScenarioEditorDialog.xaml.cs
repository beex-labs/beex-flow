using System.IO;
using System.Windows;
using BeeXFlow.Models;

namespace BeeXFlow.Views;

public record NodeChoice(string Id, string Label);

public partial class ScenarioEditorDialog : Window
{
    public ScenarioItem ResultScenario { get; private set; }

    public ScenarioEditorDialog(ScenarioItem scenario, IEnumerable<ProxyNode> nodes)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Services.ThemeManager.ApplyWindowTitleBar(this);
        ResultScenario = scenario.Clone();

        var choices = new List<NodeChoice>
        {
            new(ScenarioItem.DirectNodeId, "直连 (DIRECT)"),
            new(ScenarioItem.BlockNodeId, "拦截 (BLOCK)")
        };
        choices.AddRange(nodes.Select(n => new NodeChoice(n.Id, $"{n.DisplayTitle}  ({n.EndpointSummary})")));
        NodeCombo.ItemsSource = choices;

        NameBox.Text = ResultScenario.Name;
        NodeCombo.SelectedValue = choices.Any(c => c.Id == ResultScenario.NodeId)
            ? ResultScenario.NodeId
            : ScenarioItem.DirectNodeId;
        RemoteDnsCheck.IsChecked = ResultScenario.UseRemoteDns;
        PinToTrayCheck.IsChecked = ResultScenario.PinToTray;
        ProcessNamesBox.Text = string.Join(Environment.NewLine, ResultScenario.ProcessNames);
        FolderPathsBox.Text = string.Join(Environment.NewLine, ResultScenario.FolderPaths);
        DomainsBox.Text = string.Join(Environment.NewLine, ResultScenario.Domains);
        IpsBox.Text = string.Join(Environment.NewLine, ResultScenario.IpCidrs);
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
        ResultScenario.ProcessNames = ParseLines(ProcessNamesBox.Text);
        ResultScenario.FolderPaths = ParseLines(FolderPathsBox.Text);
        ResultScenario.Domains = ParseLines(DomainsBox.Text);
        ResultScenario.IpCidrs = ParseLines(IpsBox.Text);

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
