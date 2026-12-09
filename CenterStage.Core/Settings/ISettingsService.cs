namespace CenterStage.Core.Settings;

/// <summary>
/// Service for loading and saving application settings.
/// </summary>
public interface ISettingsService : IDisposable
{
    Services.StartupRepair? GetStartupRepair() => null;
    void RepairStartup(Services.StartupRepair repair) => throw new NotSupportedException();

    /// <summary>
    /// Returns a copy of the authoritative settings snapshot, loading storage once on first use.
    /// </summary>
    /// <returns>Application settings</returns>
    AppSettings LoadSettings();

    /// <summary>Updates fields against the latest snapshot and persists them as one serialized operation.</summary>
    AppSettings UpdateSettings(Action<AppSettings> update);

    /// <summary>The most recent load/save failure, cleared after a successful save.</summary>
    string? LastError { get; }

    /// <summary>
    /// Saves settings to storage.
    /// </summary>
    /// <param name="settings">Settings to save</param>
    void SaveSettings(AppSettings settings);

    /// <summary>
    /// Gets the default application settings.
    /// </summary>
    /// <returns>Default settings</returns>
    AppSettings GetDefaultSettings();

    /// <summary>
    /// Resets settings to defaults and saves them.
    /// </summary>
    void ResetToDefaults();

    /// <summary>
    /// Gets the path where settings are stored.
    /// </summary>
    string SettingsPath { get; }

    /// <summary>
    /// Event raised when settings are changed.
    /// </summary>
    event Action<AppSettings>? OnSettingsChanged;
}
