namespace CenterStage.WPF.Models;

/// <summary>
/// Represents the time period for timeline data visualization.
/// </summary>
public enum TimePeriod
{
    /// <summary>
    /// Show data for today (24 hourly intervals).
    /// </summary>
    Today,

    /// <summary>
    /// Show data for the last 7 days (7 daily intervals).
    /// </summary>
    Week,

    /// <summary>
    /// Show data for the last 30 days (30 daily intervals).
    /// </summary>
    Month
}
