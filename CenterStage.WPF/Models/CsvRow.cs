namespace CenterStage.WPF.Models;

internal static class CsvRow
{
    public static string Format(params string[] values) => string.Join(",", values.Select(Cell));
    private static string Cell(string value)
    {
        // Executable/display names are untrusted text, including when opened in a spreadsheet.
        var first = value.TrimStart().FirstOrDefault();
        if (first is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠' ||
            (value.Length > 0 && value[0] is '\t' or '\r' or '\n')) value = "\t" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
