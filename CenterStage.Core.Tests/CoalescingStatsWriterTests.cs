using System.IO;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

public sealed class CoalescingStatsWriterTests
{
    [Fact]
    public async Task Coalescing_PreservesResetBarrier_AndOwnsItsSnapshots()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var written = new List<int>();
        var calls = 0;
        var token = TestContext.Current.CancellationToken;
        using var writer = new CoalescingStatsWriter(stats =>
        {
            written.Add(stats.TotalCenteringAttempts);
            if (Interlocked.Increment(ref calls) == 1)
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(5), token)) throw new TimeoutException();
            }
        });

        _ = writer.Enqueue(new CenteringStatistics { TotalCenteringAttempts = 9 });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            var reset = writer.Enqueue(new CenteringStatistics(), waitForSave: true);
            var latest = new CenteringStatistics { TotalCenteringAttempts = 1 };
            var saved = writer.Enqueue(latest, waitForSave: true);
            latest.TotalCenteringAttempts = 999;
            Assert.False(reset.IsCompleted);
            release.Set();
            await reset.WaitAsync(TimeSpan.FromSeconds(5), token);
            await saved.WaitAsync(TimeSpan.FromSeconds(5), token);
        }
        finally { release.Set(); }
        writer.Dispose();
        Assert.Equal(new[] { 9, 1 }, written);
    }

    [Fact]
    public async Task FailedBarrier_IsReported_AndTheNextSaveCanRecover()
    {
        var calls = 0;
        using var writer = new CoalescingStatsWriter(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1) throw new IOException("simulated full disk");
        });
        var failed = writer.Enqueue(new CenteringStatistics(), waitForSave: true);
        await Assert.ThrowsAsync<IOException>(async () =>
            await failed.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal("simulated full disk", writer.LastError);

        await writer.Enqueue(new CenteringStatistics { TotalCenteringAttempts = 1 }, waitForSave: true)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Null(writer.LastError);
    }

    [Fact]
    public void Dispose_DrainsLatestAcceptedSnapshot_AndRejectsNewWork()
    {
        var last = -1;
        var writer = new CoalescingStatsWriter(stats => last = stats.TotalCenteringAttempts);
        for (var count = 0; count < 20; count++)
            writer.Enqueue(new CenteringStatistics { TotalCenteringAttempts = count });
        writer.Dispose();
        Assert.Equal(19, last);
        Assert.Throws<ObjectDisposedException>(() => { _ = writer.Enqueue(new CenteringStatistics()); });
    }
}
