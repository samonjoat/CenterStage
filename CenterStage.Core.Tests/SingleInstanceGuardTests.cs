using CenterStage.Core.Services;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Reflection;
using System.Collections.Concurrent;

namespace CenterStage.Core.Tests;

public sealed class SingleInstanceGuardTests
{
    private readonly ITestOutputHelper _output;
    public SingleInstanceGuardTests(ITestOutputHelper output) => _output = output;
    [Fact]
    public void WrongThreadDisposal_DoesNotDropOwnership_AndOwnerCanReleaseIdempotently()
    {
        var name = @"Local\CenterStage.Tests." + Guid.NewGuid().ToString("N");
        using var lifetime = new Mutex(false, name);
        using var owner = new SingleInstanceGuard(name);
        Assert.True(owner.IsOwner);
        using (var thread = RunOnThread(() =>
        {
            Assert.Throws<InvalidOperationException>(() => owner.Dispose());
            using var duplicate = new SingleInstanceGuard(name);
            Assert.False(duplicate.IsOwner);
        })) Assert.Equal(0u, WaitForSingleObject(thread, 5000));
        owner.Dispose(); owner.Dispose();
        using (var thread = RunOnThread(() =>
        {
            using var next = new SingleInstanceGuard(name);
            Assert.True(next.IsOwner); // Different thread: cannot pass through recursive ownership.
        })) Assert.Equal(0u, WaitForSingleObject(thread, 5000));
    }

    [Fact]
    public void SimultaneousProbes_AllowOneOwner_AndReleaseForTheNextRound()
    {
        const int rounds = 16, contenders = 8;
        var cancellation = TestContext.Current.CancellationToken;
        var name = @"Local\CenterStage.Tests." + Guid.NewGuid().ToString("N");
        using var lifetime = new Mutex(false, name);
        for (var round = 0; round < rounds; round++)
        {
            using var start = new ManualResetEventSlim(false);
            using var release = new ManualResetEventSlim(false);
            using var ready = new CountdownEvent(contenders);
            using var probed = new CountdownEvent(contenders);
            var failures = new ConcurrentQueue<Exception>();
            var owners = 0;
            var threads = Enumerable.Range(0, contenders).Select(_ => new Thread(() =>
            {
                var signaled = false;
                try
                {
                    ready.Signal(); Assert.True(start.Wait(TimeSpan.FromSeconds(5), cancellation));
                    using var guard = new SingleInstanceGuard(name);
                    if (guard.IsOwner) Interlocked.Increment(ref owners);
                    probed.Signal(); signaled = true;
                    Assert.True(release.Wait(TimeSpan.FromSeconds(5), cancellation)); // Keep the winner alive until every probe finished.
                }
                catch (Exception ex) { failures.Enqueue(ex); }
                finally { if (!signaled) probed.Signal(); }
            }) { IsBackground = true }).ToArray();
            try
            {
                foreach (var thread in threads) thread.Start();
                Assert.True(ready.Wait(TimeSpan.FromSeconds(5), cancellation));
                start.Set();
                Assert.True(probed.Wait(TimeSpan.FromSeconds(5), cancellation));
                Assert.Equal(1, owners);
            }
            finally
            {
                start.Set(); release.Set();
                foreach (var thread in threads) Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
            }
            Assert.Empty(failures);
            using var next = new SingleInstanceGuard(name);
            Assert.True(next.IsOwner);
        }
        _output.WriteLine($"{rounds} rounds × {contenders} competing threads: exactly one owner per round, followed by successful release/reacquisition.");
    }

    [Fact]
    public async Task ProcessExit_RejectsLiveOwner_ThenRecoversAbandonedOwnership()
    {
        const int trials = 32;
        var earlyManagedExits = 0;
        for (var trial = 0; trial < trials; trial++)
        {
            var name = @"Local\CenterStage.Tests." + Guid.NewGuid().ToString("N");
            using var lifetime = new Mutex(false, name);
            var file = typeof(SingleInstanceGuardTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(item => item.Key == "CenterStageNativeHostPath").Value!;
            using var process = Process.Start(new ProcessStartInfo(file)
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardInput = true, RedirectStandardOutput = true,
                ArgumentList = { "--abandon-mutex", name }
            })!;
            var processHandle = process.SafeHandle;
            try
            {
                var ready = await process.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask()
                    .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                var parts = ready!.Split('|');
                Assert.Equal(3, parts.Length);
                Assert.Equal("owned", parts[0]); Assert.Equal(process.Id.ToString(), parts[1]);
                using var ownerThread = OpenThread(0x100000, false, uint.Parse(parts[2]));
                Assert.False(ownerThread.IsInvalid);
                using (var duplicate = new SingleInstanceGuard(name)) Assert.False(duplicate.IsOwner);
                process.StandardInput.WriteLine("abandon"); process.StandardInput.Flush();
                await process.WaitForExitAsync(TestContext.Current.CancellationToken)
                    .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                Assert.Equal(0, process.ExitCode);
                var processState = WaitForProcess(processHandle, 0);
                var threadState = WaitForSingleObject(ownerThread, 0);
                if (processState == 0x102 || threadState == 0x102) earlyManagedExits++;
                // HasExited/WaitForExitAsync can observe an exit code; explicitly require kernel exit.
                // These are fixture exit barriers, not acquisition retries or production delays.
                Assert.Equal(0u, WaitForProcess(processHandle, 5000));
                Assert.Equal(0u, WaitForSingleObject(ownerThread, 5000));
                var apc = new PendingApc();
                using (apc)
                {
                    using var recovered = new SingleInstanceGuard(name); // Exactly one post-exit acquisition, with an APC queued.
                    Assert.True(recovered.IsOwner,
                        $"Trial {trial + 1}/{trials}; managed-exit process/thread state 0x{processState:X}/0x{threadState:X}; current native thread {GetCurrentThreadId()}");
                    Assert.Equal(0, apc.Calls);
                }
                Assert.Equal(1, apc.Calls);
            }
            finally
            {
                process.StandardInput.Close();
                if (!process.HasExited) { process.Kill(); Assert.True(process.WaitForExit(5000)); }
            }
        }
        _output.WriteLine($"{trials} independent process abandonments recovered on the first native-exit probe; early managed-exit observations: {earlyManagedExits}.");
    }

    [Fact]
    public void AnotherThreadCannotAcquire_AndOwnershipIsReleasedOnExit()
    {
        var name = @"Local\CenterStage.Tests." + Guid.NewGuid().ToString("N");
        using var first = new SingleInstanceGuard(name);
        Assert.True(first.IsOwner);
        var contenderOwned = true;
        using var thread = RunOnThread(() =>
        {
            using var contender = new SingleInstanceGuard(name);
            contenderOwned = contender.IsOwner;
        });
        Assert.False(contenderOwned);
        first.Dispose();
        using var next = new SingleInstanceGuard(name);
        Assert.True(next.IsOwner);
    }

    [Fact]
    public void AbandonedOwnership_CanBeRecovered()
    {
        var name = @"Local\CenterStage.Tests." + Guid.NewGuid().ToString("N");
        using var abandoned = new Mutex(false, name);
        using var thread = RunOnThread(() => Assert.True(abandoned.WaitOne(0)));
        // Managed Join has a TS_Dead fast path before native thread teardown completes.
        Assert.Equal(0u, WaitForSingleObject(thread, 5000));
        using var recovered = new SingleInstanceGuard(name);
        Assert.True(recovered.IsOwner);
    }

    [Fact]
    public void RecoveryStress_DistinguishesManagedJoinFromNativeExit_WithoutRetryingAcquisition()
    {
        var nativePending = 0; var immediateMisses = 0;
        for (var index = 0; index < 512; index++)
        {
            var name = @"Local\CenterStage.Tests." + Guid.NewGuid().ToString("N");
            using var abandoned = new Mutex(false, name);
            using var thread = RunOnThread(() => Assert.True(abandoned.WaitOne(0)));
            if (WaitForSingleObject(thread, 0) == 258) nativePending++;
            using (var immediate = new SingleInstanceGuard(name)) { if (!immediate.IsOwner) immediateMisses++; }
            Assert.Equal(0u, WaitForSingleObject(thread, 5000));
            using var recovered = new SingleInstanceGuard(name);
            Assert.True(recovered.IsOwner, $"Native-exit recovery failed at {index + 1}/512");
        }
        _output.WriteLine($"512 native-exit recoveries; Join-before-native-exit observations: {nativePending}; immediate zero-wait misses: {immediateMisses}");
    }

    private static SafeWaitHandle RunOnThread(Action action)
    {
        Exception? failure = null;
        SafeWaitHandle? nativeThread = null;
        var thread = new Thread(() =>
        {
            try
            {
                nativeThread = OpenThread(0x100000, false, GetCurrentThreadId());
                Assert.False(nativeThread.IsInvalid);
                action();
            }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "The isolated instance probe must finish");
        if (failure != null) { nativeThread?.Dispose(); throw failure; }
        return nativeThread!;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeWaitHandle OpenThread(uint access, bool inherit, uint threadId);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);
    [DllImport("kernel32.dll", EntryPoint = "WaitForSingleObject")]
    private static extern uint WaitForProcess(SafeProcessHandle handle, uint milliseconds);
}
