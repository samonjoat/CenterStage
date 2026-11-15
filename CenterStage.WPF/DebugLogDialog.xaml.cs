using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CenterStage.Core.Services;
using CenterStage.WPF.ViewModels;

namespace CenterStage.WPF;

public partial class DebugLogDialog : Window
{
    private readonly IDebugFileLogger? _logger;
    private DebugLogViewModel? _viewer;
    public DebugLogDialog(IDebugFileLogger? debugLogger = null) : this(debugLogger, null) { }
    internal DebugLogDialog(IDebugFileLogger? debugLogger, ResourceDictionary? resources)
    {
        if (resources != null) Resources.MergedDictionaries.Add(resources);
        InitializeComponent();
        CenterStage.WPF.Services.WindowFrameAppearance.Configure(this);
        _logger = debugLogger;
        Loaded += (_, _) =>
        {
            if (_viewer != null) return;
            _viewer = new DebugLogViewModel(_logger, Dispatcher);
            DataContext = _viewer;
            _ = _viewer.SelectLevel((LogLevelFilter.SelectedItem as ComboBoxItem)?.Content?.ToString());
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewer?.Dispose(); _viewer = null; DataContext = null;
        base.OnClosed(e);
    }

    private void LogLevelFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (_viewer != null) _ = _viewer.SelectLevel((LogLevelFilter.SelectedItem as ComboBoxItem)?.Content?.ToString()); }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    { if (_viewer != null) await _viewer.RefreshAsync(); }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var viewer = _viewer;
        if (viewer?.CanClear != true) return;
        var result = System.Windows.MessageBox.Show("Clear all entries in the current log file?", "Clear Debug Logs",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (result == MessageBoxResult.Yes) await viewer.ClearAsync();
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (_viewer?.LogFilePath is not string path || !File.Exists(path))
        { _viewer?.ReportAction("No log file is available to open."); return; }
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            _viewer.ReportAction("Opened log file in the default editor");
        }
        catch (Exception ex) { _viewer.ReportAction("Could not open log file: " + ex.Message); }
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
