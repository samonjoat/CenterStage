using System.IO;
using CenterStage.Core.Services;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Tests;

public sealed class DebugFileLoggerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void ConfirmedClearRejectsRotationAndReplacementSessions()
    {
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var service = CreateService(factory, size: 256);
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        var reviewed = Assert.IsType<DebugLogTarget>(service.CurrentTarget);
        var logger = factory.CreateLogger("fixture");
        logger.LogInformation("{First}", new string('a', 160));
        logger.LogInformation("replacement {Second}", new string('b', 150));
        Assert.Equal(DebugLogClearStatus.Changed, service.ClearLogFile(reviewed).Status);
        var rotated = service.CurrentTarget;
        service.DisableDebugLogging();
        Assert.Contains("replacement", File.ReadAllText(path));
        var next = Assert.IsType<string>(service.EnableDebugLogging());
        logger.LogInformation("new session");
        Assert.Equal(DebugLogClearStatus.Changed, service.ClearLogFile(rotated).Status);
        service.DisableDebugLogging();
        Assert.Contains("new session", File.ReadAllText(next));
    }

    [Fact]
    public void PeerRetentionPreservesAnIdleActiveSessionAcrossRotationAndClear()
    {
        using var firstFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var secondFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var first = CreateService(firstFactory, retained: 1);
        using var second = CreateService(secondFactory, size: 256, retained: 1);
        var path = Assert.IsType<string>(first.EnableDebugLogging());
        var peer = secondFactory.CreateLogger("peer");
        second.EnableDebugLogging();
        for (int i = 0; i < 8; i++) peer.LogInformation("{Line}", new string('x', 170));
        second.DisableDebugLogging();
        Assert.True(File.Exists(path));
        Assert.Equal(DebugLogClearStatus.Cleared, first.ClearLogFile().Status);
        firstFactory.CreateLogger("first").LogInformation("survived");
        first.DisableDebugLogging();
        Assert.Contains("survived", File.ReadAllText(path));
        Assert.Null(second.LastError);
    }

    [Fact]
    public void RestartDuringFormattingDoesNotCarryAnOldMessageIntoTheNewSession()
    {
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var service = CreateService(factory);
        var logger = factory.CreateLogger("fixture");
        var first = Assert.IsType<string>(service.EnableDebugLogging());
        logger.LogInformation("first session");
        logger.Log(LogLevel.Information, new EventId(1), "old message", null, (message, _) =>
        {
            service.DisableDebugLogging();
            service.EnableDebugLogging();
            return message;
        });
        var next = Assert.IsType<string>(service.GetCurrentLogFilePath());
        logger.LogInformation("new session");
        service.DisableDebugLogging();

        Assert.NotEqual(first, next);
        Assert.Contains("first session", File.ReadAllText(first));
        var content = File.ReadAllText(next);
        Assert.Contains("new session", content);
        Assert.DoesNotContain("old message", content);
    }

    [Fact]
    public void StopAndRestart_CachedLoggerWritesOnlyToTheCurrentSession()
    {
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        var logger = factory.CreateLogger("ExistingCategory");
        using var service = CreateService(factory);

        logger.LogInformation("before-enable");
        var firstPath = Assert.IsType<string>(service.EnableDebugLogging());
        Assert.Equal(firstPath, service.EnableDebugLogging());
        logger.LogInformation("first-session");
        service.DisableDebugLogging();
        var firstContent = File.ReadAllText(firstPath);
        Assert.Contains("first-session", firstContent);
        Assert.DoesNotContain("before-enable", firstContent);
        Assert.False(service.IsEnabled);
        Assert.Null(service.GetCurrentLogFilePath());

        logger.LogInformation("after-disable");
        var secondPath = Assert.IsType<string>(service.EnableDebugLogging());
        logger.LogInformation("second-session");
        service.DisableDebugLogging();

        Assert.NotEqual(firstPath, secondPath);
        Assert.Equal(firstContent, File.ReadAllText(firstPath));
        var secondContent = File.ReadAllText(secondPath);
        Assert.Single(secondContent.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("second-session", secondContent);
        Assert.DoesNotContain("after-disable", secondContent);
    }

    [Fact]
    public void ClearDuringFormattingKeepsOnlyMessagesStartedAfterClear()
    {
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var service = CreateService(factory);
        var logger = factory.CreateLogger("fixture");
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        var reviewed = Assert.IsType<DebugLogTarget>(service.CurrentTarget);
        logger.LogInformation("already queued");
        logger.Log(LogLevel.Information, new EventId(1), "still formatting", null, (message, _) =>
        {
            Assert.Equal(DebugLogClearStatus.Cleared, service.ClearLogFile(reviewed).Status);
            return message;
        });
        logger.LogInformation("after clear");
        service.DisableDebugLogging();

        var content = File.ReadAllText(path);
        Assert.Contains("after clear", content);
        Assert.DoesNotContain("already queued", content);
        Assert.DoesNotContain("still formatting", content);
        Assert.Equal(0, service.DroppedMessageCount);
    }

    [Fact]
    public void Clear_IsOrderedWithWrites_AndActiveLogsCanBeRead()
    {
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var service = CreateService(factory);
        var logger = factory.CreateLogger("ClearTest");
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        logger.LogInformation("before-clear");
        var cleared = service.ClearLogFile();
        Assert.Equal(DebugLogClearStatus.Cleared, cleared.Status);
        Assert.Equal(path, cleared.Path);

        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream))
            Assert.Equal(string.Empty, reader.ReadToEnd());

        logger.LogInformation("after-clear");
        service.DisableDebugLogging();
        var content = File.ReadAllText(path);
        Assert.DoesNotContain("before-clear", content);
        Assert.Contains("after-clear", content);
    }

    [Fact]
    public void ClearWithoutSession_IsInactive_AndFilesystemFailureIsExplicit()
    {
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var service = CreateService(factory);
        Assert.Equal(DebugLogClearStatus.Inactive, service.ClearLogFile().Status);
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        var archived = Path.Combine(_directory, "owned-before-clear.log");
        File.Move(path, archived);
        Directory.CreateDirectory(path); // Only this isolated fixture path; force writer reopen to fail.
        var result = service.ClearLogFile();
        Assert.Equal(DebugLogClearStatus.Failed, result.Status);
        Assert.NotNull(result.Error);
        Assert.NotNull(service.LastError);
        Assert.True(File.Exists(archived));
    }

    [Fact]
    public void RetentionKeepsTheLatestPartsWhenWriteTimesTie()
    {
        Directory.CreateDirectory(_directory);
        var stem = Path.Combine(_directory, $"debug_2026-01-02_03-04-05_{Guid.NewGuid():N}");
        var stamp = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        foreach (var suffix in new[] { ".9.log", ".10.log", ".log" })
        {
            File.WriteAllText(stem + suffix, suffix);
            File.SetLastWriteTimeUtc(stem + suffix, stamp);
        }

        using var factory = LoggerFactory.Create(_ => { });
        using var service = CreateService(factory, retained: 3);
        Assert.NotNull(service.EnableDebugLogging());
        service.DisableDebugLogging();

        Assert.Null(service.LastError);
        Assert.True(File.Exists(stem + ".log"));
        Assert.True(File.Exists(stem + ".10.log"));
        Assert.False(File.Exists(stem + ".9.log"));
    }

    [Theory]
    [InlineData(128)]
    [InlineData(1024 * 1024)]
    public void OversizedMessagesDiscloseTruncationWithinTheByteLimit(int size)
    {
        using var factory = LoggerFactory.Create(_ => { });
        using var service = CreateService(factory, size);
        var logger = factory.CreateLogger("Excerpt");
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        logger.LogInformation("{Payload}", new string('\u754C', 6000));
        service.DisableDebugLogging();

        var line = Assert.Single(File.ReadAllLines(path, new System.Text.UTF8Encoding(false, true)));
        Assert.Contains("[Excerpt] \u754C", line);
        Assert.EndsWith(" [truncated]", line);
        Assert.True(new FileInfo(path).Length <= Math.Min(size, 16384 + Environment.NewLine.Length));
    }

    [Fact]
    public void FailedRotationCountsTheMessageThatCouldNotBeWritten()
    {
        using var factory = LoggerFactory.Create(_ => { });
        using var service = CreateService(factory, size: 128);
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        Directory.CreateDirectory(Path.ChangeExtension(path, "1.log"));
        var logger = factory.CreateLogger("fixture");
        logger.LogInformation("first {Payload}", new string('a', 150));
        logger.LogInformation("second");
        service.DisableDebugLogging();

        Assert.NotNull(service.LastError);
        Assert.Contains("first", Assert.Single(File.ReadAllLines(path)));
        Assert.Equal(1, service.DroppedMessageCount);
    }

    [Fact]
    public void RotationAndRetention_BoundUnicodeFiles_AndKeepTheNewestEntry()
    {
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var service = CreateService(factory, size: 256, retained: 3);
        var logger = factory.CreateLogger("RotationTest");
        service.EnableDebugLogging();
        for (var index = 0; index < 20; index++)
            logger.LogInformation("{Payload}", new string('\u754C', 300));
        logger.LogInformation("newest-marker");
        service.DisableDebugLogging();

        var files = Directory.GetFiles(_directory, "debug_*.log");
        Assert.InRange(files.Length, 1, 3);
        Assert.All(files, path => Assert.InRange(new FileInfo(path).Length, 1, 256));
        Assert.Contains(files, path => File.ReadAllText(path).Contains("newest-marker", StringComparison.Ordinal));
        Assert.Equal(0, service.DroppedMessageCount);
        Assert.Null(service.LastError);
    }

    [Theory]
    [InlineData("debug_notes.log")]
    [InlineData("debug_2026-02-29_03-04-05_0123456789abcdef0123456789abcdef.log")]
    [InlineData("debug_2026-01-02_24-00-00_0123456789abcdef0123456789abcdef.1.log")]
    [InlineData("debug_2026-01-02_03-04-05_0123456789abcdef0123456789abcdef.copy.log")]
    public void RetentionPreservesUnrelatedFilesMatchingTheLogWildcard(string name)
    {
        Directory.CreateDirectory(_directory);
        var unrelated = Path.Combine(_directory, name);
        File.WriteAllText(unrelated, "preserve");
        using var factory = LoggerFactory.Create(_ => { });
        using var service = CreateService(factory, retained: 1);
        Assert.NotNull(service.EnableDebugLogging());
        service.DisableDebugLogging();

        Assert.True(File.Exists(unrelated), name);
        Assert.Equal("preserve", File.ReadAllText(unrelated));
    }

    [Fact]
    public void RetentionRecognizesSessionsWithHebrewCalendar()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            var culture = new System.Globalization.CultureInfo("he-IL", false);
            culture.DateTimeFormat.Calendar = new System.Globalization.HebrewCalendar();
            System.Globalization.CultureInfo.CurrentCulture = culture;
            using var factory = LoggerFactory.Create(_ => { });
            using var service = CreateService(factory, retained: 1);
            var first = Assert.IsType<string>(service.EnableDebugLogging());
            service.DisableDebugLogging();
            var second = Assert.IsType<string>(service.EnableDebugLogging());
            service.DisableDebugLogging();

            Assert.False(File.Exists(first));
            Assert.True(File.Exists(second));
            Assert.Null(service.LastError);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void Retention_AppliesAcrossSessions_AndLeavesUnrelatedFilesAlone()
    {
        Directory.CreateDirectory(_directory);
        var unrelated = Path.Combine(_directory, "user-notes.txt");
        File.WriteAllText(unrelated, "preserve");
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var service = CreateService(factory, retained: 2);
        var logger = factory.CreateLogger("RetentionTest");
        for (var session = 0; session < 5; session++)
        {
            service.EnableDebugLogging();
            logger.LogInformation("Session {Session}", session);
            service.DisableDebugLogging();
        }
        Assert.Equal(2, Directory.GetFiles(_directory, "debug_*.log").Length);
        Assert.Equal("preserve", File.ReadAllText(unrelated));
    }

    [Fact]
    public void Dispose_DrainsAcceptedEntries_AndCannotRestart()
    {
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        var service = CreateService(factory);
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        factory.CreateLogger("DisposeTest").LogInformation("accepted-before-dispose");
        service.Dispose();
        service.Dispose();

        Assert.Contains("accepted-before-dispose", File.ReadAllText(path));
        Assert.Null(service.EnableDebugLogging());
        Assert.False(service.IsEnabled);
    }

    [Fact]
    public void UnwritableDestination_ReportsFailureWithoutEnablingLogging()
    {
        Directory.CreateDirectory(_directory);
        var file = Path.Combine(_directory, "not-a-directory");
        File.WriteAllText(file, "preserve");
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var service = new DebugFileLogger(factory, new DebugLogOptions { DirectoryPath = file });

        Assert.Null(service.EnableDebugLogging());
        Assert.False(service.IsEnabled);
        Assert.NotNull(service.LastError);
        Assert.Equal("preserve", File.ReadAllText(file));
    }

    private DebugFileLogger CreateService(ILoggerFactory factory, int size = 1024 * 1024, int retained = 5) =>
        new(factory, new DebugLogOptions
        {
            DirectoryPath = _directory,
            FileSizeLimitBytes = size,
            RetainedFileCount = retained,
            QueueCapacity = 128
        });

    [Fact]
    public void QueuePressure_AccountsForEveryAcceptedOrDroppedEntry()
    {
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var service = new DebugFileLogger(factory, new DebugLogOptions
        {
            DirectoryPath = _directory,
            QueueCapacity = 1,
            FileSizeLimitBytes = 4 * 1024 * 1024
        });
        var logger = factory.CreateLogger("PressureTest");
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        const int count = 2000;
        Parallel.For(0, count, index => logger.LogInformation("Entry {Index}", index));
        service.DisableDebugLogging();

        Assert.Equal(count, File.ReadLines(path).LongCount() + service.DroppedMessageCount);
        Assert.Null(service.LastError);
    }

    [Fact]
    public void DisabledProvider_DoesNotFormatMessages_AndNoneIsNeverWritten()
    {
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace));
        using var service = CreateService(factory);
        var logger = factory.CreateLogger("DisabledTest");
        logger.Log(LogLevel.Information, new EventId(1), "ignored", null,
            (_, _) => throw new InvalidOperationException("Disabled logging should not format input"));
        var path = Assert.IsType<string>(service.EnableDebugLogging());
        logger.Log(LogLevel.None, new EventId(2), "ignored", null,
            (_, _) => throw new InvalidOperationException("LogLevel.None should not format input"));
        service.DisableDebugLogging();
        Assert.Empty(File.ReadAllText(path));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
