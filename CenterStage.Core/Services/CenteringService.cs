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
            _stats = _statsStore.LoadStats();
            _statsWriter = new CoalescingStatsWriter(_statsStore.SaveStats);
            _statsWriter.ErrorChanged += NotifyStatisticsChanged;

            _logger?.LogInformation("Loaded persisted statistics: {Total} total attempts, {Success} successful, {Events} events",
                _stats.TotalCenteringAttempts, _stats.SuccessfulCenterings, _stats.CenteringEvents.Count);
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
    {
        ArgumentNullException.ThrowIfNull(canMove);
        ArgumentNullException.ThrowIfNull(isActive);
        var stopwatch = Stopwatch.StartNew();
        var processName = "Unknown";
        CenteringOutcome? recorded = null;
        CenteringOutcome Finish(CenteringOutcome result)
        {
            if (result.Status is CenteringStatus.Canceled or CenteringStatus.Skipped) return result;
            RecordAttempt(result.Success, stopwatch.Elapsed, isManual, processName);
            recorded = result;
            var settings = _settingsService.LoadSettings();
            if (result.Success)
            {
                _logger?.LogInformation("{ProcessName} centering confirmed (manual={Manual})", processName, isManual);
                if (settings.ShowNotifications) _notificationService.ShowCenteringSucceededNotification(processName, isManual);
            }
            else
            {
                _logger?.LogWarning("Centering failed for {Handle}: {Status}; native error {Error}",
                    windowHandle, result.Status, result.NativeError);
                if (settings.ShowNotifications) _notificationService.ShowCenteringFailedNotification(processName,
                    result.NativeError == 0 ? result.Status.ToString() : $"Win32 Error: {result.NativeError}");
            }
            return result;
        }

        try
        {
            if (!isActive() || !canMove()) return new(CenteringStatus.Canceled, false);
            var eligibility = _stateService.EvaluateWindow(windowHandle, isManual);
            if (eligibility != CenteringEligibility.Allowed)
            {
                if (eligibility == CenteringEligibility.Excluded) RecordExclusionSkip();
                return new(CenteringStatus.Skipped, false);
            }
            processName = GetProcessName(windowHandle);
            var frame = _boundsService.GetWindowFrameBounds(windowHandle);
            var monitor = _monitorService.GetMonitorFromWindow(windowHandle);
            if (frame == null || monitor == null || frame.Value.VisibleBounds.Width <= 0 || frame.Value.VisibleBounds.Height <= 0)
                return Finish(new(CenteringStatus.Failed, true));
            var target = frame.Value.GetOuterOrigin(GetCenterPosition(frame.Value.VisibleBounds.Size, monitor.WorkArea));
            // Ownership and maximized state can change while Windows answers the responsiveness probe.
            bool CanStillMove() => canMove() && _stateService.CanCenterWindow(windowHandle, isManual);
            return Finish(_placement.Place(windowHandle, frame.Value, target, CanStillMove, isActive));
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Exception centering window {Handle}", windowHandle);
            if (recorded.HasValue) return recorded.Value; // Ancillary notification failure cannot reclassify native work.
            return Finish(new(CenteringStatus.Failed, true));
        }
    }

    public Point GetCenterPosition(Size windowSize, Rectangle monitorBounds)
    {
        return WindowGeometry.CalculateCenter(windowSize, monitorBounds);
    }

    public CenteringStatistics GetStats()
    {
        lock (_statsGate)
        {
            var stats = _stats.Clone();
            stats.Uptime = Stopwatch.GetElapsedTime(_startTimestamp);
            stats.PersistenceError = _statsWriter?.LastError ?? _statsStore?.LastError;
            return stats;
        }
    }

    public void ResetStats()
    {
        _logger?.LogInformation("Resetting all statistics");

        Task saved;
        lock (_statsGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _stats.Reset();
            saved = _statsWriter?.Enqueue(_stats, waitForSave: true) ?? Task.CompletedTask;
        }
        NotifyStatisticsChanged();
        // A successful reset response means this revision (or a newer post-reset snapshot) reached disk.
        saved.GetAwaiter().GetResult();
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
                Timestamp = timestamp,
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
            _statsWriter?.Enqueue(_stats);
        }
        NotifyStatisticsChanged();

        return success;
    }

    private void RecordExclusionSkip()
    {
        lock (_statsGate)
        {
            if (_disposed) return;
            _stats.SkippedDueToExclusions++;
            _statsWriter?.Enqueue(_stats);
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
        lock (_statsGate)
        {
            if (_disposed) return;
            _disposed = true;
            _statsWriter?.Enqueue(_stats);
        }
        if (_statsWriter != null)
        {
            _statsWriter.ErrorChanged -= NotifyStatisticsChanged;
            _statsWriter.Dispose();
        }
        GC.SuppressFinalize(this);
    }
}
