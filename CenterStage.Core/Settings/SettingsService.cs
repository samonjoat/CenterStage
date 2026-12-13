using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.Json;
using CenterStage.Core.Services;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Settings;

/// <summary>Owns settings state. Readers receive copies; field updates are serialized and persisted before publication.</summary>
public sealed class SettingsService : ISettingsService
{
    private const int MaximumBytes = 1024 * 1024;
    private readonly object _gate = new();
    private readonly ILogger<SettingsService>? _logger;
    private readonly IStartupManager? _startupManager;
    private readonly JsonSerializerOptions _jsonOptions = CreateJsonOptions(new TimeSpanJsonConverter());
    internal static JsonSerializerOptions CreateJsonOptions(params System.Text.Json.Serialization.JsonConverter[] converters)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true, MaxDepth = 32
        };
        foreach (var converter in converters) options.Converters.Add(converter);
        return options;
    }
    private readonly ConcurrentQueue<AppSettings> _notifications = new();
    private volatile AppSettings? _current;
    private ProfileChangeMonitor? _peerChanges;
    private StartupRepair? _startupRepair;
    private bool _retryUnavailableSettings;
    private bool _preserveBackup;
    private int _publishing;
    private string? _lastError;

    public SettingsService(string? settingsPath = null, ILogger<SettingsService>? logger = null,
        IStartupManager? startupManager = null)
        : this(settingsPath, logger, startupManager, settingsPath == null
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) : string.Empty) { }

    internal SettingsService(string? settingsPath, ILogger<SettingsService>? logger,
        IStartupManager? startupManager, string applicationDataRoot)
    {
        SettingsPath = Path.GetFullPath(settingsPath ?? ApplicationDataPaths.GetSettingsPath(applicationDataRoot));
        _logger = logger;
        _startupManager = startupManager;
    }

    public string SettingsPath { get; }
    public string? LastError => Volatile.Read(ref _lastError);
    public event Action<AppSettings>? OnSettingsChanged;

    public AppSettings LoadSettings()
    {
        // Published snapshots are immutable. Readers never wait behind a peer save.
        if (_current is { } cached) return cached.Clone();
        lock (_gate)
        {
            _current ??= LoadInitialSettings();
            return _current.Clone();
        }
    }

    public AppSettings UpdateSettings(Action<AppSettings> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return Commit(current => { update(current); return current; });
    }

    /// <summary>Intentionally replaces all fields. Interactive callers should use UpdateSettings.</summary>
    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Validate(settings);
        Commit(_ => settings.Clone(), force: true);
    }

    public StartupRepair? GetStartupRepair() => Volatile.Read(ref _startupRepair);
    public void RepairStartup(StartupRepair repair) =>
        Commit(s => { s.StartWithWindows = true; return s; }, force: true, repair: repair);

    private AppSettings Commit(Func<AppSettings, AppSettings> change, bool force = false, StartupRepair? repair = null)
    {
        try { return CommitLocked(change, force, repair); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Volatile.Write(ref _lastError, ex.Message);
            _logger?.LogError(ex, "Settings update failed; the last committed snapshot is unchanged");
            throw;
        }
        finally { PublishNotifications(); }
    }

    private AppSettings CommitLocked(Func<AppSettings, AppSettings> change, bool force, StartupRepair? repair)
    {
        var interactive = System.Windows.Application.Current?.Dispatcher.CheckAccess() == true ||
            SynchronizationContext.Current is System.Windows.Forms.WindowsFormsSynchronizationContext;
        using var transaction = ProfileTransaction.Acquire(SettingsPath, interactive ? 0u : 3000u);
        if (!Monitor.TryEnter(_gate, interactive ? 0 : Timeout.Infinite))
            throw new IOException("CenterStage is refreshing preferences. Try again.");
        try
        {
            _current ??= LoadInitialSettings();
            ImportPeerRevision();
            var candidate = change(_current.Clone());
            Validate(candidate);
            var json = JsonSerializer.Serialize(candidate, _jsonOptions);
            if (!force && json == JsonSerializer.Serialize(_current, _jsonOptions)) return _current.Clone();
            candidate.Revision = Guid.NewGuid();
            json = JsonSerializer.Serialize(candidate, _jsonOptions);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaximumBytes)
                throw new ArgumentException("Settings exceed the 1 MiB storage limit.");

            // Startup failures do not replace settings; a failed file commit compensates startup changes.
            Action? restoreStartup = null;
            if (_startupManager != null && (repair != null || candidate.StartWithWindows != _current.StartWithWindows))
            {
                try { restoreStartup = _startupManager.ApplyChange(candidate.StartWithWindows, repair); }
                finally { Volatile.Write(ref _startupRepair, _startupManager.GetRepair()); }
            }

            try { AtomicJsonFile.Write(SettingsPath, json, _preserveBackup); }
            catch
            {
                if (restoreStartup != null)
                {
                    try { restoreStartup(); }
                    finally { Volatile.Write(ref _startupRepair, _startupManager?.GetRepair()); }
                }
                throw;
            }

            _preserveBackup = false;
            _current = candidate.Clone();
            _lastError = null;
            // Queue inside the state lock to preserve commit order.
            _notifications.Enqueue(_current.Clone());
            return _current.Clone();
        }
        finally { Monitor.Exit(_gate); }
    }

    public void ObserveSharedSettings()
    {
        lock (_gate) _peerChanges ??= new ProfileChangeMonitor(SettingsPath, RefreshFromPeer);
    }

    internal void RefreshFromPeer()
    {
        lock (_gate)
        {
            _current ??= LoadInitialSettings();
            ImportPeerRevision();
        }
        PublishNotifications();
    }

    private void ImportPeerRevision()
    {
        if (_retryUnavailableSettings)
        {
            var recovered = LoadInitialSettings();
            if (_retryUnavailableSettings) throw new IOException("Preferences are still unavailable. " + _lastError);
            _current = recovered;
            _notifications.Enqueue(recovered.Clone());
            return;
        }
        try
        {
            using var stream = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > MaximumBytes) return;
            var latest = JsonSerializer.Deserialize<AppSettings>(stream, _jsonOptions);
            if (latest == null || latest.Revision == Guid.Empty || latest.Revision == _current!.Revision) return;
            NormalizeLegacySettings(latest);
            Validate(latest);
            ReadStartupState(latest);
            _current = latest;
            _preserveBackup = false;
            _notifications.Enqueue(latest.Clone());
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException or ArgumentException)
        { /* Missing, manually edited or damaged files cannot displace the last valid in-memory state. */ }
    }

    private void PublishNotifications()
    {
        if (Interlocked.CompareExchange(ref _publishing, 1, 0) != 0) return;
        while (true)
        {
            try
            {
                while (_notifications.TryDequeue(out var snapshot))
                {
                    var handlers = OnSettingsChanged;
                    if (handlers == null) continue;
                    foreach (Action<AppSettings> handler in handlers.GetInvocationList())
                    {
                        try { handler(snapshot.Clone()); }
                        catch (Exception ex) { _logger?.LogError(ex, "Settings observer failed after a successful save"); }
                    }
                }
            }
            finally { Volatile.Write(ref _publishing, 0); }
            if (_notifications.IsEmpty || Interlocked.CompareExchange(ref _publishing, 1, 0) != 0) return;
        }
    }

    private AppSettings LoadInitialSettings()
    {
        AppSettings? settings = null;
        _retryUnavailableSettings = false;
        _lastError = null;
        var hadFailure = false;
        foreach (var path in new[] { SettingsPath, SettingsPath + ".bak" })
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length > MaximumBytes)
                    throw new JsonException("Settings file exceeds the 1 MiB limit.");
                settings = JsonSerializer.Deserialize<AppSettings>(stream, _jsonOptions)
                    ?? throw new JsonException("Settings cannot be null.");
                NormalizeLegacySettings(settings);
                Validate(settings);
                _preserveBackup = path != SettingsPath;
                break;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { continue; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                hadFailure = true;
                if (ex is IOException or UnauthorizedAccessException) _retryUnavailableSettings = true;
                settings = null;
                _lastError = "Settings could not be read: " + ex.Message;
                _logger?.LogWarning(ex, "Could not read settings at {Path}", path);
            }
        }

        if (settings == null)
        {
            settings = GetDefaultSettings();
            if (hadFailure)
            {
                settings.IsEnabled = false;
                settings.AutoCenterNewWindows = false;
            }
        }
        ReadStartupState(settings);
        return settings;
    }

    private void ReadStartupState(AppSettings settings)
    {
        if (_startupManager == null) return;
        settings.StartWithWindows = _startupManager.IsStartupEnabled();
        Volatile.Write(ref _startupRepair, _startupManager.GetRepair());
    }

    private static void NormalizeLegacySettings(AppSettings settings)
    {
        if (settings.HotkeyPressCount is 4 or 5)
            settings.HotkeyPressCount = 3;
    }

    private static void Validate(AppSettings settings)
    {
        var errors = settings.Validate();
        if (errors.Count > 0)
            throw new ArgumentException("Invalid settings: " + string.Join("; ", errors), nameof(settings));
    }

    public AppSettings GetDefaultSettings() => new();
    public void ResetToDefaults() => SaveSettings(GetDefaultSettings());
    public void Dispose() { lock (_gate) _peerChanges?.Dispose(); }
}

public sealed class TimeSpanJsonConverter : System.Text.Json.Serialization.JsonConverter<TimeSpan>
{
    public override TimeSpan Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var number) && double.IsFinite(number))
            return FromMilliseconds(number);
        if (reader.TokenType != JsonTokenType.String) throw new JsonException("Expected a duration or milliseconds.");
        var text = reader.GetString();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number))
            return FromMilliseconds(number);
        if (TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var duration)) return duration;
        throw new JsonException("Invalid duration.");
    }

    public override void Write(Utf8JsonWriter writer, TimeSpan value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("c", CultureInfo.InvariantCulture));

    private static TimeSpan FromMilliseconds(double number)
    {
        try { return TimeSpan.FromMilliseconds(number); }
        catch (OverflowException ex) { throw new JsonException("Duration is out of range.", ex); }
    }
}
