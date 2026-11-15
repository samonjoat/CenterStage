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
    private readonly object _gate = new();
    private readonly ILogger<SettingsService>? _logger;
    private readonly IStartupManager? _startupManager;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        MaxDepth = 32,
        Converters = { new TimeSpanJsonConverter() }
    };
    private readonly ConcurrentQueue<AppSettings> _notifications = new();
    private AppSettings? _current;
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
    public string? LastError { get { lock (_gate) return _lastError; } }
    public event Action<AppSettings>? OnSettingsChanged;

    public AppSettings LoadSettings()
    {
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

    private AppSettings Commit(Func<AppSettings, AppSettings> change, bool force = false)
    {
        AppSettings result;
        lock (_gate)
        {
            _current ??= LoadInitialSettings();
            try
            {
                var candidate = change(_current.Clone());
                Validate(candidate);
                var json = JsonSerializer.Serialize(candidate, _jsonOptions);
                if (System.Text.Encoding.UTF8.GetByteCount(json) > 1024 * 1024)
                    throw new ArgumentException("Settings exceed the 1 MiB storage limit.");
                if (!force && json == JsonSerializer.Serialize(_current, _jsonOptions))
                    return _current.Clone();

                // Startup failures do not replace settings; a failed file commit compensates startup changes.
                var startupBefore = _startupManager?.IsStartupEnabled();
                var startupChanged = startupBefore.HasValue && candidate.StartWithWindows != _current.StartWithWindows &&
                    candidate.StartWithWindows != startupBefore.Value;
                if (startupChanged && !_startupManager!.SetStartupEnabled(candidate.StartWithWindows))
                    throw new InvalidOperationException("Could not change launch-at-startup. Your previous settings were retained.");

                try { AtomicJsonFile.Write(SettingsPath, json, _preserveBackup); }
                catch (Exception ex)
                {
                    if (startupChanged && !_startupManager!.SetStartupEnabled(startupBefore!.Value))
                        throw new InvalidOperationException("Settings were not saved and launch-at-startup could not be restored.", ex);
                    throw;
                }

                _preserveBackup = false;
                _current = candidate.Clone();
                _lastError = null;
                result = _current.Clone();
                // Queue inside the state lock to preserve commit order.
                _notifications.Enqueue(_current.Clone());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                _lastError = ex.Message;
                _logger?.LogError(ex, "Settings update failed; the last committed snapshot is unchanged");
                throw;
            }
        }
        PublishNotifications();
        return result;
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
        var hadFailure = false;
        foreach (var path in new[] { SettingsPath, SettingsPath + ".bak" })
        {
            if (!File.Exists(path)) continue;
            try
            {
                if (new FileInfo(path).Length > 1024 * 1024)
                    throw new InvalidDataException("Settings file exceeds the 1 MiB limit.");
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), _jsonOptions)
                    ?? throw new JsonException("Settings cannot be null.");
                Validate(settings);
                _preserveBackup = path != SettingsPath;
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                hadFailure = true;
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
        if (_startupManager != null) settings.StartWithWindows = _startupManager.IsStartupEnabled();
        return settings;
    }

    private static void Validate(AppSettings settings)
    {
        var errors = settings.Validate();
        if (errors.Count > 0)
            throw new ArgumentException("Invalid settings: " + string.Join("; ", errors), nameof(settings));
    }

    public AppSettings GetDefaultSettings() => new();
    public void ResetToDefaults() => SaveSettings(GetDefaultSettings());
    public void Dispose() { }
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
