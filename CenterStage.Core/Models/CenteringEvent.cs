using System;

namespace CenterStage.Core.Models;

/// <summary>
/// Represents a single window centering event with timestamp and metadata.
/// Used for timeline visualization and historical analysis.
/// </summary>
public class CenteringEvent
{
    /// <summary>
    /// Timestamp when the centering operation occurred (UTC).
    /// </summary>
    public DateTime Timestamp { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    internal int SessionSequence { get; set; }

    /// <summary>Legacy timestamps without a suffix follow this model's UTC storage contract.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public DateTime UtcTimestamp => Timestamp.Kind == DateTimeKind.Unspecified
        ? DateTime.SpecifyKind(Timestamp, DateTimeKind.Utc) : Timestamp.ToUniversalTime();

    /// <summary>
    /// Name of the process that was centered (e.g., "chrome.exe").
    /// </summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>
    /// Whether the centering operation was successful.
    /// </summary>
    public bool WasSuccessful { get; set; }

    /// <summary>
    /// Whether this was a manual centering operation (hotkey) or automatic (new window detection).
    /// True = manual (hotkey), False = automatic.
    /// </summary>
    public bool IsManual { get; set; }

    internal CenteringEvent Clone() => (CenteringEvent)MemberwiseClone();
}
