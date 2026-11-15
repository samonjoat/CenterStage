using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;

namespace CenterStage.WPF.Services;

internal sealed record DebugLogSnapshot(string Text, int Entries, int VisibleEntries, int Lines, bool Truncated, bool DisplayLimited = false);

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
        stream.Seek(start, SeekOrigin.Begin);
        var bytes = new byte[(int)(length - start)];
        var read = 0;
        while (read < bytes.Length)
        {
            var count = await stream.ReadAsync(bytes.AsMemory(read), cancellation).ConfigureAwait(false);
            if (count == 0) break;
            read += count;
        }
        var text = Encoding.UTF8.GetString(bytes, 0, read);
        if (text.StartsWith('\uFEFF')) text = text[1..];
        return Filter(text, level, start != 0, cancellation);
    }

    internal static DebugLogSnapshot Filter(string text, LogLevel? level, bool truncated, CancellationToken cancellation)
    {
        var result = new StringBuilder();
        var prefix = new StringBuilder();
        var entry = new StringBuilder();
        var retained = new Queue<(string Text, int Lines)>();
        using var lines = new StringReader(text);
        var hasHeader = false;
        var matching = false;
        var entries = 0;
        var matches = 0;
        var entryLines = 0;
        var prefixLines = 0;
        while (lines.ReadLine() is { } line)
        {
            cancellation.ThrowIfCancellationRequested();
            if (TryHeader(line, out var header))
            {
                CompleteEntry();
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
        if (!limited) { result.Append(prefix); displayedLines += prefixLines; }
        foreach (var record in retained) { result.Append(record.Text); displayedLines += record.Lines; }
        return new(result.ToString(), entries, retained.Count, displayedLines, truncated, limited);

        void CompleteEntry()
        {
            if (entryLines == 0) return;
            retained.Enqueue((entry.ToString(), entryLines));
            if (retained.Count > MaximumVisibleEntries) retained.Dequeue();
            entry.Clear(); entryLines = 0;
        }
    }

    private static bool TryHeader(string line, out LogLevel level)
    {
        level = default;
        if (line.Length < 33 || line[0] != '[' || line[24] != ']' || line[25] != ' ' || line[26] != '[') return false;
        if (!DateTime.TryParseExact(line.AsSpan(1, 23), "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _)) return false;
        var end = line.IndexOf(']', 27);
        if (end < 0 || !Enum.TryParse(line.AsSpan(27, end - 27), true, out level) ||
            level is < LogLevel.Trace or >= LogLevel.None ||
            !line.AsSpan(27, end - 27).Equals(level.ToString(), StringComparison.OrdinalIgnoreCase)) return false;
        if (line.Length <= end + 3 || line[end + 1] != ' ' || line[end + 2] != '[') return false;
        return line.IndexOf("] ", end + 3, StringComparison.Ordinal) >= 0;
    }
}
