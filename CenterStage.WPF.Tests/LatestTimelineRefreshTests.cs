using System.Collections.Concurrent;
using CenterStage.Core;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;

namespace CenterStage.WPF.Tests;

public sealed class LatestTimelineRefreshTests
{
    private static Task Dispatch(Action action) { action(); return Task.CompletedTask; }
    private static CenteringStatistics Snapshot(int value) => new() { SuccessfulCenterings = value };
    private static List<TimelineDataPoint> Points(int value) => new() { new() { Count = value } };
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task BurstDuringActiveWork_CoalescesToNewestSnapshot_AndSuppressesOldResult()
    {
        var entered = Signal();
        var release = Signal();
        var calls = new ConcurrentQueue<int>();
        var published = new ConcurrentQueue<int>();
        using var refresh = new LatestTimelineRefresh(TimeProvider.System, Dispatch,
            points => published.Enqueue(Assert.Single(points).Count), _ => { }, async (stats, _, _, _, _) =>
            {
                calls.Enqueue(stats.SuccessfulCenterings);
                if (stats.SuccessfulCenterings == 1) { entered.TrySetResult(); await release.Task; }
                return Points(stats.SuccessfulCenterings);
            });
        var first = refresh.Update(Snapshot(1), TimePeriod.Today, true);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var pending = Enumerable.Range(2, 99).Select(value => refresh.Update(Snapshot(value), TimePeriod.Week, true)).ToArray();
        release.TrySetResult();
        await Task.WhenAll(pending.Append(first)).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(new[] { 1, 100 }, calls.ToArray());
        Assert.Equal(100, Assert.Single(published));
    }

    [Fact]
    public async Task FinalUpdateInsideThrottleWindow_PublishesWithoutAnotherEvent()
    {
        var published = new ConcurrentQueue<int>();
        using var refresh = new LatestTimelineRefresh(TimeProvider.System, Dispatch,
            points => published.Enqueue(Assert.Single(points).Count), _ => { },
            (stats, _, _, _, _) => Task.FromResult(Points(stats.SuccessfulCenterings)));
        await refresh.Update(Snapshot(1), TimePeriod.Today, true).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await refresh.Update(Snapshot(2), TimePeriod.Today, false).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(new[] { 1, 2 }, published.ToArray());
    }

    [Fact]
    public async Task VersionIsCheckedInsideDispatch_SoAnAlreadyQueuedOldPublicationCannotOverwriteNewSelection()
    {
        var dispatched = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = Signal();
        var calls = 0;
        var published = new ConcurrentQueue<int>();
        using var refresh = new LatestTimelineRefresh(TimeProvider.System, async action =>
        {
            if (Interlocked.Increment(ref calls) == 1) { dispatched.TrySetResult(action); await release.Task; }
            else action();
        }, points => published.Enqueue(Assert.Single(points).Count), _ => { },
            (stats, _, _, _, _) => Task.FromResult(Points(stats.SuccessfulCenterings)));
        var old = refresh.Update(Snapshot(1), TimePeriod.Today, true);
        var oldPublication = await dispatched.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var latest = refresh.Update(Snapshot(7), TimePeriod.Week, true);
        oldPublication();
        release.TrySetResult();
        await Task.WhenAll(old, latest).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(7, Assert.Single(published));
    }

    [Fact]
    public async Task DisposeDuringUncooperativeBuild_DrainsRequestsWithoutLateUiPublication()
    {
        var entered = Signal();
        var release = Signal();
        var published = 0;
        using var refresh = new LatestTimelineRefresh(TimeProvider.System, Dispatch, _ => Interlocked.Increment(ref published), _ => { },
            async (_, _, _, _, _) => { entered.TrySetResult(); await release.Task; return Points(1); });
        var active = refresh.Update(Snapshot(1), TimePeriod.Today, true);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var pending = refresh.Update(Snapshot(2), TimePeriod.Month, true);
        refresh.Dispose();
        release.TrySetResult();
        await Task.WhenAll(active, pending, refresh.Completion).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(0, published);
    }

    [Fact]
    public async Task FailureRetainsGoodData_ExposesStatus_AndAllowsRetry()
    {
        var published = new ConcurrentQueue<int>();
        string? status = null;
        using var refresh = new LatestTimelineRefresh(TimeProvider.System, Dispatch,
            points => published.Enqueue(Assert.Single(points).Count), value => status = value,
            (stats, _, _, _, _) => stats.SuccessfulCenterings < 0 ? throw new InvalidOperationException("fixture") :
                Task.FromResult(Points(stats.SuccessfulCenterings)));
        await refresh.Update(Snapshot(1), TimePeriod.Today, true).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await refresh.Update(Snapshot(-1), TimePeriod.Today, true).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.NotNull(status);
        Assert.Equal(1, Assert.Single(published));
        await refresh.Update(Snapshot(2), TimePeriod.Today, true).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Null(status);
        Assert.Equal(new[] { 1, 2 }, published.ToArray());
    }
}
