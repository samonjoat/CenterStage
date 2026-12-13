using System;

namespace CenterStage.WPF.Models;

/// <summary>
/// Represents a single data point in the activity timeline chart.
/// Contains the aggregated count and calculated display properties.
/// </summary>
public class TimelineDataPoint : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    internal void UpdateFrom(TimelineDataPoint point)
    {
        if (Count == point.Count && BarHeight == point.BarHeight && Label == point.Label && TooltipText == point.TooltipText) return;
        Count = point.Count;
        BarHeight = point.BarHeight;
        Label = point.Label;
        TooltipText = point.TooltipText;
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(null));
    }

    /// <summary>
    /// The time this data point represents.
    /// </summary>
    public DateTime Time { get; set; }

    /// <summary>
    /// Number of centering events in this time bucket.
    /// </summary>
    public int Count { get; set; }

    /// <summary>
    /// Display label for this data point (e.g., "12 PM", "Monday", "Jan 15").
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Calculated bar height for visual display (proportional to max count).
    /// Formula: (Count / MaxCount) * 150
    /// </summary>
    public double BarHeight { get; set; }

    // Map the aggregation scale to the available height, including when a notice is visible.
    public System.Windows.GridLength FilledSpace => new(BarHeight, System.Windows.GridUnitType.Star);
    public System.Windows.GridLength EmptySpace => new(150 - BarHeight, System.Windows.GridUnitType.Star);
    public string Readout => TooltipText.Replace("\n", " · ", StringComparison.Ordinal);

    /// <summary>
    /// Formatted tooltip text to display on hover.
    /// Format: "{Label}\n{Count} centerings"
    /// </summary>
    public string TooltipText { get; set; } = string.Empty;
}
