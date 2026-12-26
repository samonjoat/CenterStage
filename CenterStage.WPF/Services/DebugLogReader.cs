using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;

namespace CenterStage.WPF.Services;

internal sealed record DebugLogSnapshot(string Text, int Entries, int VisibleEntries, int Lines, bool Truncated, bool DisplayLimited = false)
{
    public IReadOnlyList<LogRow> Rows { get; init; } = [];
    public bool UnclassifiedOnly { get; init; }
}

// Reference identity keeps identical entries independently selectable.
internal sealed class LogRow(string time, string level, string message, string original)
{
    public string Time { get; } = time;
    public string Level { get; } = level;
    public string Message { get; } = message;
    public string Original { get; } = original;
}

/// <summary>Reads a bounded point-in-time excerpt and keeps multiline records together.</summary>
internal sealed class DebugLogReader
{
    internal const int MaximumVisibleEntries = 200;
    private readonly int _maximumBytes;
    private readonly Func<string, Stream> _open;
    public DebugLogReader(int maximumBytes = 2 * 1024 * 1024, Func<string, Stream>? open = null)
    {
        if (maximumBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        _maximumBytes = maximumBytes;
        _open = open ?? (path => new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan));
    }

    public async Task<DebugLogSnapshot> ReadAsync(string path, LogLevel? level, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var stream = _open(path);
        var length = stream.Length;
        var start = Math.Max(0, length - _maximumBytes);
        // Look behind the preview without giving the parser any extra message text.
        var lookBehind = start == Encoding.UTF8.Preamble.Length ? (int)start : start > 0 ? 1 : 0;
        stream.Seek(start - lookBehind, SeekOrigin.Begin);
        var bytes = new byte[checked((int)(length - start) + lookBehind)];
        var read = 0;
        while (read < bytes.Length)
        {
            var count = await stream.ReadAsync(bytes.AsMemory(read), cancellation).ConfigureAwait(false);
            if (count == 0) throw new EndOfStreamException("The log changed while it was being read. Refresh to try again.");
            read += count;
        }
        var text = Encoding.UTF8.GetString(bytes, lookBehind, read - lookBehind);
        if (start == 0 && text.StartsWith('\uFEFF')) text = text[1..];
        if (lookBehind > 0 && bytes[lookBehind - 1] != '\r' && bytes[lookBehind - 1] != '\n' &&
            !bytes.AsSpan(0, lookBehind).SequenceEqual(Encoding.UTF8.Preamble))
        {
            var end = text.AsSpan().IndexOfAny('\r', '\n');
            text = end < 0 ? "" : text[(end + 1)..];
        }
        return Filter(text, level, start != 0, cancellation);
    }

    internal static DebugLogSnapshot Filter(string text, LogLevel? level, bool truncated, CancellationToken cancellation)
    {
        var result = new StringBuilder();
        var prefix = new StringBuilder();
        var entry = new StringBuilder();
        var retained = new Queue<(string Text, int Lines, LogLevel Level, int Offset)>();
        using var lines = new StringReader(text);
        var currentLevel = LogLevel.None;
        var messageStart = 0;
        var hasHeader = false;
        var matching = false;
        var entries = 0;
        var matches = 0;
        var entryLines = 0;
        var prefixLines = 0;
        while (lines.ReadLine() is { } line)
        {
            cancellation.ThrowIfCancellationRequested();
            if (TryHeader(line, out var header, out var offset))
            {
                CompleteEntry();
                currentLevel = header;
                messageStart = offset;
                hasHeader = true;
                entries++;
                matching = level == null || level == header;
                if (matching) matches++;
            }
            // A clipped tail must not attribute orphaned stack lines to a new entry.
            if (!hasHeader)
            {
                if (!truncated && level == null) { prefix.AppendLine(line); prefixLines++; }
                continue;
            }
            if (matching) { entry.AppendLine(line); entryLines++; }
        }
        CompleteEntry();
        var limited = matches > MaximumVisibleEntries;
        var displayedLines = 0;
        var rows = new List<LogRow>();
        if (!limited && prefixLines != 0)
        {
            var raw = prefix.ToString();
            result.Append(raw);
            displayedLines += prefixLines;
            rows.Add(new("", "", raw.TrimEnd('\r', '\n'), raw));
        }
        foreach (var record in retained)
        {
            result.Append(record.Text);
            displayedLines += record.Lines;
            var tag = record.Level switch
            {
                LogLevel.Trace => "TRC", LogLevel.Debug => "DBG", LogLevel.Information => "INFO",
                LogLevel.Warning => "WARN", LogLevel.Error => "ERR", LogLevel.Critical => "CRT",
                _ => throw new InvalidOperationException("Unrecognized log level")
            };
            rows.Add(new(record.Text.Substring(12, 8), tag,
                record.Text[record.Offset..^Environment.NewLine.Length], record.Text));
        }
        return new(result.ToString(), entries, retained.Count, displayedLines, truncated, limited)
        {
            Rows = rows,
            UnclassifiedOnly = !truncated && entries == 0 && !string.IsNullOrWhiteSpace(text)
        };

        void CompleteEntry()
        {
            if (entryLines == 0) return;
            retained.Enqueue((entry.ToString(), entryLines, currentLevel, messageStart));
            if (retained.Count > MaximumVisibleEntries) retained.Dequeue();
            entry.Clear(); entryLines = 0;
        }
    }

    private static bool TryHeader(string line, out LogLevel level, out int offset)
    {
        offset = 0;
        level = default;
        if (line.Length < 33 || line[0] != '[' || line[24] != ']' || line[25] != ' ' || line[26] != '[') return false;
        // Earlier versions used the Windows time separator, including dots in Finnish and Danish.
        var format = line[14] == '.' ? "yyyy-MM-dd HH.mm.ss.fff" : "yyyy-MM-dd HH:mm:ss.fff";
        if (!DateTime.TryParseExact(line.AsSpan(1, 23), format, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _)) return false;
        var end = line.IndexOf(']', 27);
        if (end < 0 || !Enum.TryParse(line.AsSpan(27, end - 27), true, out level) ||
            level is < LogLevel.Trace or >= LogLevel.None ||
            !line.AsSpan(27, end - 27).Equals(level.ToString(), StringComparison.OrdinalIgnoreCase)) return false;
        if (line.Length <= end + 3 || line[end + 1] != ' ' || line[end + 2] != '[') return false;
        var categoryEnd = line.IndexOf("] ", end + 3, StringComparison.Ordinal);
        if (categoryEnd < 0) return false;
        offset = categoryEnd + 2;
        return true;
    }
}
