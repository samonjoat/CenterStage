using System.Collections.Concurrent;
using System.IO;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.WPF.Services;
using CenterStage.WPF.ViewModels;
using Microsoft.Extensions.Logging;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class DebugLogViewModelTests
{
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static DebugLogSnapshot Snapshot(string text) => new(text, 1, 1, 1, false);

    [Fact]
    public Task LimitedPreviewDirectsReadersToFolderAndOmitsZeroDrops() => WpfTestThread.Run(async () =>
    {
        using var model = new DebugLogViewModel(new LoggerStub(), Dispatcher.CurrentDispatcher, (_, _, _) =>
            Task.FromResult(new DebugLogSnapshot("preview", 201, 200, 200, false, DisplayLimited: true)));
        await model.RefreshAsync();
        Assert.DoesNotContain("entries dropped", model.Status);
        Assert.Contains("open the log folder to view the full file", model.Status);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task LazyRead_RunsOffUi_AndPublishesContentAndMetadataOnUi()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var logger = new LoggerStub { Error = "fixture warning", Dropped = 7 };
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
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.True(readerWasOffUi);
            Assert.False(loading.IsCompleted);
            Assert.Contains("Loading", model.Status);
            release.TrySetResult(Snapshot("loaded body"));
            await loading.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal("loaded body", model.Content);
            Assert.Contains("7 entries dropped", model.Status);
            Assert.Contains("fixture warning", model.Status);
        }, token);
    }

    [Fact]
    public Task FilterBurst_CoalescesPendingReads_AndCannotPublishAnOlderSelection()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var entered = Signal();
            var release = new TaskCompletionSource<DebugLogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            var levels = new ConcurrentQueue<LogLevel?>();
            using var model = new DebugLogViewModel(new LoggerStub(), Dispatcher.CurrentDispatcher, (_, level, _) =>
            {
                levels.Enqueue(level);
                if (level == LogLevel.Information) { entered.TrySetResult(); return release.Task; }
                return Task.FromResult(Snapshot(level.ToString()!));
            });
            var old = model.SelectLevel("Information");
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            var dropped = model.SelectLevel("Debug");
            var latest = model.SelectLevel("Error");
            release.TrySetResult(Snapshot("stale information"));
            await Task.WhenAll(old, dropped, latest).WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(new LogLevel?[] { LogLevel.Information, LogLevel.Error }, levels.ToArray());
            Assert.Equal("Error", model.Content);
            Assert.DoesNotContain("stale", model.Content);
        }, token);
    }

    [Fact]
    public Task ReadFailure_RemainsAnError_AndExplicitRefreshCanRecover()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var fail = true;
            using var model = new DebugLogViewModel(new LoggerStub(), Dispatcher.CurrentDispatcher,
                (_, _, _) => fail ? throw new IOException("fixture denied") : Task.FromResult(Snapshot("recovered")));
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Contains("Could not load", model.Status);
            Assert.DoesNotContain("refreshed", model.Status);
            fail = false;
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal("recovered", model.Content);
            Assert.DoesNotContain("Could not", model.Status);
        }, token);
    }

    [Fact]
    public Task FailedRefreshRemovesOldMessages()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var fail = false;
            using var model = new DebugLogViewModel(new LoggerStub(), Dispatcher.CurrentDispatcher,
                (_, _, _) => fail ? throw new IOException("fixture unavailable") : Task.FromResult(Snapshot("old message")));
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal("old message", model.Content);
            fail = true;
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Empty(model.Content);
            Assert.Contains("Could not load log: fixture unavailable", model.Status);
        }, token);
    }

    [Fact]
    public Task LateOldFileSuccessIsNeverShown()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var logger = new LoggerStub { Path = "old.log" };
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
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            logger.Path = "new.log";
            release.SetResult(Snapshot("old session"));
            await old.WaitAsync(TimeSpan.FromSeconds(5), token);
            await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.DoesNotContain("old session", published);
            Assert.Equal("new.log", model.DisplayPath);
            Assert.Equal("new session", model.Content);
        }, token);
    }

    [Fact]
    public Task SessionChangeDuringOldReadFailure_ReloadsTheActualCurrentSession()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var logger = new LoggerStub { Path = "old.log" };
            var entered = Signal();
            var release = new TaskCompletionSource<DebugLogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher, (path, _, _) =>
            {
                if (path == "old.log") { entered.TrySetResult(); return release.Task; }
                return Task.FromResult(Snapshot("new session"));
            });
            var old = model.RefreshAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            logger.Path = "new.log";
            release.TrySetException(new FileNotFoundException("old session disappeared"));
            await old.WaitAsync(TimeSpan.FromSeconds(5), token);
            await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal("new.log", model.LogFilePath);
            Assert.Equal("new session", model.Content);
            Assert.DoesNotContain("old session", model.Status);
        }, token);
    }

    [Fact]
    public Task DisposalDuringUncooperativeRead_SuppressesLateUpdatesAndDrainsRequests()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var entered = Signal();
            var release = new TaskCompletionSource<DebugLogSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var model = new DebugLogViewModel(new LoggerStub(), Dispatcher.CurrentDispatcher, (_, _, _) =>
            { entered.TrySetResult(); return release.Task; });
            var changes = 0;
            model.PropertyChanged += (_, _) => changes++;
            var pending = model.RefreshAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            model.Dispose();
            var afterDispose = changes;
            release.TrySetResult(Snapshot("must not publish"));
            await Task.WhenAll(pending, model.Completion).WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(afterDispose, changes);
            Assert.Empty(model.Content);
            Assert.False(model.CanClear);
            Assert.False(model.CanRefresh);
        }, token);
    }

    [Fact]
    public Task ClearDuringActiveRead_IsNotDropped_AndReloadsTheLatestFilterWithoutOldContent()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var logger = new LoggerStub();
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
            logger.Clear = () =>
            {
                clearEntered.TrySetResult();
                if (!clearRelease.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
                return new(DebugLogClearStatus.Cleared, logger.Path);
            };
            var initial = model.SelectLevel("Information");
            await readEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            var clear = model.ClearAsync();
            try
            {
                await clearEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
                Assert.False(model.CanClear);
                await model.SelectLevel("Error");
                oldRead.TrySetResult(Snapshot("old content"));
            }
            finally { clearRelease.Set(); oldRead.TrySetResult(Snapshot("old content")); }
            await Task.WhenAll(initial, clear).WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(1, logger.ClearCalls);
            Assert.Equal("after clear: Error", model.Content);
            Assert.Contains("clear completed", model.Status);
            Assert.False(publishedOld);
            Assert.True(model.CanClear);
        }, token);
    }

    [Theory]
    [InlineData(DebugLogClearStatus.Failed)]
    [InlineData(DebugLogClearStatus.Inactive)]
    public Task ClearFailureOrInactiveState_NeverClaimsSuccess(DebugLogClearStatus status)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var logger = new LoggerStub { Clear = () => new(status, Error: "fixture clear denied") };
            using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher,
                (_, _, _) => Task.FromResult(Snapshot("last good body")));
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            await model.ClearAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.DoesNotContain("completed", model.Status);
            Assert.Contains(status == DebugLogClearStatus.Failed ? "fixture clear denied" : "No active log", model.Status);
            Assert.Equal("last good body", model.Content);
        }, token);
    }

    [Fact]
    public Task UnloadDuringConfirmedClear_DoesNotCancelTheCommandOrPublishLateStatus()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var entered = Signal();
            using var release = new ManualResetEventSlim();
            var logger = new LoggerStub { Clear = () =>
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
                return new(DebugLogClearStatus.Cleared);
            } };
            using var model = new DebugLogViewModel(logger, Dispatcher.CurrentDispatcher);
            var clear = model.ClearAsync();
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
                model.Dispose();
            }
            finally { release.Set(); }
            await clear.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(1, logger.ClearCalls);
            Assert.DoesNotContain("completed", model.Status);
        }, token);
    }

    private sealed class LoggerStub : IDebugFileLogger
    {
        public string? Path = "fixture.log";
        public string? Error;
        public long Dropped;
        public int ClearCalls;
        public Func<DebugLogClearResult>? Clear;
        public bool IsEnabled => Path != null;
        public long DroppedMessageCount => Dropped;
        public string? LastError => Error;
        public string? EnableDebugLogging() => Path;
        public void DisableDebugLogging() => Path = null;
        public string? GetCurrentLogFilePath() => Path;
        public DebugLogClearResult ClearLogFile() { Interlocked.Increment(ref ClearCalls); return Clear?.Invoke() ?? new(DebugLogClearStatus.Cleared, Path); }
    }
}
