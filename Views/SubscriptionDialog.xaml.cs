using System.Collections.ObjectModel;
using System.Windows;
using BeeXFlow.Models;
using BeeXFlow.Services;

namespace BeeXFlow.Views;

public partial class SubscriptionDialog : Window
{
    private readonly AppConfigData _config;
    private readonly ObservableCollection<SubscriptionItem> _subs;
    public bool NodesChanged { get; private set; }

    public SubscriptionDialog(AppConfigData config)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Services.ThemeManager.ApplyWindowTitleBar(this);
        _config = config;
        _subs = new ObservableCollection<SubscriptionItem>(_config.Subscriptions);
        SubGrid.ItemsSource = _subs;
    }

    private async void AddAndFetch_Click(object sender, RoutedEventArgs e)
    {
        var name = SubNameBox.Text.Trim();
        var url = SubUrlBox.Text.Trim();
        if (string.IsNullOrEmpty(url))
        {
            System.Windows.MessageBox.Show("请输入订阅地址。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var sub = new SubscriptionItem
        {
            Name = string.IsNullOrEmpty(name) ? "新订阅" : name,
            Url = url
        };
        _config.Subscriptions.Add(sub);
        _subs.Add(sub);
        SubUrlBox.Clear();

        await UpdateSingleAsync(sub);
    }

    private async void UpdateSelected_Click(object sender, RoutedEventArgs e)
    {
        if (SubGrid.SelectedItem is not SubscriptionItem sub)
        {
            System.Windows.MessageBox.Show("请先选中一条订阅。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await UpdateSingleAsync(sub);
    }

    private async void UpdateAll_Click(object sender, RoutedEventArgs e)
    {
        if (_subs.Count == 0) return;
        foreach (var sub in _subs.ToList())
            await UpdateSingleAsync(sub);
    }

    private async Task UpdateSingleAsync(SubscriptionItem sub)
    {
        SetBusy(true, $"正在拉取「{sub.Name}」...");
        try
        {
            var (fetched, usedRoute) = await SubscriptionService.FetchSubscriptionAsync(
                sub,
                _config.Settings.SubscriptionProxy,
                msg => Dispatcher.BeginInvoke(() => StatusLabel.Text = msg));

            SubscriptionService.MergeSubscriptionNodes(_config, sub, fetched);
            NodesChanged = true;
            ConfigStore.Save(_config);
            StatusLabel.Text = $"「{sub.Name}」更新成功（{usedRoute}），共 {fetched.Count} 个节点";
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"更新失败：{ex.Message}";
            System.Windows.MessageBox.Show($"拉取订阅「{sub.Name}」失败：\n{ex.Message}", "订阅错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false, StatusLabel.Text);
        }
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        if (SubGrid.SelectedItem is not SubscriptionItem sub) return;
        var res = System.Windows.MessageBox.Show(
            $"确定删除订阅「{sub.Name}」及其导入的节点吗？",
            "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        _config.Subscriptions.Remove(sub);
        _subs.Remove(sub);
        _config.Nodes.RemoveAll(n => n.SubscriptionId == sub.Id);
        NodesChanged = true;
        ConfigStore.Save(_config);
        StatusLabel.Text = $"已删除「{sub.Name}」";
    }

    private void SetBusy(bool busy, string status)
    {
        UpdateAllBtn.IsEnabled = !busy;
        UpdateSelectedBtn.IsEnabled = !busy;
        StatusLabel.Text = status;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
