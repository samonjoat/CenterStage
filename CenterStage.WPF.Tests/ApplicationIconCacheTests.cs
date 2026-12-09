using System.Collections.Concurrent;
using System.Reflection;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CenterStage.WPF.Services;

namespace CenterStage.WPF.Tests;

public sealed class ApplicationIconCacheTests
{
    internal static ImageSource Image()
    {
        var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255 }, 4);
        image.Freeze();
        return image;
    }

    [Fact]
    public async Task SameExecutable_CoalescesWork_AndOneCancelledWaiterDoesNotCancelOtherItems()
    {
        using var release = new ManualResetEventSlim();
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var expected = Image();
        using var cache = new ApplicationIconCache(_ =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return expected;
        });
        var first = cache.LoadAsync(" FIXTURE ", cancelled.Token);
        var second = cache.LoadAsync("fixture.exe", TestContext.Current.CancellationToken);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        }
        finally { release.Set(); }
        Assert.Same(expected, await second.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Same(expected, await cache.LoadAsync("FiXtUrE.exe", TestContext.Current.CancellationToken));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task LruBound_EvictsTheLeastRecentlyUsedResult()
    {
        var calls = new ConcurrentDictionary<string, int>();
        using var cache = new ApplicationIconCache(name => { calls.AddOrUpdate(name, 1, (_, value) => value + 1); return Image(); }, capacity: 2);
        foreach (var name in new[] { "a", "b", "a", "c", "b" })
            Assert.NotNull(await cache.LoadAsync(name, TestContext.Current.CancellationToken));
        Assert.Equal(1, calls["a.exe"]);
        Assert.Equal(2, calls["b.exe"]);
        Assert.Equal(1, calls["c.exe"]);
    }

    [Fact]
    public async Task MissingResult_IsCachedBriefly_ThenCanRecover()
    {
        var clock = new Clock();
        var calls = 0;
        using var cache = new ApplicationIconCache(_ => ++calls == 1 ? null : Image(), clock: clock);
        Assert.Null(await cache.LoadAsync("missing", TestContext.Current.CancellationToken));
        Assert.Null(await cache.LoadAsync("missing", TestContext.Current.CancellationToken));
        clock.Milliseconds = 60001;
        Assert.NotNull(await cache.LoadAsync("missing", TestContext.Current.CancellationToken));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task FullQueue_UsesTemporaryFallbackWithoutCachingTheOverload()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new ConcurrentQueue<string>();
        using var cache = new ApplicationIconCache(name =>
        {
            calls.Enqueue(name);
            if (name == "first.exe")
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            }
            return Image();
        }, workers: 1, queueCapacity: 1);
        var first = cache.LoadAsync("first", TestContext.Current.CancellationToken);
        Task<ImageSource?>? second = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            second = cache.LoadAsync("second", TestContext.Current.CancellationToken);
            Assert.Null(await cache.LoadAsync("third", TestContext.Current.CancellationToken));
        }
        finally { release.Set(); }
        await Task.WhenAll(first, second!).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.NotNull(await cache.LoadAsync("third", TestContext.Current.CancellationToken));
        Assert.Equal(new[] { "first.exe", "second.exe", "third.exe" }, calls.ToArray());
    }

    [Fact]
    public async Task Disposal_CompletesWaitersAndPreventsQueuedNativeWork()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var cache = new ApplicationIconCache(_ =>
        {
            Interlocked.Increment(ref calls); entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return Image();
        }, workers: 1);
        var first = cache.LoadAsync("first", TestContext.Current.CancellationToken);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            var second = cache.LoadAsync("second", TestContext.Current.CancellationToken);
            cache.Dispose();
            Assert.Null(await first);
            Assert.Null(await second);
        }
        finally { release.Set(); }
        await cache.Completion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void LocalJunction_UsesGenericIconWithoutFollowingIt()
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.Icons.");
        var target = root.CreateSubdirectory("owned");
        var link = Path.Combine(root.FullName, "link");
        try
        {
            var executable = typeof(ApplicationIconCacheTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(attribute => attribute.Key == "CenterStageHostPath").Value!;
            File.Copy(executable, Path.Combine(target.FullName, "fixture.exe"));
            using var junction = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c mklink /j link owned")
                { WorkingDirectory = root.FullName, UseShellExecute = false, CreateNoWindow = true })!;
            Assert.True(junction.WaitForExit(5000));
            Assert.Equal(0, junction.ExitCode);
            Assert.Null(NativeApplicationIcon.ExtractLocal(Path.Combine(link, "fixture.exe")));
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            root.Delete(true);
        }
    }

    [Fact]
    public async Task NativeExtraction_FromTheBuiltApplication_ProducesAFrozenUsableBitmap()
    {
        var executable = typeof(ApplicationIconCacheTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "CenterStageHostPath").Value!;
        var icon = await Task.Run(() => NativeApplicationIcon.ExtractLocal(executable), TestContext.Current.CancellationToken);
        var bitmap = Assert.IsAssignableFrom<BitmapSource>(icon);
        Assert.True(bitmap.IsFrozen);
        Assert.True(bitmap.PixelWidth > 0);
    }

    [Theory]
    [InlineData(@"\\untrusted.invalid\share\app.exe")]
    [InlineData(@"\\?\C:\app.exe")]
    [InlineData(@"C:relative.exe")]
    public void NonlocalOrRelativePaths_AreRejectedBeforeDriveOrFileAccess(string path)
    {
        Assert.False(NativeApplicationIcon.IsLocalPath(path, _ => throw new InvalidOperationException("Drive lookup was not expected")));
    }

    [Fact]
    public void NetworkDrive_IsRejectedWhileAFixedLocalDriveIsAccepted()
    {
        Assert.False(NativeApplicationIcon.IsLocalPath(@"Z:\app.exe", _ => DriveType.Network));
        Assert.True(NativeApplicationIcon.IsLocalPath(@"C:\app.exe", _ => DriveType.Fixed));
    }

    private sealed class Clock : TimeProvider
    {
        public long Milliseconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }
}
