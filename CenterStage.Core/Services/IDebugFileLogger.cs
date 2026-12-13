namespace CenterStage.Core.Services;

public enum DebugLogClearStatus { Cleared, Inactive, Failed, Changed }
public sealed record DebugLogTarget(string Path, int Generation);
public sealed record DebugLogClearResult(DebugLogClearStatus Status, string? Path = null, string? Error = null);

/// <summary>
/// Service for debug file logging with toggle functionality.
/// </summary>
public interface IDebugFileLogger
{
    /// <summary>
    /// Whether debug file logging is currently enabled.
    /// </summary>
    bool IsEnabled { get; }

    /// <summary>Entries dropped when the bounded writer cannot accept more work.</summary>
    long DroppedMessageCount { get; }

    /// <summary>Most recent file-system error, if any.</summary>
    string? LastError { get; }

    /// <summary>
    /// Enables a bounded diagnostic session in %APPDATA%\CenterStage\debug_*.log.
    /// </summary>
    /// <returns>Path to the log file, or null if failed to enable</returns>
    string? EnableDebugLogging();

    /// <summary>
    /// Disables debug logging to file.
    /// </summary>
    void DisableDebugLogging();

    /// <summary>
    /// Gets the current debug log file path if logging is enabled.
    /// </summary>
    /// <returns>Path to log file, or null if logging is disabled</returns>
    string? GetCurrentLogFilePath();

    /// <summary>
    /// Clears the current debug log file.
    /// </summary>
    DebugLogClearResult ClearLogFile(DebugLogTarget? expected = null);
    DebugLogTarget? CurrentTarget { get; }
}
