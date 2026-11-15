using CenterStage.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace CenterStage.Core.Services;

/// <summary>Publishes committed theme state without holding a lock across external work.</summary>
public sealed class ThemeService : IThemeService, IDisposable
{
    private readonly ISettingsService _settings;
    private readonly Func<bool> _probe;
    private readonly TimeProvider _clock;
    private readonly ILogger<ThemeService>? _logger;
    private readonly object _gate = new();
    private readonly ITimer _debounce;
    private readonly bool _systemEvents;
    private ThemeMode _mode;
    private bool _dark;
    private bool _disposed;
    private long _refreshVersion;
    private long _lastSystemSignal;
    private bool _systemRefreshPending;
    private int _notificationPending;
    private int _publishing;
    private static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(300);

    public ThemeService(ISettingsService settingsService, Func<bool>? systemThemeProbe = null,
        bool subscribeToSystemEvents = true, ILogger<ThemeService>? logger = null)
        : this(settingsService, systemThemeProbe ?? DetectWindowsDarkMode, subscribeToSystemEvents, TimeProvider.System, logger) { }

    internal ThemeService(ISettingsService settings, Func<bool> probe, bool systemEvents,
        TimeProvider clock, ILogger<ThemeService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(clock);
        _settings = settings; _probe = probe; _systemEvents = systemEvents; _clock = clock; _logger = logger;
        _debounce = clock.CreateTimer(_ => DebounceElapsed(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        try
        {
            _settings.OnSettingsChanged += SettingsChanged;
            if (_systemEvents) SystemEvents.UserPreferenceChanged += PreferenceChanged;
            Refresh();
        }
        catch { Dispose(); throw; }
    }

    public ThemeMode CurrentMode { get { lock (_gate) return _mode; } }
    public bool IsDarkMode { get { lock (_gate) return _dark; } }
    public event EventHandler? ThemeChanged;

    public void ApplyTheme(ThemeMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        lock (_gate) ObjectDisposedException.ThrowIf(_disposed, this);
        // Settings owns serialization/persistence. Its notifications and all probes run outside our state lock.
        _settings.UpdateSettings(settings => settings.Theme = mode);
        Refresh();
    }

    public void UpdateFromSystemTheme() => Refresh();

    private void SettingsChanged(AppSettings _) => Refresh();

    private void Refresh(long? expectedSignalVersion = null)
    {
        long version;
        bool previousDark;
        lock (_gate)
        {
            if (_disposed || (expectedSignalVersion.HasValue && expectedSignalVersion.Value != _refreshVersion)) return;
            version = ++_refreshVersion;
            previousDark = _dark;
        }
        var mode = _settings.LoadSettings().Theme;
        var dark = mode == ThemeMode.Dark;
        if (mode == ThemeMode.System)
        {
            try { dark = _probe(); }
            catch (Exception ex)
            {
                dark = previousDark;
                _logger?.LogWarning(ex, "Could not read the system theme; retaining the current appearance");
            }
        }
        lock (_gate)
        {
            if (_disposed || version != _refreshVersion) return;
            if (_mode == mode && _dark == dark) return;
            _mode = mode; _dark = dark;
            Interlocked.Exchange(ref _notificationPending, 1);
        }
        Publish();
    }

    private void Publish()
    {
        if (Interlocked.CompareExchange(ref _publishing, 1, 0) != 0) return;
        while (true)
        {
            try
            {
                while (Interlocked.Exchange(ref _notificationPending, 0) != 0 && !Volatile.Read(ref _disposed))
                {
                    var handlers = ThemeChanged;
                    if (handlers == null) continue;
                    foreach (EventHandler handler in handlers.GetInvocationList())
                    {
                        if (Volatile.Read(ref _disposed)) break;
                        try { handler(this, EventArgs.Empty); }
                        catch (Exception ex) { _logger?.LogWarning(ex, "Theme observer failed after a committed change"); }
                    }
                }
            }
            finally { Volatile.Write(ref _publishing, 0); }
            if (Volatile.Read(ref _notificationPending) == 0 || Interlocked.CompareExchange(ref _publishing, 1, 0) != 0) return;
        }
    }

    private void PreferenceChanged(object? sender, UserPreferenceChangedEventArgs e) => NotifySystemPreferenceChanged(e.Category);

    internal void NotifySystemPreferenceChanged(UserPreferenceCategory category)
    {
        if (category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color)) return;
        lock (_gate)
        {
            if (_disposed) return;
            ++_refreshVersion; // Invalidate a probe started before this newer system signal.
            _lastSystemSignal = _clock.GetTimestamp();
            _systemRefreshPending = true;
            _debounce.Change(DebounceDelay, Timeout.InfiniteTimeSpan);
        }
    }

    private void DebounceElapsed()
    {
        long signalVersion;
        lock (_gate)
        {
            if (_disposed || !_systemRefreshPending) return;
            var remaining = DebounceDelay - _clock.GetElapsedTime(_lastSystemSignal, _clock.GetTimestamp());
            if (remaining > TimeSpan.Zero)
            {
                _debounce.Change(remaining, Timeout.InfiniteTimeSpan);
                return;
            }
            _systemRefreshPending = false;
            signalVersion = _refreshVersion;
        }
        try { Refresh(signalVersion); }
        catch (Exception ex) { _logger?.LogWarning(ex, "Could not refresh the system theme"); }
    }

    private static bool DetectWindowsDarkMode()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            ++_refreshVersion;
            _systemRefreshPending = false;
        }
        _settings.OnSettingsChanged -= SettingsChanged;
        if (_systemEvents) SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        _debounce.Dispose();
    }
}
