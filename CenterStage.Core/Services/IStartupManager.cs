namespace CenterStage.Core.Services;

/// <summary>
/// Service for managing Windows startup integration.
/// </summary>
public interface IStartupManager
{
    StartupRepair? GetRepair() => null;

    Action ApplyChange(bool enabled, StartupRepair? approved)
    {
        var previous = IsStartupEnabled();
        if (!SetStartupEnabled(enabled)) throw new InvalidOperationException("Could not change launch at sign-in.");
        return () =>
        {
            if (!SetStartupEnabled(previous)) throw new InvalidOperationException("Could not restore launch at sign-in.");
        };
    }

    /// <summary>
    /// Checks if the application is currently set to start with Windows.
    /// </summary>
    /// <returns>True if startup is enabled, false otherwise</returns>
    bool IsStartupEnabled();

    /// <summary>
    /// Enables or disables startup with Windows.
    /// </summary>
    /// <param name="enabled">True to enable startup, false to disable</param>
    /// <returns>True if operation succeeded, false otherwise</returns>
    bool SetStartupEnabled(bool enabled);

    /// <summary>
    /// Gets the registry path used for startup registration.
    /// </summary>
    string RegistryPath { get; }
}
public sealed record StartupRepair(string CurrentPath, string? RunCommand, string? ShortcutTarget);
