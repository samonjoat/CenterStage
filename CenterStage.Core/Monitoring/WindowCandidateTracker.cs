using CenterStage.Core.Settings;

namespace CenterStage.Core.Monitoring;

internal sealed record WindowWatchOptions(int WatchMs = 5000, int StableMs = 100,
    int CooldownMs = 300, int RetryDelayMs = 150, int MaxAttempts = 3,
    int MinWidth = 200, int MinHeight = 150, bool Enabled = true)
{
    public static WindowWatchOptions FromSettings(AppSettings settings, string processName = "")
    {
        var rule = settings.FindRule(processName);
        return new(
        WatchMs: settings.PatientDetectionMaxWatchMs, StableMs: settings.AutoCenterSensitivity switch
        {
            SensitivityLevel.Aggressive => 40,
            SensitivityLevel.Permissive => 250,
            _ => 100
        }, CooldownMs: rule?.CooldownMsAfterCreate ?? (settings.AutoCenterSensitivity switch
        { SensitivityLevel.Aggressive => 150, SensitivityLevel.Permissive => 500, _ => 300 }),
        MinWidth: rule?.MinWidth ?? (settings.AutoCenterSensitivity == SensitivityLevel.Aggressive ? 120 : 200),
        MinHeight: rule?.MinHeight ?? (settings.AutoCenterSensitivity == SensitivityLevel.Aggressive ? 80 : 150),
        Enabled: rule?.IsEnabled != false && !settings.ExcludedApplications.Any(name =>
            ApplicationName.Normalize(name) == ApplicationName.Normalize(processName)));
    }
}

/// <summary>Tracks complete window lifetimes; eligibility loss alone never creates a new lifetime.</summary>
internal sealed class WindowCandidateTracker(Func<string, WindowWatchOptions> options)
{
    private readonly Dictionary<IntPtr, Entry> _windows = new();
    private readonly Dictionary<IntPtr, WindowIdentity> _userMoved = new();
    private long _epoch;
    public bool HasPending => _windows.Values.Any(entry => entry.Phase is Phase.Waiting or Phase.Ready or Phase.Reserved);

    public void Initialize(WindowScan scan, long now, IReadOnlySet<IntPtr> createdDuringBaseline)
    {
        if (!scan.Success) throw new InvalidOperationException("Cannot establish a baseline from an incomplete scan.");
        foreach (var window in scan.Windows)
        {
            var entry = new Entry(window, now, options(window.ProcessName));
            if (!createdDuringBaseline.Contains(window.Identity.Handle)) entry.Phase = Phase.Baseline;
            _windows[window.Identity.Handle] = entry;
        }
    }

    public void Signal(WindowSignal signal)
    {
        if (signal.Kind == WindowSignalKind.Destroyed)
        {
            _windows.Remove(signal.Handle);
            _userMoved.Remove(signal.Handle);
        }
        else if (signal.Kind == WindowSignalKind.MoveStarted)
        {
            _windows.TryGetValue(signal.Handle, out var entry);
            var thread = signal.ThreadId != 0 ? signal.ThreadId : entry?.Last.Identity.ThreadId ?? 0;
            _userMoved[signal.Handle] = new(signal.Handle,
                entry != null && entry.Last.Identity.ThreadId == thread ? entry.Last.Identity.ProcessId : 0, thread);
            if (entry != null) entry.Phase = Phase.Suppressed;
        }
        // Show/hide do not reset lifetime. Duplicate CREATE on a known HWND is not a new birth.
    }

    public void SuppressPending()
    {
        foreach (var entry in _windows.Values)
            if (entry.Phase is Phase.Waiting or Phase.Ready or Phase.Reserved) entry.Phase = Phase.Suppressed;
    }

    public List<IntPtr> Observe(WindowScan scan, long now, bool suppressNew = false)
    {
        if (!scan.Success) return new();
        var present = scan.Windows.Select(window => window.Identity.Handle).ToHashSet();
        foreach (var missing in _windows.Keys.Where(handle => !present.Contains(handle)).ToArray())
            _windows.Remove(missing);
        foreach (var missing in _userMoved.Keys.Where(handle => !present.Contains(handle)).ToArray())
            _userMoved.Remove(missing);

        var ready = new List<IntPtr>();
        foreach (var observed in scan.Windows)
        {
            var window = observed;
            var handle = window.Identity.Handle;
            if (!_windows.TryGetValue(handle, out var entry) || IsNewIdentity(entry.Last.Identity, window.Identity))
            {
                entry = new Entry(window, now, options(window.ProcessName));
                if (suppressNew) entry.Phase = Phase.Suppressed;
                _windows[handle] = entry;
            }
            if (_userMoved.TryGetValue(handle, out var owner) &&
                ((owner.ProcessId != 0 && window.Identity.ProcessId != 0 && owner.ProcessId != window.Identity.ProcessId) ||
                 (owner.ThreadId != 0 && window.Identity.ThreadId != 0 && owner.ThreadId != window.Identity.ThreadId)))
                _userMoved.Remove(handle);
            if (window.Identity.ProcessId == 0 && entry.Last.Identity.ProcessId != 0)
                window = window with { Identity = entry.Last.Identity };
            entry.Options = options(window.ProcessName);
            if (_userMoved.ContainsKey(handle) || window.IsMoving || window.SuppressAutomatic || !entry.Options.Enabled)
                entry.Phase = Phase.Suppressed;
            if (entry.Phase is Phase.Baseline or Phase.Centered or Phase.Suppressed or Phase.Expired)
            {
                entry.Last = window;
                continue;
            }
            if (now - entry.Born >= entry.Options.WatchMs) { entry.Phase = Phase.Expired; continue; }
            if (entry.Phase == Phase.Reserved) continue;
            if (!Usable(window, entry.Options))
            {
                entry.StableSince = now;
                entry.Phase = Phase.Waiting;
            }
            else
            {
                if (!entry.Last.Eligible || entry.Last.Bounds != window.Bounds) entry.StableSince = now;
                if (now - entry.Born >= entry.Options.CooldownMs && now - entry.StableSince >= entry.Options.StableMs &&
                    now >= entry.NextAttempt)
                {
                    entry.Phase = Phase.Ready;
                    ready.Add(handle);
                }
                else entry.Phase = Phase.Waiting;
            }
            entry.Last = window;
        }
        return ready;
    }

    public CenteringReservation? Reserve(WindowObservation? window, long session, long now)
    {
        if (window == null || !_windows.TryGetValue(window.Identity.Handle, out var entry) || entry.Phase != Phase.Ready)
            return null;
        if (!CheckCurrent(entry, window, now)) return null;
        entry.Phase = Phase.Reserved;
        entry.Epoch = ++_epoch;
        return new(session, entry.Epoch, window.Identity);
    }

    public bool IsCurrent(CenteringReservation reservation, WindowObservation? window, long now)
    {
        return _windows.TryGetValue(reservation.Identity.Handle, out var entry) &&
            entry.Phase == Phase.Reserved && entry.Epoch == reservation.Epoch && window != null && window.Identity == reservation.Identity &&
            CheckCurrent(entry, window, now);
    }

    public bool IsReserved(CenteringReservation reservation) =>
        _windows.TryGetValue(reservation.Identity.Handle, out var entry) && entry.Phase == Phase.Reserved &&
        entry.Epoch == reservation.Epoch && entry.Last.Identity == reservation.Identity;

    public void Complete(CenteringReservation reservation, bool success, bool attempted, long now)
    {
        if (!_windows.TryGetValue(reservation.Identity.Handle, out var entry) || entry.Phase != Phase.Reserved ||
            entry.Epoch != reservation.Epoch || entry.Last.Identity != reservation.Identity) return;
        if (success) { entry.Phase = Phase.Centered; return; }
        if (attempted) entry.Attempts++;
        entry.Phase = entry.Attempts >= entry.Options.MaxAttempts ? Phase.Expired : Phase.Waiting;
        entry.NextAttempt = now + entry.Options.RetryDelayMs;
        entry.StableSince = now;
    }

    private bool CheckCurrent(Entry entry, WindowObservation window, long now)
    {
        entry.Options = options(window.ProcessName);
        if (entry.Last.Identity != window.Identity || _userMoved.ContainsKey(window.Identity.Handle) ||
            window.IsMoving || window.SuppressAutomatic || !entry.Options.Enabled)
        { entry.Phase = Phase.Suppressed; return false; }
        if (now - entry.Born >= entry.Options.WatchMs) { entry.Phase = Phase.Expired; return false; }
        if (!Usable(window, entry.Options) || entry.Last.Bounds != window.Bounds ||
            now - entry.Born < entry.Options.CooldownMs || now - entry.StableSince < entry.Options.StableMs)
        {
            entry.Phase = Phase.Waiting;
            entry.StableSince = now;
            entry.Last = window;
            return false;
        }
        return true;
    }

    private static bool Usable(WindowObservation window, WindowWatchOptions policy) => window.Eligible &&
        window.Bounds.Width >= policy.MinWidth && window.Bounds.Height >= policy.MinHeight;
    private static bool IsNewIdentity(WindowIdentity old, WindowIdentity current) =>
        old.ProcessId != 0 && current.ProcessId != 0 && (old.ProcessId != current.ProcessId ||
        (old.ThreadId != 0 && current.ThreadId != 0 && old.ThreadId != current.ThreadId));

    private enum Phase { Baseline, Waiting, Ready, Reserved, Centered, Suppressed, Expired }
    private sealed class Entry(WindowObservation window, long now, WindowWatchOptions policy)
    {
        public WindowObservation Last = window;
        public readonly long Born = now;
        public long StableSince = now;
        public long NextAttempt;
        public long Epoch;
        public int Attempts;
        public Phase Phase = Phase.Waiting;
        public WindowWatchOptions Options = policy;
    }
}
