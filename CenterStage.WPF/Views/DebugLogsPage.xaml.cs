using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using CenterStage.Core.Services;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CenterStage.WPF.Views;

public partial class DebugLogsPage : System.Windows.Controls.UserControl
{
    private DebugLogViewModel? _viewer;
    private IDebugFileLogger? _logger;
    private Window? _owner;
    private bool _refreshing, _changing;
    private string? _changeError;
    internal Task PendingFileLoggingChange { get; private set; } = Task.CompletedTask;
    internal Action<string> CopyText { get; set; } = System.Windows.Clipboard.SetText;

    public DebugLogsPage() : this(null, null) { }
    internal DebugLogsPage(IDebugFileLogger? injectedLogger, ResourceDictionary? resources)
    {
        if (resources != null) Resources.MergedDictionaries.Add(resources);
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_viewer != null) return;
            _logger = injectedLogger ?? (System.Windows.Application.Current as App)?.ServiceProvider?.GetService<IDebugFileLogger>();
            _viewer = new DebugLogViewModel(_logger, Dispatcher);
            _viewer.PropertyChanged += ViewerChanged;
            _owner = Window.GetWindow(this);
            if (_owner != null) _owner.Activated += OwnerActivated;
            SyncSwitch();
            DataContext = _viewer;
            _ = LoadLogAsync(_viewer);
        };
        Unloaded += (_, _) =>
        {
            if (_owner != null) _owner.Activated -= OwnerActivated;
            _owner = null;
            if (_viewer != null)
            {
                _viewer.PropertyChanged -= ViewerChanged;
                _viewer.Dispose();
            }
            _viewer = null;
            DataContext = null;
        };
    }

    private async Task LoadLogAsync(DebugLogViewModel viewer)
    {
        // A late page load must not consume a newer toggle's error, even if the text repeats.
        var error = _changeError;
        await viewer.SelectLevel((LogLevelFilter.SelectedItem as ComboBoxItem)?.Content?.ToString());
        if (error != null && ReferenceEquals(error, _changeError) && viewer == _viewer && IsLoaded)
        {
            _changeError = null;
            viewer.ReportAction(error);
        }
    }

    private void OwnerActivated(object? sender, EventArgs e)
    {
        if (_changing || _viewer == null) return;
        if (FileLoggingSwitch.IsChecked != (_logger?.IsEnabled == true) || !_viewer.IsCurrentSession)
        {
            _changeError = null;
            SyncSwitch();
            _ = _viewer.RefreshAsync();
        }
    }

    private void ViewerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // A refresh, filter or clear can discover that the writer stopped while the page stayed active.
        if (!_changing && string.IsNullOrEmpty(e.PropertyName)) SyncSwitch();
    }

    private void SyncSwitch()
    {
        _refreshing = true;
        try
        {
            FileLoggingSwitch.IsEnabled = _logger != null && !_changing;
            if (!_changing) FileLoggingSwitch.IsChecked = _logger?.IsEnabled == true;
        }
        finally { _refreshing = false; }
    }

    private void FileLogging_Changed(object sender, RoutedEventArgs e)
    {
        if (_refreshing || _changing || !IsLoaded || _logger == null) return;
        PendingFileLoggingChange = ChangeFileLoggingAsync(_logger, FileLoggingSwitch.IsChecked == true);
    }

    private async Task ChangeFileLoggingAsync(IDebugFileLogger logger, bool enabled)
    {
        _changing = true;
        _changeError = null;
        SyncSwitch();
        _viewer?.ReportAction("Updating diagnostic logging…");
        try
        {
            var services = (System.Windows.Application.Current as App)?.ServiceProvider;
            await Services.FileLoggingChange.ApplyAsync(logger, enabled, services);
        }
        catch (Exception ex) { _changeError = "File logging was not changed: " + ex.Message; }
        finally
        {
            _changing = false;
            if (IsLoaded) SyncSwitch();
        }
        if (IsLoaded && _viewer is { } viewer) await LoadLogAsync(viewer);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_viewer is not { } viewer) return;
        if (!viewer.CanCopy) { viewer.RefreshIfLogChanged(); return; }
        CopyEntries(viewer, viewer.Content, "Copied visible log entries.");
    }

    // Let Ctrl+C report a stale selection without ever copying its contents.
    private void CanCopyRows(object sender, System.Windows.Input.CanExecuteRoutedEventArgs e) =>
        e.CanExecute = LogRows.SelectedItems.Count > 0 && _viewer is { } viewer &&
            (viewer.CanCopy || (viewer.CanRefresh && !viewer.IsCurrentSession));

    private void CopyRows(object sender, System.Windows.Input.ExecutedRoutedEventArgs e)
    {
        if (_viewer is not { } viewer) return;
        e.Handled = true;
        if (!viewer.CanCopy) { viewer.RefreshIfLogChanged(); return; }
        var selected = LogRows.SelectedItems.Cast<LogRow>().ToHashSet();
        CopyEntries(viewer, string.Concat(viewer.Rows.Where(selected.Contains).Select(row => row.Original)),
            "Copied selected log entries.");
    }

    private void CopyEntries(DebugLogViewModel viewer, string text, string successMessage)
    {
        try
        {
            CopyText(text);
            viewer.ReportAction(successMessage);
        }
        catch (ExternalException)
        {
            viewer.ReportAction("Could not copy log entries. The clipboard is busy. Try again.");
        }
    }

    private void LogLevelFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (_viewer != null) _ = _viewer.SelectLevel((LogLevelFilter.SelectedItem as ComboBoxItem)?.Content?.ToString()); }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    { if (_viewer != null) await _viewer.RefreshAsync(); }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        var viewer = _viewer;
        if (viewer == null) return;
        if (!viewer.CanClear) { viewer.RefreshIfLogChanged(); return; }
        if (viewer.ReviewedTarget is not { } target) return;
        if (AppDialog.Confirm(Window.GetWindow(this), "Clear diagnostic log?",
            "This removes all entries in the current log file, including entries hidden by your filter. Other log files stay unchanged.",
            "Clear log") && viewer == _viewer && IsLoaded)
            await viewer.ClearAsync(target);
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = _viewer?.LogFolderPath;
            if (!Directory.Exists(folder)) { _viewer?.ReportAction("No log folder is available. Enable file logging first."); return; }
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true, Verb = "open" });
            _viewer?.ReportAction("Opened log folder in File Explorer");
        }
        catch (Exception ex) { _viewer?.ReportAction("Could not open log folder: " + ex.Message); }
    }
}
