using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CenterStage.Core.Services;
using CenterStage.WPF.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CenterStage.WPF.Views;

public partial class DebugLogsPage : System.Windows.Controls.UserControl
{
    private DebugLogViewModel? _viewer;
    public DebugLogsPage() : this(null, null) { }
    internal DebugLogsPage(IDebugFileLogger? injectedLogger, ResourceDictionary? resources)
    {
        if (resources != null) Resources.MergedDictionaries.Add(resources);
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_viewer != null) return;
            var logger = injectedLogger ?? (System.Windows.Application.Current as App)?.ServiceProvider?.GetService<IDebugFileLogger>();
            _viewer = new DebugLogViewModel(logger, Dispatcher);
            DataContext = _viewer;
            _ = _viewer.SelectLevel((LogLevelFilter.SelectedItem as ComboBoxItem)?.Content?.ToString());
        };
        Unloaded += (_, _) => { _viewer?.Dispose(); _viewer = null; DataContext = null; };
    }

    private void LogLevelFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (_viewer != null) _ = _viewer.SelectLevel((LogLevelFilter.SelectedItem as ComboBoxItem)?.Content?.ToString()); }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    { if (_viewer != null) await _viewer.RefreshAsync(); }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var viewer = _viewer;
        if (viewer?.CanClear != true) return;
        var result = System.Windows.MessageBox.Show("Clear all entries in the current log file?", "Clear Diagnostic Logs",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (result == MessageBoxResult.Yes) await viewer.ClearAsync();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = _viewer?.LogFilePath is string path ? Path.GetDirectoryName(path)! :
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CenterStage");
            if (!Directory.Exists(folder)) { _viewer?.ReportAction("No log folder is available. Enable file logging first."); return; }
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true, Verb = "open" });
            _viewer?.ReportAction("Opened log folder in File Explorer");
        }
        catch (Exception ex) { _viewer?.ReportAction("Could not open log folder: " + ex.Message); }
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (_viewer?.LogFilePath is not string path || !File.Exists(path))
        { _viewer?.ReportAction("No log file is available to open."); return; }
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "open" });
            _viewer.ReportAction("Opened the complete log file in the default editor");
        }
        catch (Exception ex) { _viewer.ReportAction("Could not open log file: " + ex.Message); }
    }
}
