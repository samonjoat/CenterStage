using System.Diagnostics;
using System.Drawing;
using Microsoft.Extensions.Logging;
using CenterStage.Core.Settings;
using CenterStage.Core.Native;

namespace CenterStage.Core.Services;

/// <summary>
/// Main service orchestrating the complete window centering workflow.
/// </summary>
public class CenteringService : ICenteringService
{
    private readonly IWindowBoundsService _boundsService;
    private readonly IWindowPlacementService _placement;
    private readonly IMonitorService _monitorService;
    private readonly IWindowStateService _stateService;
    private readonly INotificationService _notificationService;
    private readonly ISettingsService _settingsService;
    private readonly ILogger<CenteringService>? _logger;
    private readonly Settings.StatisticsStore? _statsStore;
    private readonly CoalescingStatsWriter? _statsWriter;
    private readonly object _statsGate = new();
    private readonly CenteringStatistics _stats = new();
    private readonly object _persistenceGate = new();
    private CenteringStatistics? _acknowledged;
    private ProfileChangeMonitor? _peerChanges;
    private CenteringStatistics? _history;
    private string? _saveError;
    private bool _generationKnown = true;
    private long _unassignedOperations;
    private bool _retrySharedRead;
    private string? _lastSharedError;
    private int _writerNotificationQueued;
    private bool _activityChanged;
    private DateTime _lastPrune = DateTime.UtcNow;
    private readonly long _startTimestamp = Stopwatch.GetTimestamp();
    private bool _disposed = false;

    public CenteringService(
        IWindowBoundsService boundsService,
        IMonitorService monitorService,
        IWindowStateService stateService,
        INotificationService notificationService,
        ISettingsService settingsService,
        ILogger<CenteringService>? logger = null,
        Settings.StatisticsStore? statsStore = null,
        IWindowPlacementService? placement = null)
    {
        _boundsService = boundsService ?? throw new ArgumentNullException(nameof(boundsService));
        _monitorService = monitorService ?? throw new ArgumentNullException(nameof(monitorService));
        _stateService = stateService ?? throw new ArgumentNullException(nameof(stateService));
        _notificationService = notificationService ?? throw new ArgumentNullException(nameof(notificationService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _logger = logger;
        _statsStore = statsStore;
        _placement = placement ?? new NativeWindowPlacement();

        // Load persisted statistics on startup
        if (_statsStore != null)
        {
            _history = _statsStore.ReadHistory();
            var generation = _history?.ResetId ?? _statsStore.InitialActivityGeneration();
            _generationKnown = generation.HasValue;
            _stats.ResetId = generation.GetValueOrDefault();
            _statsWriter = new CoalescingStatsWriter(PersistActivity);
            _statsWriter.ErrorChanged += ScheduleWriterNotification;

            _logger?.LogInformation("Loaded persisted statistics: {Total} total attempts, {Success} successful, {Events} events",
                _history?.TotalCenteringAttempts ?? 0, _history?.SuccessfulCenterings ?? 0, _history?.CenteringEvents.Count ?? 0);
        }
    }

    public bool CenterForegroundWindow()
    {
        try
        {
            var foregroundWindow = NativeMethods.GetForegroundWindow();
            if (foregroundWindow == IntPtr.Zero)
            {
                _logger?.LogDebug("No foreground window found");
                return false;
            }

            return CenterWindow(foregroundWindow, isManual: true);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Exception centering foreground window");
            return false;
        }
    }

    public bool CenterWindow(IntPtr windowHandle, bool isManual = false)
        => CenterWindowGuarded(windowHandle, isManual, () => true, () => true).Success;

    public bool CenterWindowWhenValid(IntPtr windowHandle, Func<bool> canMove)
        => CenterWindowGuarded(windowHandle, false, canMove, () => true).Success;

    public CenteringOutcome CenterWindowGuarded(IntPtr windowHandle, bool isManual, Func<bool> canMove, Func<bool> isActive)
        => CenterWindowGuarded(windowHandle, isManual, canMove, isActive, deferTransientFailure: false, out _, out _, out _);

    internal CenteringOutcome CenterWindowGuarded(IntPtr windowHandle, bool isManual, Func<bool> canMove, Func<bool> isActive,
        bool deferTransientFailure, out bool failureDeferred, out TimeSpan elapsed, out string processName)
    {
        ArgumentNullException.ThrowIfNull(canMove);
        ArgumentNullException.ThrowIfNull(isActive);
        var stopwatch = Stopwatch.StartNew();
        var process = "Unknown";
        var deferred = false;
        CenteringOutcome? recorded = null;
        CenteringOutcome Finish(CenteringOutcome result)
        {
            if (result.Status is CenteringStatus.Canceled or CenteringStatus.Skipped || !result.Attempted) return result;
            var elapsedMs = (long)stopwatch.Elapsed.TotalMilliseconds;
            if (!isManual && result.IsAccessDenied)
            {
                _logger?.LogDebug("Skipping automatic centering for {ProcessName} (0x{Handle:X}): access denied (UIPI) in {ElapsedMs}ms",
                    process, windowHandle.ToInt64(), elapsedMs);
                return result;
            }
            if (!isManual && !result.Success && deferTransientFailure && !result.IsPermanentFailure)
            {
                deferred = true;
                _logger?.LogDebug("Automatic centering attempt for {ProcessName} (0x{Handle:X}) did not confirm: {Status}; native error {Error} ({Description}) in {ElapsedMs}ms",
                    process, windowHandle.ToInt64(), result.Status, result.NativeError, result.FailureDescription, elapsedMs);
                return result;
            }
            RecordAttempt(result.Success, stopwatch.Elapsed, isManual, process);
            recorded = result;
            var settings = _settingsService.LoadSettings();
            if (result.Success)
            {
                _logger?.LogInformation("{ProcessName} (0x{Handle:X}) centering confirmed (manual={Manual}, elapsedMs={ElapsedMs})",
                    process, windowHandle.ToInt64(), isManual, elapsedMs);
                if (settings.ShowNotifications) _notificationService.ShowCenteringSucceededNotification(process, isManual);
            }
            else
            {
                _logger?.LogWarning("{ProcessName} (0x{Handle:X}) centering failed: {Status}; native error {Error} ({Description}) in {ElapsedMs}ms (manual={Manual})",
                    process, windowHandle.ToInt64(), result.Status, result.NativeError, result.FailureDescription, elapsedMs, isManual);
                if (settings.ShowNotifications) _notificationService.ShowCenteringFailedNotification(process, result);
            }
            return result;
        }

        CenteringOutcome outcome;
        try
        {
            if (!isActive() || !canMove())
            {
                _logger?.LogDebug("Centering canceled before evaluation for 0x{Handle:X} (manual={Manual})",
                    windowHandle.ToInt64(), isManual);
                outcome = new(CenteringStatus.Canceled, false);
            }
            else
            {
                var eligibility = _stateService.EvaluateWindow(windowHandle, isManual);
                if (eligibility != CenteringEligibility.Allowed)
                {
                    if (eligibility == CenteringEligibility.Excluded) RecordExclusionSkip();
                    if (_logger?.IsEnabled(LogLevel.Debug) == true)
                    {
                        var skippedProcess = GetProcessName(windowHandle);
                        var detail = _stateService is WindowStateService stateService
                            ? stateService.DescribeDiagnosticMetadata(windowHandle, isManual, skippedProcess)
                            : $"eligibility={eligibility}";
                        _logger.LogDebug("Centering skipped for {ProcessName} (0x{Handle:X}, manual={Manual}): {Eligibility}; {Detail}",
                            skippedProcess, windowHandle.ToInt64(), isManual, eligibility, detail);
                    }
                    outcome = new(CenteringStatus.Skipped, false);
                }
                else
                {
                    process = GetProcessName(windowHandle);
                    var frame = _boundsService.GetWindowFrameBounds(windowHandle);
                    var monitor = _monitorService.GetMonitorFromWindow(windowHandle);
                    if (frame == null || monitor == null || frame.Value.VisibleBounds.Width <= 0 || frame.Value.VisibleBounds.Height <= 0)
                    {
                        _logger?.LogWarning("Centering geometry unavailable for {ProcessName} (0x{Handle:X}, manual={Manual}): framePresent={FramePresent}, monitorPresent={MonitorPresent}, visibleSize={Width}x{Height}",
                            process, windowHandle.ToInt64(), isManual, frame.HasValue, monitor != null,
                            frame?.VisibleBounds.Width ?? 0, frame?.VisibleBounds.Height ?? 0);
                        outcome = Finish(new(CenteringStatus.Failed, true));
                    }
                    else
                    {
                        var target = frame.Value.GetOuterOrigin(GetCenterPosition(frame.Value.VisibleBounds.Size, monitor.WorkArea));
                        if (_logger?.IsEnabled(LogLevel.Debug) == true)
                        {
                            var detail = _stateService is WindowStateService stateService
                                ? stateService.DescribeDiagnosticMetadata(windowHandle, isManual, process)
                                : "state=Normal";
                            var outer = frame.Value.OuterBounds;
                            var visible = frame.Value.VisibleBounds;
                            var work = monitor.WorkArea;
                            _logger.LogDebug(
                                "Centering target {ProcessName} (0x{Handle:X}, manual={Manual}): {Detail}, outer=({OX},{OY} {OW}x{OH}), visible=({VX},{VY} {VW}x{VH}), monitor=(primary={Primary}, dpi={Dpi:0.##}, workArea={WX},{WY} {WW}x{WH}), targetOuter=({TX},{TY})",
                                process, windowHandle.ToInt64(), isManual, detail,
                                outer.X, outer.Y, outer.Width, outer.Height,
                                visible.X, visible.Y, visible.Width, visible.Height,
                                monitor.IsPrimary, monitor.DpiScaling, work.X, work.Y, work.Width, work.Height,
                                target.X, target.Y);
                        }
                        // Ownership and maximized state can change while Windows answers the responsiveness probe.
                        bool CanStillMove() => canMove() && _stateService.CanCenterWindow(windowHandle, isManual);
                        outcome = Finish(_placement.Place(windowHandle, frame.Value, target, CanStillMove, isActive));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Exception centering window {ProcessName} (0x{Handle:X}, manual={Manual})",
                process, windowHandle.ToInt64(), isManual);
            // Ancillary notification failure cannot reclassify native work.
            outcome = recorded.HasValue ? recorded.Value : Finish(new(CenteringStatus.Failed, true));
        }

        failureDeferred = deferred;
        elapsed = stopwatch.Elapsed;
        processName = process;
        return outcome;
    }

    internal void RecordDeferredFailure(IntPtr windowHandle, string processName, TimeSpan elapsed, CenteringOutcome result)
    {
        if (result.Success || result.Status is CenteringStatus.Canceled or CenteringStatus.Skipped ||
            !result.Attempted || result.IsAccessDenied) return;
        RecordAttempt(false, elapsed, isManual: false, processName);
        _logger?.LogWarning("{ProcessName} (0x{Handle:X}) centering failed after retries: {Status}; native error {Error} ({Description}) in {ElapsedMs}ms (manual=False)",
            processName, windowHandle.ToInt64(), result.Status, result.NativeError, result.FailureDescription, (long)elapsed.TotalMilliseconds);
        try
        {
            if (_settingsService.LoadSettings().ShowNotifications)
                _notificationService.ShowCenteringFailedNotification(processName, result);
        }
        catch (Exception ex) { _logger?.LogError(ex, "Failure notification threw for 0x{Handle:X}", windowHandle.ToInt64()); }
    }

    public Point GetCenterPosition(Size windowSize, Rectangle monitorBounds)
    {
        return WindowGeometry.CalculateCenter(windowSize, monitorBounds);
    }

    public CenteringStatistics GetStats()
    {
        lock (_statsGate)
        {
            var stats = CenteringStatistics.Combine(_history, _stats.ChangesSince(_acknowledged));
            stats.Uptime = Stopwatch.GetElapsedTime(_startTimestamp);
            stats.PersistenceError = PersistenceError();
            return stats;
        }
    }

    private string? PersistenceError()
    {
        var error = Volatile.Read(ref _saveError) ?? _statsStore?.LastError;
        if (_unassignedOperations == 0) return error;
        var noun = _unassignedOperations == 1 ? "operation" : "operations";
        var notice = $"CenterStage could not assign {_unassignedOperations} {noun} to a known reset. Saved history excludes this activity.";
        return error == null ? notice : error + " " + notice;
    }

    public void ObserveSharedStatistics()
    {
        lock (_statsGate)
            if (_statsStore != null && !_disposed)
                _peerChanges ??= new ProfileChangeMonitor(_statsStore.StoragePath, RefreshSharedHistory, _statsStore.ResetPath,
                    () => Volatile.Read(ref _retrySharedRead));
    }

    private void RefreshSharedHistory()
    {
        lock (_persistenceGate)
        {
            var latest = _statsStore!.ReadHistory();
            Volatile.Write(ref _retrySharedRead, latest == null);
            lock (_statsGate)
            {
                if (_disposed) return;
                var changed = false;
                if (latest == null)
                {
                    // A committed reset is authoritative even while cleanup is pending.
                    if (_statsStore.CurrentResetId() is Guid observed && (!_generationKnown || observed != _stats.ResetId))
                    {
                        SwitchGeneration(observed);
                        changed = true;
                    }
                }
                else
                {
                    if (_generationKnown && latest.ResetId != _stats.ResetId && latest.ResetId != _statsStore.CurrentResetId()) return;
                    changed = latest.Revision != _history?.Revision || latest.ResetId != _stats.ResetId || !_generationKnown;
                    SwitchGeneration(latest.ResetId);
                    _history = latest;
                    if (_activityChanged) _statsWriter?.RequestSave();
                }
                var error = PersistenceError();
                if (!changed && error == _lastSharedError) return;
                Volatile.Write(ref _lastSharedError, error);
            }
        }
        NotifyStatisticsChanged();
    }

    private void SwitchGeneration(Guid id, bool explicitReset = false)
    {
        if (explicitReset) _unassignedOperations = 0;
        if (!_generationKnown)
        {
            _generationKnown = true;
            // No primary, backup or marker could identify the original generation. Preserve an
            // anonymous count instead of adding potentially pre-reset activity to a new history.
            if (_activityChanged && id != Guid.Empty && !explicitReset)
                _unassignedOperations += (long)_stats.TotalCenteringAttempts + _stats.SkippedDueToExclusions;
        }
        else if (_stats.ResetId != id) _unassignedOperations = 0;
        if (_stats.ResetId == id) return;
        _stats.Reset();
        _stats.ResetId = id;
        Volatile.Write(ref _saveError, null);
        _history = null;
        _acknowledged = null;
        _activityChanged = false;
    }

    private void PersistActivity()
    {
        bool publish;
        lock (_persistenceGate)
        {
            CenteringStatistics delta, checkpoint;
            string? previousError;
            Guid previousRevision;
            lock (_statsGate)
            {
                if (!_activityChanged) return;
                previousError = PersistenceError();
                delta = _stats.ChangesSince(_acknowledged);
                checkpoint = _stats.CopyCounters();
            }
            CenteringStatistics committed;
            try
            {
                committed = _statsStore!.ApplyChanges(delta, out previousRevision);
                Volatile.Write(ref _saveError, null);
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _saveError, ex.Message);
                throw;
            }
            lock (_statsGate)
            {
                if (_stats.ResetId != checkpoint.ResetId) return;
                publish = committed.ResetId != _stats.ResetId || previousRevision != (_history?.Revision ?? Guid.Empty);
                SwitchGeneration(committed.ResetId);
                _history = committed;
                if (checkpoint.ResetId == committed.ResetId)
                {
                    _acknowledged = checkpoint;
                    _stats.CenteringEvents.RemoveAll(e => e.SessionSequence <= checkpoint.TotalCenteringAttempts);
                    _activityChanged = _stats.TotalCenteringAttempts != checkpoint.TotalCenteringAttempts ||
                        _stats.SkippedDueToExclusions != checkpoint.SkippedDueToExclusions;
                }
                publish |= previousError != PersistenceError();
            }
        }
        if (publish) ScheduleWriterNotification();
    }

    private void ScheduleWriterNotification()
    {
        // Observers may dispose the service. Never invoke them on the worker that disposal drains.
        if (Interlocked.Exchange(ref _writerNotificationQueued, 1) != 0) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Volatile.Write(ref _writerNotificationQueued, 0);
            lock (_statsGate) { if (_disposed) return; }
            NotifyStatisticsChanged();
        });
    }

    public void ResetStats()
    {
        _logger?.LogInformation("Resetting all statistics");

        lock (_persistenceGate)
        {
            lock (_statsGate) ObjectDisposedException.ThrowIf(_disposed, this);
            try
            {
                var id = _statsStore?.ResetHistory() ?? Guid.NewGuid();
                lock (_statsGate) SwitchGeneration(id, explicitReset: true);
            }
            catch (StatisticsResetPendingException ex)
            {
                lock (_statsGate) SwitchGeneration(ex.ResetId, explicitReset: true);
                ScheduleWriterNotification();
                throw;
            }
        }
        NotifyStatisticsChanged();
        _logger?.LogInformation("Statistics reset complete");
    }

    /// <summary>
    /// Event fired whenever statistics change (after each centering operation).
    /// </summary>
    public event EventHandler? StatisticsChanged;

    private void NotifyStatisticsChanged()
    {
        var handlers = StatisticsChanged;
        if (handlers == null) return;
        foreach (EventHandler handler in handlers.GetInvocationList())
        {
            try { handler(this, EventArgs.Empty); }
            catch (Exception ex) { _logger?.LogWarning(ex, "Statistics observer failed"); }
        }
    }

    internal bool RecordAttempt(bool success, TimeSpan responseTime, bool isManual = false, string processName = "")
    {
        lock (_statsGate)
        {
            if (_disposed) return false;
            if (_statsStore?.CurrentResetId() is Guid id) SwitchGeneration(id);
            _activityChanged = true;
            _stats.TotalCenteringAttempts++;
            var timestamp = DateTime.UtcNow;

            if (success)
            {
                _stats.SuccessfulCenterings++;
                _stats.LastCenteringTime = timestamp;

                if (isManual)
                {
                    _stats.ManualCenteredWindows++;
                }
                else
                {
                    _stats.AutoCenteredWindows++;
                }

                // Track per-application statistics
                if (!string.IsNullOrEmpty(processName) && processName != "Unknown")
                {
                    if (_stats.ApplicationCounts.ContainsKey(processName))
                        _stats.ApplicationCounts[processName]++;
                    else
                        _stats.ApplicationCounts[processName] = 1;
                }
            }
            else
            {
                _stats.FailedCenterings++;
            }

            // Update running average response time
            var totalTime = _stats.AverageResponseTime.TotalMilliseconds * (_stats.TotalCenteringAttempts - 1);
            totalTime += responseTime.TotalMilliseconds;
            _stats.AverageResponseTime = TimeSpan.FromMilliseconds(totalTime / _stats.TotalCenteringAttempts);

            // Record centering event for timeline visualization
            var centeringEvent = new Models.CenteringEvent
            {
                Timestamp = timestamp, SessionSequence = _stats.TotalCenteringAttempts,
                ProcessName = processName,
                WasSuccessful = success,
                IsManual = isManual
            };
            _stats.CenteringEvents.Add(centeringEvent);

            if (_stats.CenteringEvents.Count > 50000 || DateTime.UtcNow - _lastPrune >= TimeSpan.FromHours(1))
            {
                _stats.PruneOldEvents();
                _lastPrune = DateTime.UtcNow;
            }
            _statsWriter?.RequestSave();
        }
        NotifyStatisticsChanged();

        return success;
    }

    private void RecordExclusionSkip()
    {
        lock (_statsGate)
        {
            if (_disposed) return;
            if (_statsStore?.CurrentResetId() is Guid id) SwitchGeneration(id);
            _activityChanged = true;
            _stats.SkippedDueToExclusions++;
            _statsWriter?.RequestSave();
        }
        NotifyStatisticsChanged();
    }

    private static string GetProcessName(IntPtr window)
    {
        var name = NativeMethods.GetProcessName(window);
        return string.IsNullOrEmpty(name) ? "Unknown" : name.ToLowerInvariant();
    }

    public void Dispose()
    {
        lock (_persistenceGate)
        lock (_statsGate)
        {
            if (_disposed) return;
            _disposed = true;
            _peerChanges?.Dispose();
            if (_activityChanged) _statsWriter?.RequestSave();
        }
        if (_statsWriter != null)
        {
            _statsWriter.ErrorChanged -= ScheduleWriterNotification;
            _statsWriter.Dispose();
        }
        GC.SuppressFinalize(this);
    }
}
