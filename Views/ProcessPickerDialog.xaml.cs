using System.Diagnostics;
using System.IO;
using System.Windows;

namespace BeeXFlow.Views;

public class RunningProcessEntry
{
    public bool IsSelected { get; set; }
    public string ExeName { get; set; } = "";
    public string WindowTitle { get; set; } = "";
    public string FullPath { get; set; } = "";
}

public partial class ProcessPickerDialog : Window
{
    private List<RunningProcessEntry> _all = new();
    public List<string> SelectedExeNames { get; private set; } = new();

    public ProcessPickerDialog()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Services.ThemeManager.ApplyWindowTitleBar(this);
        Loaded += async (_, _) => await LoadProcessesAsync();
    }

    private async Task LoadProcessesAsync()
    {
        var list = await Task.Run(() =>
        {
            var map = new Dictionary<string, RunningProcessEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    var exeName = p.ProcessName + ".exe";
                    var title = p.MainWindowTitle ?? "";
                    string fullPath = "";
                    try { fullPath = p.MainModule?.FileName ?? ""; } catch { }

                    if (map.TryGetValue(exeName, out var existing))
                    {
                        if (string.IsNullOrEmpty(existing.WindowTitle) && !string.IsNullOrEmpty(title))
                            existing.WindowTitle = title;
                        if (string.IsNullOrEmpty(existing.FullPath) && !string.IsNullOrEmpty(fullPath))
                            existing.FullPath = fullPath;
                    }
                    else
                    {
                        map[exeName] = new RunningProcessEntry
                        {
                            ExeName = exeName,
                            WindowTitle = title,
                            FullPath = fullPath
                        };
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }

            return map.Values
                .OrderByDescending(x => !string.IsNullOrEmpty(x.WindowTitle))
                .ThenBy(x => x.ExeName)
                .ToList();
        });

        _all = list;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var q = (SearchBox?.Text ?? "").Trim();
        bool windowOnly = WindowOnlyCheck?.IsChecked == true;

        var filtered = _all.Where(x =>
            (!windowOnly || !string.IsNullOrEmpty(x.WindowTitle)) &&
            (string.IsNullOrEmpty(q) ||
             x.ExeName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             x.WindowTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             x.FullPath.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        ProcessGrid.ItemsSource = filtered;
    }

    private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => ApplyFilter();
    private void FilterChanged(object sender, RoutedEventArgs e) => ApplyFilter();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadProcessesAsync();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        SelectedExeNames = _all.Where(x => x.IsSelected).Select(x => x.ExeName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (SelectedExeNames.Count == 0 && ProcessGrid.SelectedItem is RunningProcessEntry single)
            SelectedExeNames.Add(single.ExeName);

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
