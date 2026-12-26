using System.Collections.Concurrent;
using System.IO;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.WPF.Services;
using CenterStage.WPF.ViewModels;
using Microsoft.Extensions.Logging;
using static CenterStage.WPF.Tests.WpfTestHost;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class DebugLogViewModelTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static DebugLogSnapshot Snapshot(string text) => new(text, 1, 1, 1, false);
    private static FakeDebugFileLogger Logger(string? path = "fixture.log") => new(path)
    { OnClear = () => new(DebugLogClearStatus.Cleared, path) };

    [Fact]
    public Task FilterMissInTailDoesNotRuleOutEarlierErrors() => RunAsync(async () =>
    {
        const string earlier = "[2026-01-02 12:00:00.000] [Error] [App] earlier error\r\n";
        const string recent = "[2026-01-02 12:01:00.000] [Information] [App] recent\r\n";
        var reader = new DebugLogReader(recent.Length, _ => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(earlier + recent)));
        using var model = new DebugLogViewModel(Logger(), Dispatcher.CurrentDispatcher, reader.ReadAsync);
        await model.SelectLevel("Error");
        Assert.Empty(model.Rows);
        Assert.Equal("No matching entries in the preview. Open the log folder to check the full file.", model.EmptyMessage);
        Assert.False(model.CanCopy);
        Assert.True(model.CanClear);
        await model.SelectLevel(null);
        Assert.Equal("recent", Assert.Single(model.Rows).Message);
        Assert.Empty(model.EmptyMessage);
    });

    [Fact]
    public Task LimitedPreviewDirectsReadersToFolderAndOmitsZeroDrops() => RunAsync(async () =>
    {
        using var model = new DebugLogViewModel(Logger(), Dispatcher.CurrentDispatcher, (_, _, _) =>
            Task.FromResult(new DebugLogSnapshot("preview", 201, 200, 200, false, DisplayLimited: true)));
        await model.RefreshAsync();
        Assert.DoesNotContain("entries dropped", model.Status);
        Assert.Contains("open the log folder to view the full file", model.Status);
    });

    [Fact]
    public Task LazyRead_RunsOffUi_AndPublishesContentAndMetadataOnUi() => RunAsync(async token =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var logger = Logger(); logger.LastError = "fixture warning"; logger.DroppedMessageCount = 7;
        var entered = Signal();
        var release = new TaskCompletionSource<DebugLogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var readerWasOffUi = false;
        using var model = new DebugLogViewModel(logger, dispatcher, (_, _, _) =>
        {
            readerWasOffUi = !dispatcher.CheckAccess();
            Interlocked.Increment(ref calls); entered.TrySetResult(); return release.Task;
        });
        model.PropertyChanged += (_, _) => Assert.True(dispatcher.CheckAccess());
        Assert.Equal(0, calls);
        var loading = model.RefreshAsync();
        await entered.Task.WaitAsync(Timeout, token);
        Assert.True(readerWasOffUi);
        Assert.False(loading.IsCompleted);
        Assert.Contains("Loading", model.Status);
        release.TrySetResult(Snapshot("loaded body"));
        await loading.WaitAsync(Timeout, token);
        Assert.Equal("loaded body", model.Content);
        Assert.Contains("7 entries dropped", model.Status);
        Assert.Contains("fixture warning", model.Status);
    });

    [Fact]
    public Task ActiveLogCleanupFailureSurvivesActionFeedbackUntilRecovery() => RunAsync(async () =>
    {
        var logger = Logger();
        logger.LastError = "Old log could not be deleted";
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher,
            (_, _, _) => Task.FromResult(Snapshot("current entry")));
        await model.RefreshAsync();
        Assert.True(model.CanCopy);
        Assert.Contains("Old log could not be deleted", model.Status);
        model.ReportAction("Copied preview.");
        Assert.Contains("Copied preview", model.Status);
        Assert.Contains("Old log could not be deleted", model.Status);
        Assert.Equal("current entry", model.Content);

        logger.LastError = null;
        await model.RefreshAsync();
        model.ReportAction("Opened folder");
        Assert.Equal("Opened folder", model.Status);
    });

    [Fact]
    public Task RefreshUpdatesDroppedCount() => RunAsync(async token =>
    {
        var logger = Logger();
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher,
            (_, _, _) => Task.FromResult(Snapshot("same file")));
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.DoesNotContain("dropped", model.Status, StringComparison.OrdinalIgnoreCase);
        logger.DroppedMessageCount = 7;
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Contains("; 7 entries dropped", model.Status);
        logger.DroppedMessageCount = 12;
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Contains("; 12 entries dropped", model.Status);
        Assert.DoesNotContain("; 7 entries dropped", model.Status);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SwitchingFilterOrSessionImmediatelyHidesPreviousPreview(bool changeFilter) => RunAsync(async token =>
    {
        using var dir = new TempDir(create: true);
        var logger = Logger(dir.File("first.log"));
        await File.WriteAllLinesAsync(logger.CurrentPath!, [DebugLogReaderTests.Entry("Information", "old detail"),
            DebugLogReaderTests.Entry("Error", "current detail")], token);
        var next = dir.File("next.log");
        await File.WriteAllTextAsync(next, DebugLogReaderTests.Entry("Error", "current detail"), token);
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher);
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Equal(2, model.Rows.Count);
        Assert.Contains("old detail", model.Content);

        if (!changeFilter) logger.CurrentPath = next;
        var pending = changeFilter ? model.SelectLevel("Error") : model.RefreshAsync();
        // Publication needs the dispatcher, so inspect the loading state before yielding it.
        Assert.Empty(model.Rows);
        Assert.Empty(model.Content);
        Assert.False(model.CanCopy);
        await pending.WaitAsync(Timeout, token);
        Assert.Single(model.Rows);
        Assert.Contains("current detail", model.Content);
        Assert.DoesNotContain("old detail", model.Content);
        Assert.True(model.CanCopy);
    });

    [Fact]
    public Task FilterBurst_CoalescesPendingReads_AndCannotPublishAnOlderSelection() => RunAsync(async token =>
    {
        var entered = Signal();
        var release = new TaskCompletionSource<DebugLogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var levels = new ConcurrentQueue<LogLevel?>();
        using var model = new DebugLogViewModel(Logger(), Dispatcher.CurrentDispatcher, (_, level, _) =>
        {
            levels.Enqueue(level);
            if (level == LogLevel.Information) { entered.TrySetResult(); return release.Task; }
            return Task.FromResult(Snapshot(level.ToString()!));
        });
        var old = model.SelectLevel("Information");
        await entered.Task.WaitAsync(Timeout, token);
        var dropped = model.SelectLevel("Debug");
        var latest = model.SelectLevel("Error");
        release.TrySetResult(Snapshot("stale information"));
        await Task.WhenAll(old, dropped, latest).WaitAsync(Timeout, token);
        Assert.Equal(new LogLevel?[] { LogLevel.Information, LogLevel.Error }, levels.ToArray());
        Assert.Equal("Error", model.Content);
        Assert.DoesNotContain("stale", model.Content);
    });

    [Fact]
    public Task FolderFeedbackDuringRetryDoesNotAnnounceThePreviousReadFailure() => RunAsync(async token =>
    {
        var logger = Logger(Path.GetFullPath("fixture.log"));
        logger.DroppedMessageCount = 3;
        logger.LastError = "cleanup failed";
        var fail = true;
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher,
            (_, _, _) => fail ? throw new IOException("previous read denied") : Task.FromResult(Snapshot("recovered")));
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Contains("previous read denied", model.Status);
        Assert.True(model.CanOpenFolder);

        fail = false;
        var retry = model.RefreshAsync();
        // Folder feedback arrives before the dispatcher publishes the retry result.
        model.ReportAction("Opened log folder in File Explorer");
        Assert.Contains("Opened log folder", model.Status);
        Assert.DoesNotContain("previous read denied", model.Status);
        Assert.Contains("3 entries dropped", model.Status);
        Assert.Contains("cleanup failed", model.Status);
        Assert.Contains("Loading", model.EmptyMessage);
        await retry.WaitAsync(Timeout, token);
        Assert.Equal("recovered", model.Content);
    });

    [Fact]
    public Task RetryReplacesStaleRefreshInstructionsWhileTheLogLoads() => RunAsync(async token =>
    {
        var fail = true;
        using var model = new DebugLogViewModel(Logger(), Dispatcher.CurrentDispatcher,
            (_, _, _) => fail ? throw new IOException("busy") : Task.FromResult(
                DebugLogReader.Filter(DebugLogReaderTests.Entry("Error", "recovered"), null, false, token)));
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Contains("Select Refresh", model.EmptyMessage);

        fail = false;
        var retry = model.RefreshAsync();
        // The dispatcher cannot publish the new result until this callback yields.
        Assert.Contains("Loading", model.EmptyMessage);
        Assert.DoesNotContain("Select Refresh", model.EmptyMessage);
        await retry.WaitAsync(Timeout, token);
        Assert.Empty(model.EmptyMessage);
        Assert.Equal("recovered", Assert.Single(model.Rows).Message);
    });

    [Fact]
    public Task ReadFailure_RemainsAnError_AndExplicitRefreshCanRecover() => RunAsync(async token =>
    {
        var fail = true;
        using var model = new DebugLogViewModel(Logger(), Dispatcher.CurrentDispatcher,
            (_, _, _) => fail ? throw new IOException("fixture denied") : Task.FromResult(Snapshot("recovered")));
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Contains("Could not load", model.Status);
        Assert.DoesNotContain("refreshed", model.Status);
        fail = false;
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Equal("recovered", model.Content);
        Assert.DoesNotContain("Could not", model.Status);
    });

    private sealed class ShrinkingLog(byte[] bytes) : MemoryStream(bytes)
    {
        public override long Seek(long offset, SeekOrigin origin)
        {
            // The file shrinks after the reader measures it, leaving a plausible but incomplete message.
            SetLength(Length - 4);
            return base.Seek(offset, origin);
        }
    }

    [Fact]
    public Task ShrinkingLogCannotBeCopiedAsACompleteSnapshot() => RunAsync(async token =>
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(DebugLogReaderTests.Entry("Error", "operation failed"));
        var shrink = true;
        var reader = new DebugLogReader(open: _ => shrink ? new ShrinkingLog(bytes) : new MemoryStream(bytes));
        using var model = new DebugLogViewModel(Logger(), Dispatcher.CurrentDispatcher, reader.ReadAsync);
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.False(model.CanCopy);
        Assert.False(model.CanClear);
        Assert.Empty(model.Rows);
        Assert.Contains("Could not load log", model.Status);

        shrink = false;
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Equal("operation failed", Assert.Single(model.Rows).Message);
        Assert.True(model.CanCopy);
    });

    [Fact]
    public Task FailedRefreshReportsCurrentWriterLossWithoutOldPreviewLimits() => RunAsync(async () =>
    {
        var logger = Logger();
        var fail = false;
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher,
            (_, _, _) => fail ? throw new IOException("file busy") :
                Task.FromResult(new DebugLogSnapshot("preview", 201, 200, 200, false, DisplayLimited: true)));
        await model.RefreshAsync();
        Assert.Contains("latest 200", model.Status);

        fail = true;
        logger.DroppedMessageCount = 7;
        logger.LastError = "Old log could not be deleted";
        await model.RefreshAsync();
        Assert.Contains("Could not load log: file busy", model.Status);
        Assert.Contains("7 entries dropped", model.Status);
        Assert.Contains("Old log could not be deleted", model.Status);
        Assert.DoesNotContain("latest 200", model.Status);
        Assert.False(model.CanCopy);

        model.ReportAction("Opened log folder in File Explorer");
        Assert.Contains("Opened log folder", model.Status);
        Assert.Contains("Could not load log: file busy", model.Status);
        Assert.Contains("7 entries dropped", model.Status);
        Assert.Contains("Old log could not be deleted", model.Status);
        Assert.Contains("Refresh", model.EmptyMessage);

        fail = false;
        await model.RefreshAsync();
        model.ReportAction("Opened log folder in File Explorer");
        Assert.DoesNotContain("file busy", model.Status);
        Assert.Contains("latest 200", model.Status);
    });

    [Fact]
    public Task FailedRefreshRemovesOldMessages() => RunAsync(async token =>
    {
        var fail = false;
        using var model = new DebugLogViewModel(Logger(), Dispatcher.CurrentDispatcher,
            (_, _, _) => fail ? throw new IOException("fixture unavailable") : Task.FromResult(Snapshot("old message")));
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Equal("old message", model.Content);
        fail = true;
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Empty(model.Content);
        Assert.Contains("Could not load log: fixture unavailable", model.Status);
    });

    [Fact]
    public Task LateOldFileSuccessIsNeverShown() => RunAsync(async token =>
    {
        var logger = Logger("old.log");
        var entered = Signal();
        var release = new TaskCompletionSource<DebugLogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher, (path, _, _) =>
        {
            if (path == "old.log") { entered.TrySetResult(); return release.Task; }
            return Task.FromResult(Snapshot("new session"));
        });
        var published = new List<string>();
        model.PropertyChanged += (_, _) => published.Add(model.Content);
        var old = model.RefreshAsync();
        await entered.Task.WaitAsync(Timeout, token);
        logger.CurrentPath = "new.log";
        release.SetResult(Snapshot("old session"));
        await old.WaitAsync(Timeout, token);
        await model.PendingRead.WaitAsync(Timeout, token);
        Assert.DoesNotContain("old session", published);
        Assert.Equal("new.log", model.DisplayPath);
        Assert.Equal("new session", model.Content);
    });

    [Fact]
    public Task SessionChangeDuringOldReadFailure_ReloadsTheActualCurrentSession() => RunAsync(async token =>
    {
        var logger = Logger("old.log");
        var entered = Signal();
        var release = new TaskCompletionSource<DebugLogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher, (path, _, _) =>
        {
            if (path == "old.log") { entered.TrySetResult(); return release.Task; }
            return Task.FromResult(Snapshot("new session"));
        });
        var old = model.RefreshAsync();
        await entered.Task.WaitAsync(Timeout, token);
        logger.CurrentPath = "new.log";
        release.TrySetException(new FileNotFoundException("old session disappeared"));
        await old.WaitAsync(Timeout, token);
        await model.PendingRead.WaitAsync(Timeout, token);
        Assert.Equal("new.log", model.DisplayPath);
        Assert.Equal("new session", model.Content);
        Assert.DoesNotContain("old session", model.Status);
    });

    [Fact]
    public Task DisposalDuringUncooperativeRead_SuppressesLateUpdatesAndDrainsRequests() => RunAsync(async token =>
    {
        var entered = Signal();
        var release = new TaskCompletionSource<DebugLogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = new DebugLogViewModel(Logger(), Dispatcher.CurrentDispatcher, (_, _, _) =>
        { entered.TrySetResult(); return release.Task; });
        var changes = 0;
        model.PropertyChanged += (_, _) => changes++;
        var pending = model.RefreshAsync();
        await entered.Task.WaitAsync(Timeout, token);
        model.Dispose();
        var afterDispose = changes;
        release.TrySetResult(Snapshot("must not publish"));
        await Task.WhenAll(pending, model.Completion).WaitAsync(Timeout, token);
        Assert.Equal(afterDispose, changes);
        Assert.Empty(model.Content);
        Assert.False(model.CanClear);
        Assert.False(model.CanRefresh);
    });

    [Fact]
    public Task ClearDuringActiveRead_IsNotDropped_AndReloadsTheLatestFilterWithoutOldContent() => RunAsync(async token =>
    {
        var logger = Logger();
        var readEntered = Signal();
        var clearEntered = Signal();
        using var clearRelease = new ManualResetEventSlim();
        var oldRead = new TaskCompletionSource<DebugLogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher, (_, level, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1) { readEntered.TrySetResult(); return oldRead.Task; }
            return Task.FromResult(Snapshot("after clear: " + level));
        });
        var publishedOld = false;
        model.PropertyChanged += (_, _) => { if (model.Content == "old content") publishedOld = true; };
        logger.OnClear = () =>
        {
            clearEntered.TrySetResult();
            if (!clearRelease.Wait(Timeout)) throw new TimeoutException();
            return new(DebugLogClearStatus.Cleared, logger.CurrentPath);
        };
        var initial = model.SelectLevel("Information");
        await readEntered.Task.WaitAsync(Timeout, token);
        var clear = model.ClearAsync();
        try
        {
            await clearEntered.Task.WaitAsync(Timeout, token);
            Assert.False(model.CanClear);
            await model.SelectLevel("Error");
            oldRead.TrySetResult(Snapshot("old content"));
        }
        finally { clearRelease.Set(); oldRead.TrySetResult(Snapshot("old content")); }
        await Task.WhenAll(initial, clear).WaitAsync(Timeout, token);
        Assert.Equal(1, logger.ClearCalls);
        Assert.Equal("after clear: Error", model.Content);
        Assert.Contains("clear completed", model.Status);
        Assert.False(publishedOld);
        Assert.True(model.CanClear);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FailedClearHonorsFilterChanges(bool writerStops) => RunAsync(async token =>
    {
        using var dir = new TempDir(create: true);
        var path = dir.File("failed-clear.log");
        await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "old detail"), token);
        var logger = Logger(path);
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher);
        await model.RefreshAsync().WaitAsync(Timeout, token);
        Assert.Contains("old detail", model.Content);
        var entered = Signal();
        using var release = new ManualResetEventSlim();
        logger.OnClear = () =>
        {
            entered.TrySetResult();
            if (!release.Wait(Timeout)) throw new TimeoutException();
            if (writerStops) logger.CurrentPath = null;
            return new(DebugLogClearStatus.Failed, Error: "fixture clear denied");
        };
        var clear = model.ClearAsync();
        try
        {
            await entered.Task.WaitAsync(Timeout, token);
            await model.SelectLevel("Error");
        }
        finally { release.Set(); }
        await clear.WaitAsync(Timeout, token);
        Assert.Contains("fixture clear denied", model.Status);
        Assert.Empty(model.Rows);
        Assert.DoesNotContain("old detail", model.Content);
        Assert.False(model.CanCopy);
    });

    [Fact]
    public Task StaleClearCannotEraseTheNextSession() => RunAsync(async () =>
    {
        var logger = Logger();
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher,
            (path, _, _) => Task.FromResult(Snapshot(path)));
        await model.RefreshAsync();
        logger.CurrentPath = "new.log";
        await model.ClearAsync();
        Assert.Equal(0, logger.ClearCalls);
        Assert.DoesNotContain("completed", model.Status);
        Assert.Contains("changed", model.Status);
    });

    [Fact]
    public Task RepeatedClearRunsOnce() => RunAsync(async token =>
    {
        var logger = Logger();
        var entered = Signal();
        using var release = new ManualResetEventSlim();
        logger.OnClear = () =>
        {
            entered.TrySetResult();
            if (!release.Wait(Timeout)) throw new TimeoutException();
            return new(DebugLogClearStatus.Cleared, logger.CurrentPath);
        };
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher,
            (_, _, _) => Task.FromResult(Snapshot("after clear")));
        var first = model.ClearAsync();
        Task second;
        try
        {
            await entered.Task.WaitAsync(Timeout, token);
            second = model.ClearAsync();
        }
        finally { release.Set(); }
        await Task.WhenAll(first, second).WaitAsync(Timeout, token);
        Assert.Equal(1, logger.ClearCalls);
        Assert.Contains("clear completed", model.Status);
        Assert.True(model.CanRefresh);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FolderFeedbackKeepsTheFailedClearUntilRefresh(bool writerStops) => RunAsync(async token =>
    {
        var logger = Logger();
        logger.OnClear = () =>
        {
            logger.IsEnabled = !writerStops;
            logger.LastError = "file busy";
            return new(DebugLogClearStatus.Failed, Error: logger.LastError);
        };
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher,
            (_, _, _) => Task.FromResult(Snapshot("retained entry")));
        await model.RefreshAsync().WaitAsync(Timeout, token);
        await model.ClearAsync().WaitAsync(Timeout, token);
        model.ReportAction("Opened log folder in File Explorer");
        Assert.Contains("Opened log folder", model.Status);
        Assert.Contains("Could not clear log: file busy", model.Status);
        Assert.Equal(!writerStops, model.CanCopy);

        await model.RefreshAsync().WaitAsync(Timeout, token);
        model.ReportAction("Opened log folder in File Explorer");
        Assert.DoesNotContain("Could not clear log", model.Status);
    });

    [Fact]
    public Task FailedClearKeepsWarningsForTheRetainedPreview() => RunAsync(async token =>
    {
        var logger = Logger();
        logger.DroppedMessageCount = 3;
        logger.OnClear = () => new(DebugLogClearStatus.Failed, Error: "file busy");
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher,
            (_, _, _) => Task.FromResult(new DebugLogSnapshot("preview", 201, 200, 200, false, DisplayLimited: true)));
        await model.RefreshAsync().WaitAsync(Timeout, token);
        await model.ClearAsync().WaitAsync(Timeout, token);
        Assert.True(model.CanCopy);
        Assert.Contains("Could not clear log: file busy", model.Status);
        Assert.Contains("latest 200 matching entries only", model.Status);
        Assert.Contains("3 entries dropped", model.Status);
    });

    [Theory]
    [InlineData(DebugLogClearStatus.Failed)]
    [InlineData(DebugLogClearStatus.Inactive)]
    public Task ClearFailureOrInactiveState_NeverClaimsSuccess(DebugLogClearStatus status) => RunAsync(async token =>
    {
        var logger = Logger(); logger.OnClear = () => new(status, Error: "fixture clear denied");
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher,
            (_, _, _) => Task.FromResult(Snapshot("last good body")));
        await model.RefreshAsync().WaitAsync(Timeout, token);
        await model.ClearAsync().WaitAsync(Timeout, token);
        Assert.DoesNotContain("completed", model.Status);
        Assert.Contains(status == DebugLogClearStatus.Failed ? "fixture clear denied" : "No active log", model.Status);
        Assert.Equal("last good body", model.Content);
    });

    [Fact]
    public Task UnloadDuringConfirmedClear_DoesNotCancelTheCommandOrPublishLateStatus() => RunAsync(async token =>
    {
        var entered = Signal();
        using var release = new ManualResetEventSlim();
        var logger = Logger();
        logger.OnClear = () =>
        {
            entered.TrySetResult();
            if (!release.Wait(Timeout)) throw new TimeoutException();
            return new(DebugLogClearStatus.Cleared);
        };
        using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher);
        var clear = model.ClearAsync();
        try
        {
            await entered.Task.WaitAsync(Timeout, token);
            model.Dispose();
        }
        finally { release.Set(); }
        await clear.WaitAsync(Timeout, token);
        Assert.Equal(1, logger.ClearCalls);
        Assert.DoesNotContain("completed", model.Status);
    });

    [Fact]
    public Task LogLimitStartsAtThe201stMatch() => RunAsync(async token =>
    {
        using var dir = new TempDir(create: true);
        var path = dir.File("limit.log");
        var errors = Enumerable.Range(1, 200).Select(i => DebugLogReaderTests.Entry("Error", $"marker-{i:D3}"));
        await File.WriteAllLinesAsync(path, errors.Append(DebugLogReaderTests.Entry("Information", "nonmatching")), token);
        using var model = new DebugLogViewModel(Logger(path), Dispatcher.CurrentDispatcher);
        await model.SelectLevel("Error");
        Assert.Contains("marker-001", model.Content);
        Assert.Contains("marker-200", model.Content);
        Assert.DoesNotContain("nonmatching", model.Content);
        Assert.DoesNotContain("latest 200 matching entries only", model.Status);
        Assert.DoesNotContain("open the log folder to view the full file", model.Status);

        await File.AppendAllLinesAsync(path, new[] { DebugLogReaderTests.Entry("Error", "marker-201") }, token);
        await model.RefreshAsync();
        Assert.Contains("latest 200 matching entries only", model.Status);
        Assert.DoesNotContain("marker-001", model.Content);
        Assert.Contains("marker-002", model.Content);
        Assert.Contains("marker-201", model.Content);
    });
}
