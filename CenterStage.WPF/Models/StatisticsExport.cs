using System.Text;
using CenterStage.WPF.ViewModels;

namespace CenterStage.WPF.Models;

internal static class StatisticsExport
{
    internal static string Format(StatisticsViewModel? report)
    {
        var csv = new StringBuilder();
        csv.AppendLine(CsvRow.Format("Metric", "Value"));
        csv.AppendLine(CsvRow.Format("Windows Centered", (report?.WindowsCentered ?? 0).ToString()));
        csv.AppendLine(CsvRow.Format("Manual Centerings", (report?.ManualCenterings ?? 0).ToString()));
        csv.AppendLine(CsvRow.Format("Success Rate", report?.SuccessRate ?? "0%"));
        csv.AppendLine(CsvRow.Format("Average Time", report?.AverageTime ?? "0ms"));
        csv.AppendLine(CsvRow.Format("Automatic Centerings", (report?.AutomaticCenterings ?? 0).ToString()));
        csv.AppendLine(CsvRow.Format("Failed Centerings", (report?.FailedCenterings ?? 0).ToString()));
        csv.AppendLine(CsvRow.Format("Centering Attempts", (report?.CenteringAttempts ?? 0).ToString()));
        csv.AppendLine(CsvRow.Format("Skipped Due to Exclusions", (report?.SkippedDueToExclusions ?? 0).ToString()));
        if (report?.LastCenteringUtc is { } last)
            csv.AppendLine(CsvRow.Format("Last Centering (UTC)", last.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
        // Storage errors can contain private paths. Export the warning, not the exception text.
        if (!string.IsNullOrWhiteSpace(report?.PersistenceError))
            csv.AppendLine(CsvRow.Format("Warning", "Saved history may be incomplete."));
        csv.AppendLine();
        csv.AppendLine(CsvRow.Format("Top Applications"));
        csv.AppendLine(CsvRow.Format("App Name", "Count"));
        if (report != null)
        {
            foreach (var app in report.TopApplications)
                csv.AppendLine(CsvRow.Format(app.AppName, app.Count.ToString()));
        }
        return csv.ToString();
    }
}
