using System.Windows;
using CenterStage.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CenterStage.WPF.Views;

public partial class DiagnosticsOptionsPage : System.Windows.Controls.UserControl
{
    private IDebugFileLogger? _logger;
    private Window? _owner;
    private bool _refreshing, _changing;
    private string? _error;
    internal Task PendingFileLoggingChange { get; private set; } = Task.CompletedTask;
    public DiagnosticsOptionsPage() : this(null) { }
    internal DiagnosticsOptionsPage(IDebugFileLogger? logger)
    {
        _logger = logger;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _logger ??= (System.Windows.Application.Current as App)?.ServiceProvider?.GetService<IDebugFileLogger>();
            _owner = Window.GetWindow(this);
            if (_owner != null) _owner.Activated += OwnerActivated;
            RefreshFileLogging();
        };
        Unloaded += (_, _) =>
        {
            if (_owner != null) _owner.Activated -= OwnerActivated;
            _owner = null;
        };
    }
    private void OwnerActivated(object? sender, EventArgs e) => RefreshFileLogging();
    private void RefreshFileLogging()
    {
        _refreshing = true;
        try
        {
            FileLoggingSwitch.IsEnabled = _logger != null && !_changing;
            if (!_changing) FileLoggingSwitch.IsChecked = _logger?.IsEnabled == true;
            FileLoggingStatus.Text = _changing ? "Updating file logging…" : _error ?? _logger?.LastError ??
                (_logger?.IsEnabled == true ? "File logging is on. View its contents in Logs." : "File logging is off.");
        }
        finally { _refreshing = false; }
    }
    private void FileLogging_Changed(object sender, RoutedEventArgs e)
    {
        if (_refreshing || _changing || !IsLoaded || _logger == null) return;
        PendingFileLoggingChange = ChangeFileLogging(FileLoggingSwitch.IsChecked == true);
    }
    private async Task ChangeFileLogging(bool enabled)
    {
        var logger = _logger!;
        _changing = true; _error = null; RefreshFileLogging();
        try
        {
            await Task.Run(() =>
            {
                if (enabled)
                {
                    if (logger.EnableDebugLogging() == null)
                        throw new InvalidOperationException(logger.LastError ?? "File logging could not be enabled.");
                }
                else logger.DisableDebugLogging();
            });
        }
        catch (Exception ex) { _error = "File logging was not changed: " + ex.Message; }
        finally { _changing = false; if (IsLoaded) RefreshFileLogging(); }
    }
}
