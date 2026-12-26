using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.WPF.Services;
using Microsoft.Extensions.Logging;

namespace CenterStage.WPF.ViewModels;

/// <summary>Owns one background reader, one pending refresh, and the viewer's publication lifetime.</summary>
internal sealed class DebugLogViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly IDebugFileLogger? _logger;
    private readonly Dispatcher _dispatcher;
    private readonly Func<string, LogLevel?, CancellationToken, Task<DebugLogSnapshot>> _read;
    private readonly Channel<Request> _requests = Channel.CreateBounded<Request>(
        new BoundedChannelOptions(1) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest },
        itemDropped: request => request.Done.TrySetResult());
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private LogLevel? _filter;
    private long _version;
    private int _disposed;
    private bool _clearing;
    private bool _hasVisibleEntries;
    private bool _hasContent;
    internal DebugLogTarget? ReviewedTarget { get; private set; }
    internal bool IsCurrentSession => ReviewedTarget == _logger?.CurrentTarget;
    public bool CanCopy => _hasVisibleEntries && CanClear;
    private string _content = "";
    private string _status = "No active log file";
    private string _snapshotWarnings = "";
    private string _readFailure = "";
    private string? _clearFailure;
    private string? _path;

    public DebugLogViewModel(IDebugFileLogger? logger, Dispatcher dispatcher,
        Func<string, LogLevel?, CancellationToken, Task<DebugLogSnapshot>>? read = null)
    {
        _logger = logger; _dispatcher = dispatcher;
        _read = read ?? new DebugLogReader().ReadAsync;
        _worker = Task.Run(WorkerAsync);
    }

    public string Content => _content;
    public IReadOnlyList<LogRow> Rows { get; private set; } = [];
    public string EmptyMessage { get; private set; } = "";
    public string Status => _status;
    public string DisplayPath => _path ?? $"No log file active.\nLog folder: {LogFolderPath}";
    public string? LogFolderPath => ResolveFolder(_path);
    public bool CanOpenFolder { get; private set; }
    private static string? ResolveFolder(string? path) => path != null ? Path.GetDirectoryName(path) :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CenterStage");
    public bool CanClear => Volatile.Read(ref _disposed) == 0 && !_clearing && _hasContent && ReviewedTarget != null && IsCurrentSession;
    public bool CanRefresh => Volatile.Read(ref _disposed) == 0 && !_clearing;
    public Task PendingRead { get; private set; } = Task.CompletedTask;
    internal Task Completion => _worker;

    public Task SelectLevel(string? name)
    {
        _dispatcher.VerifyAccess();
        LogLevel? selected = Enum.TryParse<LogLevel>(name, true, out var level) && level is >= LogLevel.Trace and < LogLevel.None
            ? level : null;
        if (selected != _filter) ClearPreview();
        _filter = selected;
        return RefreshAsync();
    }

    private void ClearPreview()
    {
        _content = ""; Rows = []; EmptyMessage = ""; _snapshotWarnings = "";
        _hasVisibleEntries = _hasContent = false;
    }

    public Task RefreshAsync() => RefreshAsync(null);
    internal void RefreshIfLogChanged()
    {
        if (CanRefresh && !IsCurrentSession)
            _ = RefreshAsync("Log changed. Review the new preview before trying again.");
    }

    private Task RefreshAsync(string? note, string? clearFailure = null)
    {
        _dispatcher.VerifyAccess();
        if (Volatile.Read(ref _disposed) != 0) return Task.CompletedTask;
        var target = _logger?.CurrentTarget;
        if (target != ReviewedTarget) ClearPreview();
        if (_path != target?.Path)
        {
            _path = target?.Path;
            CanOpenFolder = false;
        }
        if (_clearing)
        {
            OnPropertyChanged(null);
            return Task.CompletedTask;
        }
        _clearFailure = clearFailure;
        var request = new Request(Interlocked.Increment(ref _version), target, _filter,
            clearFailure ?? note, new(TaskCreationOptions.RunContinuationsAsynchronously));
        _hasVisibleEntries = false;
        _hasContent = false;
        _readFailure = "";
        _status = "Loading log snapshot...";
        if (Rows.Count == 0) EmptyMessage = _status;
        OnPropertyChanged(null);
        if (!_requests.Writer.TryWrite(request)) request.Done.TrySetResult();
        return PendingRead = request.Done.Task;
    }

    private bool Current(Request request) => Volatile.Read(ref _disposed) == 0 && request.Version == Volatile.Read(ref _version);

    private async Task WorkerAsync()
    {
        var token = _stop.Token;
        try
        {
            await foreach (var request in _requests.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                var folderExists = false;
                try
                {
                    if (!Current(request)) continue;
                    folderExists = Directory.Exists(ResolveFolder(request.Path));
                    var result = request.Path == null ? null : await _read(request.Path, request.Level, token).ConfigureAwait(false);
                    await _dispatcher.InvokeAsync(() =>
                    {
                        if (!Current(request)) return;
                        if (!SessionMatches(request)) return;
                        ReviewedTarget = request.Target;
                        CanOpenFolder = folderExists;
                        _hasContent = result is { Entries: > 0 } or { Text.Length: > 0 } or { UnclassifiedOnly: true };
                        _hasVisibleEntries = !string.IsNullOrWhiteSpace(result?.Text);
                        var loggingOff = _logger?.IsEnabled != true;
                        _content = result?.Text ?? (loggingOff
                            ? "Diagnostic logging is off.\nTurn on Enable logging below to record events."
                            : "No active log file");
                        Rows = result?.Rows ?? [];
                        EmptyMessage = result == null ? _content : Rows.Count > 0 ? "" :
                            result.Truncated ? "No matching entries in the preview. Open the log folder to check the full file." :
                            result.Entries > 0 || result.UnclassifiedOnly ? "No matching entries" : "No log entries yet.";
                        _status = result == null ? (loggingOff ? "0 entries · Logging off" : "No active log file") :
                            result.UnclassifiedOnly ? (request.Level == null ? "Unclassified log text" : "Unclassified log text hidden by filter") :
                            (request.Level == null && result.Entries == result.VisibleEntries
                                ? $"{result.Entries:N0} {(result.Entries == 1 ? "entry" : "entries")}"
                                : $"{result.VisibleEntries:N0} of {result.Entries:N0} entries") +
                            (request.Level == null ? "" : $"; {request.Level}");
                        _snapshotWarnings =
                            (result?.DisplayLimited == true ? $"; latest {DebugLogReader.MaximumVisibleEntries} matching entries only, open the log folder to view the full file" : "") +
                            (result?.Truncated == true ? "; bounded tail excerpt" : "");
                        if (!string.IsNullOrEmpty(request.Note)) _status = request.Note + " " + _status;
                        AppendLoggingWarnings();
                        OnPropertyChanged(null);
                    }).Task.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    try
                    {
                        await _dispatcher.InvokeAsync(() =>
                        {
                            if (!Current(request)) return;
                            if (!SessionMatches(request)) return;
                            ReviewedTarget = request.Target;
                            ClearPreview();
                            CanOpenFolder = folderExists;
                            EmptyMessage = "Could not load the log. Select Refresh to try again.";
                            _status = "Could not load log: " + ex.Message;
                            // The read failure expires on retry, independently of writer warnings.
                            _readFailure = "; " + _status;
                            AppendLoggingWarnings();
                            if (!string.IsNullOrEmpty(request.Note)) _status = request.Note + " " + _status;
                            OnPropertyChanged(null);
                        }).Task.ConfigureAwait(false);
                    }
                    catch (Exception) { /* The owner dispatcher may be shutting down. */ }
                }
                finally { request.Done.TrySetResult(); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { while (_requests.Reader.TryRead(out var pending)) pending.Done.TrySetResult(); }
    }

    private void AppendLoggingWarnings()
    {
        var dropped = _logger?.DroppedMessageCount ?? 0;
        if (dropped > 0) _snapshotWarnings += $"; {dropped:N0} entries dropped";
        _status += _snapshotWarnings;
        if (_logger?.LastError is string error)
        {
            var warning = ". Logging error: " + error;
            _status += warning;
            if (ReviewedTarget != null) _snapshotWarnings += warning;
            else if (!_logger.IsEnabled) EmptyMessage += "\nLast logging error: " + error;
        }
    }

    private bool SessionMatches(Request request)
    {
        if (request.Target == _logger?.CurrentTarget) return true;
        _ = RefreshAsync(request.Note, _clearFailure);
        return false;
    }

    public async Task ClearAsync(DebugLogTarget? confirmed = null)
    {
        _dispatcher.VerifyAccess();
        if (Volatile.Read(ref _disposed) != 0 || _clearing) return;
        var target = confirmed ?? ReviewedTarget ?? _logger?.CurrentTarget;
        if (target == null || target != _logger?.CurrentTarget)
        {
            await RefreshAsync("Log changed. Review it before clearing.");
            return;
        }
        _clearFailure = null;
        _clearing = true;
        Interlocked.Increment(ref _version);
        _status = "Clearing current log...";
        OnPropertyChanged(null);
        DebugLogClearResult result;
        try { result = await Task.Run(() => _logger?.ClearLogFile(target) ?? new(DebugLogClearStatus.Inactive)); }
        catch (Exception ex) { result = new(DebugLogClearStatus.Failed, Error: ex.Message); }
        if (Volatile.Read(ref _disposed) != 0) return;
        _clearing = false;
        if (result.Status == DebugLogClearStatus.Changed)
        {
            await RefreshAsync("Log changed. Review it before clearing.");
        }
        else if (result.Status == DebugLogClearStatus.Cleared)
        {
            ClearPreview();
            await RefreshAsync("Log clear completed.");
        }
        else
        {
            var failure = result.Status == DebugLogClearStatus.Inactive ? "No active log file to clear" :
                "Could not clear log: " + result.Error;
            if (!_hasContent || !IsCurrentSession)
            {
                await RefreshAsync(null, clearFailure: failure);
                return;
            }
            _clearFailure = failure;
            _status = WithSnapshotWarnings(failure);
            OnPropertyChanged(null);
        }
    }

    private string WithSnapshotWarnings(string status) =>
        _readFailure.Length == 0 && _snapshotWarnings.Length == 0
            ? status : status.TrimEnd('.') + _readFailure + _snapshotWarnings;

    public void ReportAction(string status)
    {
        _dispatcher.VerifyAccess();
        if (Volatile.Read(ref _disposed) != 0) return;
        _status = WithSnapshotWarnings(_clearFailure == null ? status : status.TrimEnd('.') + "; " + _clearFailure);
        OnPropertyChanged(nameof(Status));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Interlocked.Increment(ref _version);
        _requests.Writer.TryComplete(); _stop.Cancel();
        _ = _worker.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
    }
    private sealed record Request(long Version, DebugLogTarget? Target, LogLevel? Level, string? Note, TaskCompletionSource Done)
    {
        public string? Path => Target?.Path;
    }
}
