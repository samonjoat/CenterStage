using System.Collections.Concurrent;
using System.Threading.Channels;
using CenterStage.Core.Settings;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Monitoring;

/// <summary>Owns bounded candidate lifetimes, native-signal wakeups, and complete reconciliation scans.</summary>
public sealed class WindowMonitor : IWindowMonitor
{
    private readonly object _gate = new();
    private readonly IWindowSnapshotSource _source;
    private readonly IWindowLifecycleSignals _signals;
    private readonly Func<AppSettings> _settings;
    private readonly TimeSpan _idleInterval;
    private readonly TimeProvider _clock;
    private readonly ILogger<WindowMonitor>? _logger;
    private readonly HashSet<Session> _sessions = new();
    private Session? _current;
    private long _nextSession;
    private string? _detectionError;
    private bool _disposed;
    [ThreadStatic] private static Session? _executingSession;

    public WindowMonitor(IWindowSnapshotSource source, IWindowLifecycleSignals signals,
        ISettingsService settings, ILogger<WindowMonitor>? logger = null)
        : this(source, signals, settings.LoadSettings, TimeSpan.FromMilliseconds(500), TimeProvider.System, logger) { }

    internal WindowMonitor(IWindowSnapshotSource source, IWindowLifecycleSignals signals,
        Func<AppSettings> settings, TimeSpan idleInterval, TimeProvider? clock = null, ILogger<WindowMonitor>? logger = null)
    {
        if (idleInterval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(idleInterval));
        _source = source; _signals = signals; _settings = settings; _idleInterval = idleInterval;
        _clock = clock ?? TimeProvider.System; _logger = logger;
        _signals.Received += SignalReceived;
    }

    public bool IsMonitoring { get { lock (_gate) return _current != null; } }
    public string? DetectionError => Volatile.Read(ref _detectionError);
    public event Action? DetectionStateChanged;
    public event EventHandler<List<IntPtr>>? NewWindowsDetected;

    public void StartMonitoring()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_current != null) return;
            var session = new Session(++_nextSession, _settings(), _clock.GetTimestamp(),
                _logger != null ? message => { if (_logger.IsEnabled(LogLevel.Debug)) _logger.LogDebug("{Message}", message); } : null);
            _current = session;
            _sessions.Add(session);
            try
            {
                try { _signals.Start(); SetError(null); }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Window signals unavailable; automatic movement is paused");
                    SetError("Window lifecycle signals are unavailable.");
                }
                var baseline = _source.Capture();
                var queued = session.Drain();
                lock (session.Gate)
                {
                    if (baseline.Success)
                    {
                        session.Tracker.Initialize(baseline, Now(session), queued
                            .Where(item => item.Signal.Kind == WindowSignalKind.Created)
                            .Select(item => item.Signal.Handle).ToHashSet());
                        session.Initialized = true;
                        _logger?.LogInformation("Window monitoring started (session={Session}, baselineWindows={Count}, signalsActive={SignalsActive})",
                            session.Id, baseline.Windows.Count, _signals.IsActive);
                    }
                    else
                    {
                        SetError("Could not establish a complete window baseline.");
                        _logger?.LogWarning("Window monitoring started without complete baseline (session={Session}, signalsActive={SignalsActive})",
                            session.Id, _signals.IsActive);
                    }
                    foreach (var item in queued) session.Tracker.Signal(item.Signal);
                    if (!_signals.IsActive) session.Tracker.SuppressPending();
                }
                session.ClearFastFlags(queued.LastOrDefault()?.Sequence ?? 0);
                session.Worker = Task.Run(() => RunAsync(session));
            }
            catch
            {
                _current = null;
                _sessions.Remove(session);
                session.Cancellation.Cancel();
                _signals.Stop();
                session.Dispose();
                throw;
            }
        }
    }

    public void StopMonitoring()
    {
        lock (_gate)
        {
            var session = _current;
            _current = null;
            if (session != null)
                _logger?.LogInformation("Window monitoring stopped (session={Session})", session.Id);
            session?.Cancellation.Cancel();
            _signals.Stop();
        }
    }

    public void WaitForIdle()
    {
        Task[] workers;
        lock (_gate) workers = _sessions.Where(session => session != _current && session != _executingSession)
            .Select(session => session.Worker).ToArray();
        Task.WhenAll(workers).GetAwaiter().GetResult();
    }

    public CenteringReservation? TryReserve(IntPtr window)
    {
        var session = Volatile.Read(ref _current);
        if (!Available(session, window)) return null;
        var observed = _source.Observe(window);
        lock (session!.Gate)
        {
            if (!Available(session, window)) return null;
            session.Settings = _settings();
            return session.Tracker.Reserve(observed, session.Id, Now(session));
        }
    }

    public bool IsReservationCurrent(CenteringReservation reservation)
    {
        var session = Volatile.Read(ref _current);
        if (session?.Id != reservation.Session || !Available(session, reservation.Identity.Handle)) return false;
        var observed = _source.Observe(reservation.Identity.Handle);
        lock (session.Gate)
        {
            session.Settings = _settings();
            return Available(session, reservation.Identity.Handle) &&
                session.Tracker.IsCurrent(reservation, observed, Now(session));
        }
    }

    public bool IsReservationActive(CenteringReservation reservation)
    {
        var session = Volatile.Read(ref _current);
        if (session?.Id != reservation.Session || !Available(session, reservation.Identity.Handle)) return false;
        var observed = _source.Observe(reservation.Identity.Handle);
        lock (session.Gate)
            return Available(session, reservation.Identity.Handle) && session.Tracker.IsReserved(reservation) &&
                observed?.Identity == reservation.Identity && observed.Eligible && !observed.SuppressAutomatic && !observed.IsMoving;
    }

    public void Complete(CenteringReservation reservation, bool success, bool attempted) =>
        CompleteAttempt(reservation, success, attempted, retryable: true);

    public AutomaticCompletionOutcome CompleteAttempt(CenteringReservation reservation, bool success, bool attempted, bool retryable)
    {
        var session = Volatile.Read(ref _current);
        if (session?.Id != reservation.Session) return AutomaticCompletionOutcome.Completed;
        lock (session.Gate)
        {
            if (session.Moved.ContainsKey(reservation.Identity.Handle))
                session.Tracker.Signal(new(reservation.Identity.Handle, WindowSignalKind.MoveStarted));
            return session.Tracker.Complete(reservation, success, attempted, Now(session), retryable);
        }
    }

    private bool Available(Session? session, IntPtr window) => session != null && session == Volatile.Read(ref _current) &&
        !session.Cancellation.IsCancellationRequested && _signals.IsActive && Volatile.Read(ref session.Reconciled) != 0 &&
        Volatile.Read(ref session.Overflow) == 0 &&
        !session.Moved.ContainsKey(window) && !session.Invalidated.ContainsKey(window);

    private void SignalReceived(WindowSignal signal) => Volatile.Read(ref _current)?.Enqueue(signal);
    public void SuppressAutomatic(WindowIdentity identity) =>
        Volatile.Read(ref _current)?.Enqueue(new(identity.Handle, WindowSignalKind.MoveStarted, identity.ThreadId));
    private long Now(Session session) => (long)_clock.GetElapsedTime(session.StartTimestamp, _clock.GetTimestamp()).TotalMilliseconds;

    private async Task RunAsync(Session session)
    {
        try
        {
            while (!session.Cancellation.IsCancellationRequested)
            {
                var settings = _settings();
                bool pending;
                lock (session.Gate) pending = session.Tracker.HasPending;
                var probe = pending ? Math.Min(Interlocked.Increment(ref session.ProbeCount) - 1, 8) : 0;
                if (!pending) Interlocked.Exchange(ref session.ProbeCount, 0);
                var delay = pending ? TimeSpan.FromMilliseconds(Math.Min(settings.PatientDetectionMaxPollMs,
                    settings.PatientDetectionInitialPollMs * (1 << probe))) : _idleInterval;
                await session.Wake.WaitAsync(delay, session.Cancellation.Token).ConfigureAwait(false);
                if (session.Cancellation.IsCancellationRequested) break;
                var previousExecution = _executingSession;
                _executingSession = session;
                try
                {
                    // No reservation may cross a reconciliation that has not proved a complete snapshot.
                    Volatile.Write(ref session.Reconciled, 0);
                    var queued = session.Drain();
                    var overflow = Interlocked.Exchange(ref session.Overflow, 0) != 0;
                    var healthy = _signals.IsActive;
                    if (!healthy) SetSessionError(session, "Window lifecycle signals are unavailable.");
                    var captureCutoff = session.Sequence;
                    // Consume safety events even if obtaining the subsequent snapshot throws.
                    lock (session.Gate)
                    {
                        foreach (var item in queued) session.Tracker.Signal(item.Signal);
                        if (overflow || !healthy) session.Tracker.SuppressPending();
                    }
                    WindowScan scan;
                    try { scan = _source.Capture(); }
                    catch
                    {
                        if (overflow) Interlocked.Exchange(ref session.Overflow, 1);
                        throw;
                    }
                    List<IntPtr> candidates;
                    lock (session.Gate)
                    {
                        session.Settings = settings;
                        if (!session.Initialized && scan.Success)
                        {
                            session.Tracker.Initialize(scan, Now(session), new HashSet<IntPtr>());
                            session.Initialized = true;
                            candidates = new();
                        }
                        else candidates = session.Tracker.Observe(scan, Now(session), suppressNew: overflow || !healthy);
                    }
                    if (!scan.Success)
                    {
                        if (overflow) Interlocked.Exchange(ref session.Overflow, 1);
                        SetSessionError(session, "Window reconciliation failed.");
                        continue;
                    }
                    if (healthy) SetSessionError(session, null);
                    if (overflow) _logger?.LogWarning("Window-event queue overflow; affected automatic candidates were suppressed");
                    session.ClearFastFlags(overflow || !healthy ? captureCutoff : queued.LastOrDefault()?.Sequence ?? 0);
                    Volatile.Write(ref session.Reconciled, 1);
                    if (session != Volatile.Read(ref _current) || session.Cancellation.IsCancellationRequested ||
                        !healthy || candidates.Count == 0) continue;
                    var handlers = NewWindowsDetected;
                    if (handlers == null) continue;
                    foreach (EventHandler<List<IntPtr>> handler in handlers.GetInvocationList())
                    {
                        if (session.Cancellation.IsCancellationRequested) break;
                        try { handler(this, new List<IntPtr>(candidates)); }
                        catch (Exception ex) { _logger?.LogError(ex, "Window monitor observer failed"); }
                    }
                }
                catch (Exception ex) { _logger?.LogError(ex, "Window reconciliation failed"); SetSessionError(session, "Window reconciliation failed."); }
                finally { _executingSession = previousExecution; }
            }
        }
        catch (OperationCanceledException) when (session.Cancellation.IsCancellationRequested) { }
        finally
        {
            lock (_gate)
            {
                _sessions.Remove(session);
                if (_current == session) _current = null;
            }
            session.Dispose();
        }
    }

    private void SetError(string? error)
    {
        if (Interlocked.Exchange(ref _detectionError, error) == error) return;
        var handlers = DetectionStateChanged;
        if (handlers == null) return;
        foreach (Action handler in handlers.GetInvocationList())
            try { handler(); } catch (Exception ex) { _logger?.LogError(ex, "Detection status observer failed"); }
    }

    private void SetSessionError(Session session, string? error)
    {
        if (session == Volatile.Read(ref _current) && !session.Cancellation.IsCancellationRequested) SetError(error);
    }

    public void Dispose()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; }
        StopMonitoring();
        WaitForIdle();
        _signals.Received -= SignalReceived;
    }

    private sealed record QueuedSignal(long Sequence, WindowSignal Signal);
    private sealed class Session : IDisposable
    {
        public Session(long id, AppSettings settings, long timestamp, Action<string>? trace = null)
        {
            Id = id; Settings = settings; StartTimestamp = timestamp;
            Tracker = new(process => WindowWatchOptions.FromSettings(Settings, process), trace);
        }
        public long Id { get; }
        public long StartTimestamp { get; }
        public object Gate { get; } = new();
        public AppSettings Settings;
        public WindowCandidateTracker Tracker { get; }
        public CancellationTokenSource Cancellation { get; } = new();
        public SemaphoreSlim Wake { get; } = new(0, 1);
        public ConcurrentDictionary<IntPtr, long> Moved { get; } = new();
        public ConcurrentDictionary<IntPtr, long> Invalidated { get; } = new();
        public Task Worker { get; set; } = Task.CompletedTask;
        private readonly Channel<QueuedSignal> _queue = Channel.CreateBounded<QueuedSignal>(
            new BoundedChannelOptions(1024) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
        private long _sequence;
        public int Overflow;
        public int Reconciled;
        public int ProbeCount;
        public bool Initialized;
        public long Sequence => Volatile.Read(ref _sequence);

        public void Enqueue(WindowSignal signal)
        {
            if (Cancellation.IsCancellationRequested) return;
            var sequence = Interlocked.Increment(ref _sequence);
            if (signal.Kind == WindowSignalKind.Created) Interlocked.Exchange(ref ProbeCount, 0);
            if (signal.Kind == WindowSignalKind.MoveStarted) Mark(Moved, signal.Handle, sequence);
            if (signal.Kind is WindowSignalKind.Created or WindowSignalKind.Destroyed) Mark(Invalidated, signal.Handle, sequence);
            if (!_queue.Writer.TryWrite(new(sequence, signal))) Interlocked.Exchange(ref Overflow, 1);
            try { Wake.Release(); } catch (SemaphoreFullException) { } catch (ObjectDisposedException) { }
        }
        public List<QueuedSignal> Drain()
        {
            var result = new List<QueuedSignal>();
            while (result.Count < 1024 && _queue.Reader.TryRead(out var signal)) result.Add(signal);
            return result;
        }
        private void Mark(ConcurrentDictionary<IntPtr, long> values, IntPtr window, long sequence)
        {
            if (values.Count < 4096 || values.ContainsKey(window)) values[window] = sequence;
            else Interlocked.Exchange(ref Overflow, 1);
        }
        public void ClearFastFlags(long cutoff)
        {
            ClearThrough(Moved, cutoff);
            ClearThrough(Invalidated, cutoff);
        }
        private static void ClearThrough(ConcurrentDictionary<IntPtr, long> values, long cutoff)
        {
            foreach (var item in values)
                if (item.Value <= cutoff) ((ICollection<KeyValuePair<IntPtr, long>>)values).Remove(item);
        }
        public void Dispose() { _queue.Writer.TryComplete(); Cancellation.Dispose(); Wake.Dispose(); }
    }
}
