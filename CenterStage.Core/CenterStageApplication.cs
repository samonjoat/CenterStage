using CenterStage.Core.DependencyInjection;
using CenterStage.Core.Hooks;
using CenterStage.Core.Hotkeys;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Native;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core;

/// <summary>Coordinates activity; the composition root owns service disposal.</summary>
public sealed class CenterStageApplication : IDisposable
{
    private readonly object _lifecycleGate = new();
    private readonly object _workGate = new();
    private readonly IKeyboardHook _keyboardHook;
    private readonly IHotkeyDetector _hotkeyDetector;
    private readonly ICenteringService _centering;
    private readonly ISettingsService _settings;
    private readonly IApplicationExclusionService _exclusions;
    private readonly IWindowMonitor _monitor;
    private readonly ILogger<CenterStageApplication> _logger;
    private readonly Func<IntPtr> _foreground;
    private readonly Func<IntPtr, ManualWindowTarget?> _captureManual;
    private readonly TimeProvider _clock;
    private readonly ManualCenteringQueue _manualQueue;
    private readonly TaskCompletionSource _operationsDrained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _lastManualWork = Task.CompletedTask;
    private int _enabledEpoch;
    private (bool Enabled, string Key, int Count, TimeSpan Timeout)? _appliedShortcut;
    private bool _enabled;
    private long _manualDropped, _unreportedManualDrops;
    private IServiceProvider? _ownedProvider;
    private bool _running;
    private bool _stopping;
    private bool _disposed;
    private int _generation;
    private int _automaticGeneration;
    private bool _autoEnabled;
    private int _activeOperations;
    private TaskCompletionSource? _stopped;
    [ThreadStatic] private static Dictionary<CenterStageApplication, int>? _threadDepths;

    public CenterStageApplication(IServiceProvider services)
        : this((services ?? throw new ArgumentNullException(nameof(services))).GetRequiredService<IKeyboardHook>(),
            services.GetRequiredService<IHotkeyDetector>(), services.GetRequiredService<ICenteringService>(),
            services.GetRequiredService<ISettingsService>(), services.GetRequiredService<IApplicationExclusionService>(),
            services.GetRequiredService<IWindowMonitor>(), services.GetRequiredService<ILogger<CenterStageApplication>>()) { }

    internal CenterStageApplication(IKeyboardHook keyboard, IHotkeyDetector hotkeys, ICenteringService centering,
        ISettingsService settings, IApplicationExclusionService exclusions, IWindowMonitor monitor,
        ILogger<CenterStageApplication> logger, Func<IntPtr>? foreground = null,
        Func<IntPtr, ManualWindowTarget?>? captureManual = null, TimeProvider? clock = null)
    {
        _keyboardHook = keyboard;
        _hotkeyDetector = hotkeys;
        _centering = centering;
        _settings = settings;
        _exclusions = exclusions;
        _monitor = monitor;
        _logger = logger;
        _foreground = foreground ?? NativeMethods.GetForegroundWindow;
        _captureManual = captureManual ?? CaptureManual;
        _clock = clock ?? TimeProvider.System;
        _manualQueue = new ManualCenteringQueue(ExecuteManual, ex => _logger.LogError(ex, "Manual work queue failed"));
        _settings.OnSettingsChanged += SettingsChanged;
        _monitor.NewWindowsDetected += NewWindowsDetected;
    }

    public bool IsRunning { get { lock (_workGate) return _running; } }
    public CenteringStatistics GetStats() => _centering.GetStats();
    internal Task ManualIdle { get { lock (_workGate) return _lastManualWork; } }
    internal long ManualRequestsDropped => Interlocked.Read(ref _manualDropped);
    internal Task DisposalCompletion { get; private set; } = Task.CompletedTask;

    public static CenterStageApplication Create()
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddConsole().SetMinimumLevel(LogLevel.Information));
        services.AddCenterStageServices();
        services.AddSingleton<CenterStageApplication>();
        var provider = services.BuildServiceProvider();
        return FromOwnedProvider(provider);
    }

    internal static CenterStageApplication FromOwnedProvider(IServiceProvider provider)
    {
        try
        {
            var application = provider.GetRequiredService<CenterStageApplication>();
            application._ownedProvider = provider;
            return application;
        }
        catch { (provider as IDisposable)?.Dispose(); throw; }
    }

    public bool Start()
    {
        lock (_lifecycleGate)
        {
            lock (_workGate)
            {
                if (_disposed || _running || _stopping) return false;
            }
            try
            {
                _keyboardHook.KeyboardEvent += _hotkeyDetector.ProcessKeyEvent;
                _hotkeyDetector.HotkeyDetected += HotkeyDetected;
                if (!_keyboardHook.InstallHook())
                {
                    UnsubscribeInput();
                    return false;
                }
                lock (_workGate) { _running = true; _generation++; }
                _appliedShortcut = null;
                ApplySettings(_settings.LoadSettings());
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Application startup failed");
                UnsubscribeInput();
                if (!IsRunning)
                {
                    _monitor.StopMonitoring();
                    _keyboardHook.UninstallHook();
                }
            }
        }
        Stop();
        return false;
    }

    public void Stop()
    {
        TaskCompletionSource completion;
        var initiating = false;
        Exception? failure = null;
        lock (_lifecycleGate)
        {
            lock (_workGate)
            {
                if (!_running && !_stopping) return;
                if (_stopping) completion = _stopped!;
                else
                {
                    _running = false;
                    _stopping = true;
                    _generation++;
                    completion = _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    initiating = true;
                }
            }
            if (initiating)
            {
                UnsubscribeInput();
                try { _monitor.StopMonitoring(); }
                catch (Exception ex) { failure = ex; }
                try { _keyboardHook.UninstallHook(); }
                catch (Exception ex) { failure ??= ex; }
            }
        }

        var ownDepth = _threadDepths?.GetValueOrDefault(this) ?? 0;
        if (!initiating)
        {
            if (ownDepth == 0) completion.Task.GetAwaiter().GetResult();
            return;
        }
        try
        {
            try { _monitor.WaitForIdle(); }
            catch (Exception ex) { failure ??= ex; }
            _manualQueue.WaitFor(ManualIdle);
            lock (_workGate)
                while (_activeOperations > ownDepth) Monitor.Wait(_workGate);
        }
        finally
        {
            lock (_lifecycleGate) { lock (_workGate) _stopping = false; }
            completion.TrySetResult();
        }
        _logger.LogInformation("CenterStage application stopped");
        if (failure != null) throw new InvalidOperationException("Application shutdown reported a failure.", failure);
    }

    private void UnsubscribeInput()
    {
        _keyboardHook.KeyboardEvent -= _hotkeyDetector.ProcessKeyEvent;
        _hotkeyDetector.HotkeyDetected -= HotkeyDetected;
    }

    private void SettingsChanged(AppSettings _)
    {
        lock (_lifecycleGate)
        {
            lock (_workGate) { if (_disposed || !_running || _stopping) return; }
            var settings = _settings.LoadSettings();
            ApplySettings(settings);
            _logger.LogInformation(
                "Settings updated: enabled={Enabled}, autoCenter={AutoCenter}, sensitivity={Sensitivity}, shortcut={Key}x{Count} ({TimeoutMs}ms), exclusions={Exclusions}, rules={Rules}, notifications={Notifications}",
                settings.IsEnabled, settings.IsEnabled && settings.AutoCenterNewWindows, settings.AutoCenterSensitivity,
                settings.Hotkey, settings.HotkeyPressCount, (long)settings.HotkeyTimeout.TotalMilliseconds,
                settings.ExcludedApplications.Count, settings.PerAppRules.Count, settings.ShowNotifications);
        }
    }

    private void ApplySettings(AppSettings settings)
    {
        var automatic = settings.IsEnabled && settings.AutoCenterNewWindows;
        lock (_workGate)
        {
            if (_enabled != settings.IsEnabled) { _enabled = settings.IsEnabled; _enabledEpoch++; }
            if (_autoEnabled != automatic) { _autoEnabled = automatic; _automaticGeneration++; }
        }
        var shortcut = (settings.IsEnabled, settings.Hotkey, settings.HotkeyPressCount, settings.HotkeyTimeout);
        if (_appliedShortcut != shortcut)
        {
            _hotkeyDetector.Configure(settings.Hotkey, settings.HotkeyPressCount, settings.HotkeyTimeout);
            _appliedShortcut = shortcut;
        }
        _exclusions.SetExclusions(settings.GetExcludedApplications());
        if (automatic) _monitor.StartMonitoring();
        else _monitor.StopMonitoring();
    }

    private bool BeginOperation(out int generation)
    {
        lock (_workGate)
        {
            generation = _generation;
            if (!_running || _stopping || _disposed) return false;
            _activeOperations++;
        }
        _threadDepths ??= new();
        _threadDepths[this] = _threadDepths.GetValueOrDefault(this) + 1;
        return true;
    }

    private void EndOperation()
    {
        var depth = _threadDepths![this] - 1;
        if (depth == 0) _threadDepths.Remove(this);
        else _threadDepths[this] = depth;
        lock (_workGate)
        {
            _activeOperations--; Monitor.PulseAll(_workGate);
            if (_disposed && _activeOperations == 0) _operationsDrained.TrySetResult();
        }
    }

    private void HotkeyDetected()
    {
        int generation, enabledEpoch;
        lock (_workGate)
        {
            if (!_running || _stopping || _disposed || !_enabled) return;
            generation = _generation; enabledEpoch = _enabledEpoch;
        }
        var window = _foreground(); // Capture before any asynchronous dispatch.
        if (window == IntPtr.Zero) return;
        var target = _captureManual(window);
        if (target == null) return;
        lock (_workGate)
        {
            if (!IsCurrentManual(generation, enabledEpoch)) return;
            var request = new ManualCenteringRequest(target.Value, generation, enabledEpoch, _clock.GetTimestamp(),
                new(TaskCreationOptions.RunContinuationsAsynchronously));
            if (!_manualQueue.TryWrite(request))
            {
                Interlocked.Increment(ref _manualDropped); Interlocked.Increment(ref _unreportedManualDrops);
                return;
            }
            _lastManualWork = request.Done.Task;
            _monitor.SuppressAutomatic(target.Value.Identity); // Nonblocking metadata invalidation before work can start.
        }
    }

    private void ExecuteManual(ManualCenteringRequest request)
    {
        if (!BeginOperation(out var generation)) return;
        try
        {
            var ageMs = (long)_clock.GetElapsedTime(request.Timestamp, _clock.GetTimestamp()).TotalMilliseconds;
            if (generation != request.Generation || !IsCurrentManual(request.Generation, request.EnabledEpoch) ||
                ageMs > 2000)
            {
                _logger.LogDebug("Discarded a stale manual centering request (0x{Handle:X}, ageMs={AgeMs})",
                    request.Target.Identity.Handle.ToInt64(), ageMs);
                return;
            }
            var dropped = Interlocked.Exchange(ref _unreportedManualDrops, 0);
            if (dropped != 0) _logger.LogWarning("Manual centering queue was full; {Count} requests were rejected", dropped);
            _logger.LogInformation("Manual centering shortcut recognized");
            var result = _centering.CenterWindowGuarded(request.Target.Identity.Handle, true,
                () => IsCurrentManual(request.Generation, request.EnabledEpoch) && ManualTargetIsCurrent(request.Target),
                () => IsCurrentManual(request.Generation, request.EnabledEpoch));
            if (result.Status == CenteringStatus.Canceled)
                _logger.LogDebug("Manual centering canceled because its target or lifetime changed (0x{Handle:X})",
                    request.Target.Identity.Handle.ToInt64());
            else if (result.Status == CenteringStatus.Skipped)
                _logger.LogDebug("Manual centering skipped (0x{Handle:X})", request.Target.Identity.Handle.ToInt64());
        }
        catch (Exception ex) { _logger.LogError(ex, "Manual centering failed"); }
        finally { EndOperation(); }
    }

    private bool IsCurrentManual(int generation, int enabledEpoch)
    {
        lock (_workGate) return _running && !_disposed && _enabled && generation == _generation && enabledEpoch == _enabledEpoch;
    }
    private bool ManualTargetIsCurrent(ManualWindowTarget target) => _captureManual(target.Identity.Handle) == target;
    private static ManualWindowTarget? CaptureManual(IntPtr window)
    {
        var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
        var bounds = NativeMethods.GetOuterBounds(window);
        return process == 0 || thread == 0 || bounds == null || bounds.Value.Width <= 0 || bounds.Value.Height <= 0
            ? null : new(new(window, process, thread), bounds.Value);
    }

    private void NewWindowsDetected(object? sender, List<IntPtr> windows)
    {
        if (!BeginOperation(out var generation)) return;
        int automaticGeneration;
        lock (_workGate) automaticGeneration = _automaticGeneration;
        try
        {
            foreach (var window in windows)
            {
                var settings = _settings.LoadSettings();
                if (!IsCurrentAutomatic(generation, automaticGeneration) || !settings.IsEnabled || !settings.AutoCenterNewWindows) break;
                var reservation = _monitor.TryReserve(window);
                if (reservation == null)
                {
                    _logger.LogDebug("Automatic candidate 0x{Handle:X} could not be reserved (unstable, moved, or ineligible)", window.ToInt64());
                    continue;
                }
                var outcome = new CenteringOutcome(CenteringStatus.Canceled, false);
                var deferred = false;
                var elapsed = TimeSpan.Zero;
                var processName = "Unknown";
                try
                {
                    if (_centering is CenteringService service)
                    {
                        outcome = service.CenterWindowGuarded(window, false,
                            () => IsCurrentAutomatic(generation, automaticGeneration) && _monitor.IsReservationCurrent(reservation.Value),
                            () => IsCurrentAutomatic(generation, automaticGeneration) && _monitor.IsReservationActive(reservation.Value),
                            deferTransientFailure: true, out deferred, out elapsed, out processName);
                    }
                    else
                    {
                        outcome = _centering.CenterWindowGuarded(window, false,
                            () => IsCurrentAutomatic(generation, automaticGeneration) && _monitor.IsReservationCurrent(reservation.Value),
                            () => IsCurrentAutomatic(generation, automaticGeneration) && _monitor.IsReservationActive(reservation.Value));
                    }
                }
                catch (Exception ex) { _logger.LogError(ex, "Automatic centering failed"); }
                finally
                {
                    var completion = _monitor.CompleteAttempt(reservation.Value, outcome.Success, outcome.Attempted, !outcome.IsPermanentFailure);
                    if (deferred && completion == AutomaticCompletionOutcome.Exhausted && _centering is CenteringService svc)
                        svc.RecordDeferredFailure(window, processName, elapsed, outcome);
                }
            }
        }
        finally { EndOperation(); }
    }

    private bool IsCurrentAutomatic(int generation, int automaticGeneration)
    {
        lock (_workGate) return _running && !_disposed && _generation == generation && _autoEnabled &&
            _automaticGeneration == automaticGeneration;
    }

    public void Dispose()
    {
        lock (_lifecycleGate)
        {
            lock (_workGate)
            {
                if (_disposed) return;
                _disposed = true;
            }
        }
        try { Stop(); }
        finally
        {
            try { _manualQueue.Dispose(); }
            finally
            {
                _settings.OnSettingsChanged -= SettingsChanged;
                _monitor.NewWindowsDetected -= NewWindowsDetected;
                var owned = _ownedProvider;
                _ownedProvider = null;
                if ((_threadDepths?.GetValueOrDefault(this) ?? 0) != 0)
                    DisposalCompletion = _operationsDrained.Task.ContinueWith(_ => (owned as IDisposable)?.Dispose(), TaskScheduler.Default);
                else (owned as IDisposable)?.Dispose();
            }
        }
    }
}
