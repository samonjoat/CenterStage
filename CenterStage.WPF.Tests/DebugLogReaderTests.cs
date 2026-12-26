using System.Globalization;
using System.IO;
using System.Text;
using CenterStage.Core.Services;
using CenterStage.WPF.Services;
using Microsoft.Extensions.Logging;

namespace CenterStage.WPF.Tests;

public sealed class DebugLogReaderTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
    internal static string Entry(string level, string message) => $"[2026-10-23 12:34:56.123] [{level}] [Fixture] {message}";

    [Fact]
    public void LegacyDotTimesRemainFilterableAndCopyableAlongsideCurrentEntries()
    {
        const string old = "[2026-12-13 14.32.08.123] [Error] [Example] earlier";
        const string continuation = "[2026-12-13 14.32:08.123] [Information] [Example] malformed";
        var expected = old + Environment.NewLine + continuation + Environment.NewLine;
        var result = DebugLogReader.Filter(expected + Entry("Information", "later"), LogLevel.Error,
            false, TestContext.Current.CancellationToken);
        Assert.Equal(2, result.Entries);
        Assert.Equal(1, result.VisibleEntries);
        Assert.Equal(expected, result.Text);
        Assert.Equal(expected, Assert.Single(result.Rows).Original);
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task QuotedHeadersStayWithTheOriginalLogMessage(string newline)
    {
        using var factory = LoggerFactory.Create(_ => { });
        using var service = new DebugFileLogger(factory, new DebugLogOptions { DirectoryPath = _directory });
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        var logger = factory.CreateLogger("Fixture");
        var quote = Entry("Error", "quoted failure");
        logger.LogInformation("Excerpt:{Excerpt}", newline + quote);
        logger.LogError("actual failure");
        service.DisableDebugLogging();

        var reader = new DebugLogReader();
        var errors = await reader.ReadAsync(path, LogLevel.Error, TestContext.Current.CancellationToken);
        Assert.Equal("actual failure", Assert.Single(errors.Rows).Message);
        var info = await reader.ReadAsync(path, LogLevel.Information, TestContext.Current.CancellationToken);
        Assert.Contains(quote, Assert.Single(info.Rows).Message);
    }

    [Fact]
    public async Task ErrorFilterFindsLoggedErrorsWithCustomWindowsTimeSeparator()
    {
        using var factory = LoggerFactory.Create(_ => { });
        using var service = new DebugFileLogger(factory, new DebugLogOptions { DirectoryPath = _directory });
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        var original = CultureInfo.CurrentCulture;
        var custom = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        custom.DateTimeFormat.TimeSeparator = ".";
        try
        {
            CultureInfo.CurrentCulture = custom;
            factory.CreateLogger("Fixture").LogError("failed operation");
        }
        finally { CultureInfo.CurrentCulture = original; }
        service.DisableDebugLogging();

        var result = await new DebugLogReader().ReadAsync(path, LogLevel.Error, TestContext.Current.CancellationToken);
        Assert.Equal("failed operation", Assert.Single(result.Rows).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisplayLimit_KeepsLatest200MatchingWholeEntries_WithoutChangingTheFile(bool errorsOnly)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "display-limit.log");
        var text = string.Concat(Enumerable.Range(1, 450).Select(index =>
            Entry(index % 2 == 0 ? "Error" : "Information", $"entry #{index:0000}# 界") +
            $"\n   at Fixture.Entry{index:0000}()\n"));
        await File.WriteAllTextAsync(path, text, TestContext.Current.CancellationToken);
        var result = await new DebugLogReader().ReadAsync(path, errorsOnly ? LogLevel.Error : null, TestContext.Current.CancellationToken);
        Assert.Equal(450, result.Entries);
        Assert.Equal(200, result.VisibleEntries);
        Assert.True(result.DisplayLimited);
        Assert.Equal(400, result.Lines);
        Assert.Contains(errorsOnly ? "entry #0052#" : "entry #0251#", result.Text);
        Assert.DoesNotContain(errorsOnly ? "entry #0050#" : "entry #0250#", result.Text);
        Assert.Contains("entry #0450# 界", result.Text);
        Assert.Contains("Fixture.Entry0450()", result.Text);
        Assert.Equal(text, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void LevelFiltering_PreservesExceptionContext_AndDoesNotMatchLevelsInsideMessages(string newline)
    {
        var text = string.Join(newline, Entry("Information", "mentions [Error] as text"),
            Entry("Error", "operation failed"), "System.IO.IOException: fixture", "   at Fixture.Read()",
            "", Entry("Debug", "next entry"), "debug continuation");
        var result = DebugLogReader.Filter(text, LogLevel.Error, false, TestContext.Current.CancellationToken);
        Assert.Equal(3, result.Entries);
        Assert.Equal(1, result.VisibleEntries);
        Assert.Contains("operation failed", result.Text);
        Assert.Contains("IOException", result.Text);
        Assert.Contains("Fixture.Read()", result.Text);
        Assert.DoesNotContain("mentions", result.Text);
        Assert.DoesNotContain("debug continuation", result.Text);
    }

    [Fact]
    public async Task NumericLevelStaysWithItsMessage()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "numeric-level.log");
        var token = TestContext.Current.CancellationToken;
        var error = Entry("Error", "real error") + Environment.NewLine;
        var text = Entry("Information", "ordinary message") + Environment.NewLine +
            Entry("4", "copied detail") + Environment.NewLine + error;
        await File.WriteAllTextAsync(path, text, token);
        var reader = new DebugLogReader();
        var all = await reader.ReadAsync(path, null, token);
        var errors = await reader.ReadAsync(path, LogLevel.Error, token);
        Assert.Equal(2, all.Entries);
        Assert.Equal(text, all.Text);
        Assert.Equal(error, errors.Text);
    }

    [Theory]
    [InlineData("quoted: ", 1)]
    [InlineData("\r\n", 2)]
    [InlineData("\n", 2)]
    [InlineData("\r", 2)]
    public async Task TailRecognizesAnErrorOnlyAtAnActualLineStart(string separator, int expected)
    {
        var tail = Entry("Error", "first") + "\n" + Entry("Error", "last");
        var bytes = Encoding.UTF8.GetBytes(Entry("Information", "context") + separator + tail);
        var reader = new DebugLogReader(Encoding.UTF8.GetByteCount(tail), _ => new OneByteStream(bytes));
        var result = await reader.ReadAsync("fixture", LogLevel.Error, TestContext.Current.CancellationToken);

        Assert.True(result.Truncated);
        Assert.Equal(expected, result.Entries);
        Assert.Equal(expected, result.Rows.Count);
        Assert.Equal("last", result.Rows[^1].Message);
        Assert.Equal(expected == 2, result.Text.Contains("first", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BoundedTail_DropsOrphanContinuation_AndKeepsCompleteUnicodeEntries()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "tail.log");
        var final = Entry("Error", "界 final") + "\n   at Fixture.Final()\n";
        await File.WriteAllTextAsync(path, Entry("Information", new string('x', 1000)) + "\nold continuation\n" + final,
            TestContext.Current.CancellationToken);
        var result = await new DebugLogReader(Encoding.UTF8.GetByteCount(final) + 10).ReadAsync(path, LogLevel.Error,
            TestContext.Current.CancellationToken);
        Assert.True(result.Truncated);
        Assert.Equal(1, result.Entries);
        Assert.Contains("界 final", result.Text);
        Assert.Contains("Fixture.Final()", result.Text);
        Assert.DoesNotContain("old continuation", result.Text);
    }

    [Fact]
    public async Task SnapshotLength_PreventsContinuousAppendsFromExtendingTheRead()
    {
        var before = Entry("Information", "captured") + "\n";
        var after = Entry("Error", "appended later") + "\n";
        var stream = new GrowingStream(before, after);
        var result = await new DebugLogReader(open: _ => stream).ReadAsync("fixture", null, TestContext.Current.CancellationToken);
        Assert.Contains("captured", result.Text);
        Assert.DoesNotContain("appended later", result.Text);
        Assert.Equal(1, result.Entries);
    }

    [Fact]
    public async Task ReaderSharing_AllowsRotationWhileTheSnapshotHandleIsOpen()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "active.log");
        await File.WriteAllTextAsync(path, Entry("Information", "old snapshot"), TestContext.Current.CancellationToken);
        var result = await new DebugLogReader(open: file =>
        {
            var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            File.Move(file, Path.Combine(_directory, "retired.log"));
            File.WriteAllText(file, Entry("Information", "new snapshot"));
            return stream;
        }).ReadAsync(path, null, TestContext.Current.CancellationToken);
        Assert.Contains("old snapshot", result.Text);
        var current = await new DebugLogReader().ReadAsync(path, null, TestContext.Current.CancellationToken);
        Assert.Contains("new snapshot", current.Text);
    }

    [Fact]
    public async Task BomAndEmptyFiles_AreHandled_AndCancellationPreventsOpening()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Entry("Warning", "BOM entry"))).ToArray();
        var result = await new DebugLogReader(open: _ => new MemoryStream(bytes)).ReadAsync("fixture", LogLevel.Warning,
            TestContext.Current.CancellationToken);
        Assert.Equal(1, result.VisibleEntries);
        var empty = await new DebugLogReader(open: _ => new MemoryStream()).ReadAsync("fixture", null,
            TestContext.Current.CancellationToken);
        Assert.Empty(empty.Text);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new DebugLogReader(open: _ =>
            throw new InvalidOperationException("Cancelled work must not open a file")).ReadAsync("fixture", null, cancelled.Token));
    }

    [Fact]
    public async Task ShortReads_PreserveCompleteSnapshot()
    {
        var text = Entry("Information", "first") + Environment.NewLine +
            Entry("Error", "界 final") + Environment.NewLine;
        var bytes = Encoding.UTF8.GetBytes(text);
        var token = TestContext.Current.CancellationToken;
        var baseline = await new DebugLogReader(open: _ => new MemoryStream(bytes)).ReadAsync("fixture", null, token);
        var fragmented = await new DebugLogReader(open: _ => new OneByteStream(bytes)).ReadAsync("fixture", null, token);

        Assert.Equal(text, fragmented.Text);
        Assert.Equal(2, fragmented.Entries);
        Assert.Equal(baseline with { Rows = fragmented.Rows }, fragmented);
        Assert.Equal(baseline.Rows.Select(row => (row.Time, row.Level, row.Message, row.Original)),
            fragmented.Rows.Select(row => (row.Time, row.Level, row.Message, row.Original)));
        Assert.Equal(new[] { ("12:34:56", "INFO", "first"), ("12:34:56", "ERR", "界 final") },
            fragmented.Rows.Select(row => (row.Time, row.Level, row.Message)));
        Assert.Equal(text, string.Concat(fragmented.Rows.Select(row => row.Original)));
    }

    private sealed class OneByteStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }

    private sealed class GrowingStream : MemoryStream
    {
        private readonly byte[] _append;
        private bool _grown;
        public GrowingStream(string before, string after)
        { Write(Encoding.UTF8.GetBytes(before)); Position = 0; _append = Encoding.UTF8.GetBytes(after); }
        public override long Length
        {
            get
            {
                var length = base.Length;
                if (!_grown) { _grown = true; Position = length; Write(_append); Position = 0; }
                return length;
            }
        }
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
