using System.IO;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

public sealed class CoalescingStatsWriterTests
{
    [Fact]
    public async Task UpdatesDuringWrite_ProduceOnePendingSaveOfLatestState()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var written = new List<int>();
        var current = 9;
        using var writer = new CoalescingStatsWriter(() =>
        {
            written.Add(Volatile.Read(ref current));
            if (written.Count == 1)
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            }
        });
        writer.RequestSave();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            for (int i = 0; i < 10; i++) { Volatile.Write(ref current, i + 10); writer.RequestSave(); }
        }
        finally { release.Set(); }
        writer.Dispose();
        Assert.Equal(new[] { 9, 19 }, written);
        Assert.Throws<ObjectDisposedException>(writer.RequestSave);
    }

    [Fact]
    public async Task FailedWriteIsVisibleAndNextSaveCanRecover()
    {
        int calls = 0;
        using var writer = new CoalescingStatsWriter(() =>
        {
            if (Interlocked.Increment(ref calls) == 1) throw new IOException("simulated full disk");
        });
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        writer.ErrorChanged += () => failed.TrySetResult();
        writer.RequestSave();
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal("simulated full disk", writer.LastError);
        writer.RequestSave();
        writer.Dispose();
        Assert.Equal(2, calls);
        Assert.Null(writer.LastError);
    }

    [Fact]
    public void ShutdownDrainsAnAcceptedSave()
    {
        var saved = false;
        var writer = new CoalescingStatsWriter(() => saved = true);
        writer.RequestSave();
        writer.Dispose();
        Assert.True(saved);
    }
}
