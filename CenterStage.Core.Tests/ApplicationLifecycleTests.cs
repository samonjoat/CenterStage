using System.Collections.Concurrent;
using System.IO;
using CenterStage.Core.Hooks;
using CenterStage.Core.Hotkeys;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using System.Drawing;

namespace CenterStage.Core.Tests;

public sealed class ApplicationLifecycleTests : IDisposable
{
    private readonly TempDir _dir = new();
    private SettingsService CreateSettings() => new(_dir.File("settings.json"));

    private static CenterStageApplication Create(SettingsService settings, Keyboard keyboard, Hotkeys hotkeys,
        Centering centering, MonitorFake monitor, Func<IntPtr>? foreground = null,
        Func<IntPtr, ManualWindowTarget?>? capture = null, TimeProvider? clock = null) => new(keyboard, hotkeys, centering, settings,
            new ApplicationExclusionService(), monitor, NullLogger<CenterStageApplication>.Instance,
            foreground ?? (() => new IntPtr(1)),
            capture ?? (window => new(new(window, 1, 1), new Rectangle(100, 100, 500, 400))), clock ?? new ManualClock());

    [Fact]
    public async Task FailedStart_UnsubscribesInput_AndRetryDoesNotDuplicateCallbacks()
    {
        using var settings = CreateSettings();
        var keyboard = new Keyboard { AllowInstall = false };
        var hotkeys = new Hotkeys();
        var centering = new Centering();
        var monitor = new MonitorFake();
        using var app = Create(settings, keyboard, hotkeys, centering, monitor);
        Assert.False(app.Start());
        Assert.False(app.IsRunning);
        Assert.Equal(0, keyboard.Subscribers);
        Assert.Equal(0, hotkeys.Subscribers);
        Assert.Equal(0, monitor.Starts);
        keyboard.AllowInstall = true;
        Assert.True(app.Start());
        hotkeys.Trigger();
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Single(centering.Calls);
        app.Stop();
        hotkeys.Trigger();
        monitor.Emit(new IntPtr(2));
        Assert.Single(centering.Calls);
        Assert.Equal(0, keyboard.Subscribers);
        Assert.Equal(0, hotkeys.Subscribers);
        Assert.True(app.Start());
        hotkeys.Trigger();
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, centering.Calls.Count);
    }

    [Fact]
    public void ThrowingHookInstall_DoesNotLeaveSubscriptionsBehind()
    {
        using var settings = CreateSettings();
        var keyboard = new Keyboard { ThrowInstall = true };
        var hotkeys = new Hotkeys();
        var monitor = new MonitorFake();
        using var app = Create(settings, keyboard, hotkeys, new Centering(), monitor);
        Assert.False(app.Start());
        Assert.Equal(0, keyboard.Subscribers);
        Assert.Equal(0, hotkeys.Subscribers);
        Assert.False(monitor.IsMonitoring);
        keyboard.ThrowInstall = false;
        Assert.True(app.Start());
    }

    [Fact]
    public void StopFailure_IsReported_AndDoesNotLeaveAnIncompleteStopLatch()
    {
        using var settings = CreateSettings();
        var keyboard = new Keyboard { ThrowUninstall = true };
        var monitor = new MonitorFake();
        using var app = Create(settings, keyboard, new Hotkeys(), new Centering(), monitor);
        Assert.True(app.Start());
        Assert.Throws<InvalidOperationException>(app.Stop);
        Assert.False(app.IsRunning);
        Assert.False(monitor.IsMonitoring);
        keyboard.ThrowUninstall = false;
        app.Stop();
    }

    [Fact]
    public void DisposeFailure_StillUnsubscribesControllerObservers()
    {
        using var settings = CreateSettings();
        var keyboard = new Keyboard { ThrowUninstall = true };
        var hotkeys = new Hotkeys();
        var monitor = new MonitorFake();
        var app = Create(settings, keyboard, hotkeys, new Centering(), monitor);
        Assert.True(app.Start());
        Assert.Throws<InvalidOperationException>(app.Dispose);
        Assert.Equal(0, monitor.Subscribers);
        Assert.Equal(0, hotkeys.Subscribers);
        Assert.Equal(0, keyboard.Subscribers);
        app.Dispose();
    }

    [Fact]
    public async Task Stop_WaitsForCurrentOperation_AndDoesNotCenterTheRestOfItsBatch()
    {
        var token = TestContext.Current.CancellationToken;
        using var settings = CreateSettings();
        var centering = new Centering();
        var monitor = new MonitorFake();
        using var app = Create(settings, new Keyboard(), new Hotkeys(), centering, monitor);
        Assert.True(app.Start());
        Task? stopped = null;
        var observedDrain = false;
        centering.Action = () =>
        {
            // Keep the first operation on this stack. Only Stop needs a separate thread.
            if (stopped != null) return;
            Thread? stoppingThread = null;
            monitor.OnWaitForIdle = () => Volatile.Write(ref stoppingThread, Thread.CurrentThread);
            stopped = Task.Factory.StartNew(app.Stop, token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            // The fake monitor never blocks and there is no manual work. After WaitForIdle
            // the only outstanding operation Stop has to wait for is this callback.
            observedDrain = SpinWait.SpinUntil(() => stopped.IsCompleted ||
                (Volatile.Read(ref stoppingThread) is { } thread &&
                 (thread.ThreadState & ThreadState.WaitSleepJoin) != 0), TimeSpan.FromSeconds(5)) && !stopped.IsCompleted;
        };

        monitor.Emit(new IntPtr(1), new IntPtr(2));
        Assert.NotNull(stopped);
        await stopped.WaitAsync(TimeSpan.FromSeconds(5), token);
        Assert.True(observedDrain, "Stop must wait for the active centering callback before returning.");
        Assert.False(app.IsRunning);
        Assert.False(monitor.IsMonitoring);
        Assert.Single(centering.Calls);
        Assert.Equal(0, centering.Disposals);
    }

    [Fact]
    public void StopFromOperation_IsReentrant_AndInvalidatesTheRemainingBatch()
    {
        using var settings = CreateSettings();
        var monitor = new MonitorFake();
        var centering = new Centering();
        using var app = Create(settings, new Keyboard(), new Hotkeys(), centering, monitor);
        centering.Action = app.Stop;
        Assert.True(app.Start());
        monitor.Emit(new IntPtr(1), new IntPtr(2));
        Assert.False(app.IsRunning);
        Assert.Single(centering.Calls);
    }

    [Fact]
    public async Task SettingsCanPauseMonitoring_ManualCenteringStillWorks_IncludingOwnProcessWindow()
    {
        using var settings = CreateSettings();
        var monitor = new MonitorFake();
        var hotkeys = new Hotkeys();
        var centering = new Centering();
        using var app = Create(settings, new Keyboard(), hotkeys, centering, monitor);
        Assert.True(app.Start());
        settings.UpdateSettings(value => value.AutoCenterNewWindows = false);
        Assert.False(monitor.IsMonitoring);
        monitor.Emit(new IntPtr(2));
        Assert.Empty(centering.Calls);
        hotkeys.Trigger();
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(Assert.Single(centering.Calls).Manual);
        settings.UpdateSettings(value => value.IsEnabled = false);
        hotkeys.Trigger();
        Assert.Single(centering.Calls);

        using var ownApp = Create(settings, new Keyboard(), hotkeys = new Hotkeys(), centering = new Centering(), new MonitorFake(),
            capture: window => new(new(window, (uint)Environment.ProcessId, 1), new Rectangle(100, 100, 720, 560)));
        settings.UpdateSettings(value => value.IsEnabled = true);
        Assert.True(ownApp.Start());
        hotkeys.Trigger();
        await ownApp.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(Assert.Single(centering.Calls).Manual);
    }

    [Fact]
    public void ContainerOwnsServices_ControllerOnlyStopsAndUnsubscribes()
    {
        using var settings = CreateSettings();
        var keyboard = new Keyboard();
        var hotkeys = new Hotkeys();
        var centering = new Centering();
        var monitor = new MonitorFake();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IKeyboardHook>(_ => keyboard);
        services.AddSingleton<IHotkeyDetector>(_ => hotkeys);
        services.AddSingleton<ICenteringService>(_ => centering);
        services.AddSingleton<IWindowMonitor>(_ => monitor);
        services.AddSingleton<ISettingsService>(_ => settings);
        services.AddSingleton<ApplicationExclusionService>();
        services.AddSingleton<CenterStageApplication>();
        using var provider = services.BuildServiceProvider();
        var app = provider.GetRequiredService<CenterStageApplication>();
        Assert.True(app.Start());
        app.Stop();
        app.Dispose();
        Assert.Equal(0, keyboard.Disposals);
        Assert.Equal(0, hotkeys.Disposals);
        Assert.Equal(0, centering.Disposals);
        Assert.Equal(0, monitor.Disposals);
        Assert.Equal(0, monitor.Subscribers);
        provider.Dispose();
        Assert.Equal(1, keyboard.Disposals);
        Assert.Equal(1, hotkeys.Disposals);
        Assert.Equal(1, centering.Disposals);
        Assert.Equal(1, monitor.Disposals);
    }

    [Fact]
    public async Task RapidAutoPauseResume_InvalidatesTheOldBatch_WithoutDisablingManualCentering()
    {
        using var settings = CreateSettings();
        var monitor = new MonitorFake();
        var hotkeys = new Hotkeys();
        var centering = new Centering();
        using var app = Create(settings, new Keyboard(), hotkeys, centering, monitor);
        centering.Action = () =>
        {
            if (centering.Calls.Count != 1) return;
            settings.UpdateSettings(value => value.AutoCenterNewWindows = false);
            settings.UpdateSettings(value => value.AutoCenterNewWindows = true);
        };
        Assert.True(app.Start());
        monitor.Emit(new IntPtr(1), new IntPtr(2));
        Assert.Single(centering.Calls);
        hotkeys.Trigger();
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, centering.Calls.Count);
        Assert.True(centering.Calls.Last().Manual);
    }

    [Fact]
    public async Task ManualRequests_CaptureForegroundBeforeDispatch_AndDoNotBlockTheProducer()
    {
        using var settings = CreateSettings();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var foreground = 1;
        var reads = 0;
        var hotkeys = new Hotkeys();
        var centering = new Centering();
        var monitor = new MonitorFake();
        centering.Action = () =>
        {
            Assert.Contains(monitor.Suppressed, identity => identity.Handle == centering.Calls.Last().Window);
            if (centering.Calls.Count != 1) return;
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
        };
        using var app = Create(settings, new Keyboard(), hotkeys, centering, monitor,
            foreground: () => { Interlocked.Increment(ref reads); return new IntPtr(Volatile.Read(ref foreground)); });
        Assert.True(app.Start());
        var producer = new Thread(() => { hotkeys.Trigger(); returned.TrySetResult(); }) { IsBackground = true };
        producer.Start();
        try
        {
            await returned.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Volatile.Write(ref foreground, 2); hotkeys.Trigger();
            Volatile.Write(ref foreground, 3);
        }
        finally { release.Set(); }
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(new[] { new IntPtr(1), new IntPtr(2) }, centering.Calls.Select(call => call.Window));
        Assert.Equal(2, reads);
        Assert.True(producer.Join(TimeSpan.FromSeconds(2)));
    }

    [Theory]
    [InlineData("bounds")]
    [InlineData("identity")]
    [InlineData("expired")]
    [InlineData("enabled_epoch")]
    public async Task QueuedManualRequest_DoesNotOverrideChangedOrExpiredIntent(string change)
    {
        using var settings = CreateSettings();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hotkeys = new Hotkeys();
        var centering = new Centering { Action = () =>
        { entered.TrySetResult(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException(); } };
        var foreground = 1;
        var second = new ManualWindowTarget(new(new IntPtr(2), 1, 1), new Rectangle(100, 100, 500, 400));
        var clock = new ManualClock();
        using var app = Create(settings, new Keyboard(), hotkeys, centering, new MonitorFake(), foreground: () => new IntPtr(foreground),
            capture: window => window == new IntPtr(2) ? second : new(new(window, 1, 1), new Rectangle(100, 100, 500, 400)), clock: clock);
        Assert.True(app.Start()); hotkeys.Trigger();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            foreground = 2; hotkeys.Trigger();
            if (change == "bounds") second = second with { Bounds = new Rectangle(200, 100, 500, 400) };
            if (change == "identity") second = second with { Identity = new(new IntPtr(2), 2, 2) };
            if (change == "expired") clock.Advance(3000);
            if (change == "enabled_epoch")
            {
                settings.UpdateSettings(value => value.IsEnabled = false);
                settings.UpdateSettings(value => value.IsEnabled = true);
            }
        }
        finally { release.Set(); }
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Single(centering.Calls);
    }

    [Fact]
    public async Task FullManualQueue_IsBounded_AndRejectsOverflowWithoutBlockingInput()
    {
        using var settings = CreateSettings();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hotkeys = new Hotkeys();
        var centering = new Centering();
        centering.Action = () =>
        {
            if (centering.Calls.Count != 1) return;
            entered.TrySetResult(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
        };
        var foreground = 1;
        using var app = Create(settings, new Keyboard(), hotkeys, centering, new MonitorFake(), foreground: () => new IntPtr(foreground));
        Assert.True(app.Start()); hotkeys.Trigger();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            for (foreground = 2; foreground <= 20; foreground++) hotkeys.Trigger();
            Assert.Equal(11, app.ManualRequestsDropped);
        }
        finally { release.Set(); }
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(Enumerable.Range(1, 9).Select(value => new IntPtr(value)), centering.Calls.Select(call => call.Window));
    }

    [Fact]
    public async Task TrayCenter_UsesCapturedWindowAndRejectsMovedReplacedOrPausedTargets()
    {
        using var settings = CreateSettings();
        var centering = new Centering();
        var identity = new WindowIdentity(new IntPtr(42), 1, 2);
        var target = new ManualWindowTarget(identity, new Rectangle(20, 30, 400, 300));
        using var app = Create(settings, new Keyboard(), new Hotkeys(), centering, new MonitorFake(),
            foreground: () => new IntPtr(10), capture: _ => target);
        Assert.True(app.Start());
        Assert.Null(app.PrepareTrayCenter(identity with { ProcessId = 5 }));
        var stale = Assert.IsType<Func<bool>>(app.PrepareTrayCenter(identity));
        target = target with { Bounds = new Rectangle(22, 30, 400, 300) };
        Assert.False(stale());
        Assert.True(app.PrepareTrayCenter(identity)!());
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(new IntPtr(42), Assert.Single(centering.Calls).Window);

        var pending = Assert.IsType<Func<bool>>(app.PrepareTrayCenter(identity));
        settings.UpdateSettings(s => s.IsEnabled = false);
        Assert.Null(app.PrepareTrayCenter(identity));
        settings.UpdateSettings(s => s.IsEnabled = true);
        Assert.False(pending());
        Assert.Single(centering.Calls);
    }

    [Fact]
    public async Task StopAndRestart_DrainsManualQueue_WithoutReplayingEarlierTargets()
    {
        using var settings = CreateSettings();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var uninstalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var keyboard = new Keyboard { Uninstalled = () => uninstalled.TrySetResult() };
        var hotkeys = new Hotkeys();
        var centering = new Centering();
        centering.Action = () =>
        {
            if (centering.Calls.Count != 1) return;
            entered.TrySetResult(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
        };
        var foreground = 1;
        using var app = Create(settings, keyboard, hotkeys, centering, new MonitorFake(), foreground: () => new IntPtr(foreground));
        Assert.True(app.Start()); hotkeys.Trigger();
        Task? stopped = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            foreground = 2; hotkeys.Trigger();
            stopped = Task.Run(app.Stop, TestContext.Current.CancellationToken);
            await uninstalled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        finally { release.Set(); }
        await stopped!.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Single(centering.Calls);
        Assert.True(app.Start()); foreground = 3; hotkeys.Trigger();
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(new[] { new IntPtr(1), new IntPtr(3) }, centering.Calls.Select(call => call.Window));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManualWorkCanStopOrDisposeItsController_WithoutWaitingOnItself(bool dispose)
    {
        using var settings = CreateSettings();
        var hotkeys = new Hotkeys();
        var centering = new Centering();
        using var app = Create(settings, new Keyboard(), hotkeys, centering, new MonitorFake());
        centering.Action = dispose ? app.Dispose : app.Stop;
        Assert.True(app.Start()); hotkeys.Trigger();
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await app.DisposalCompletion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(app.IsRunning);
        Assert.Single(centering.Calls);
    }

    [Theory]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public async Task ManualRequestAge_OnlyDiscardsWorkBeyondTwoSeconds(int ageMs, bool shouldRun)
    {
        using var settings = CreateSettings();
        var hotkeys = new Hotkeys();
        var centering = new Centering();
        using var app = Create(settings, new Keyboard(), hotkeys, centering, new MonitorFake(),
            clock: new ManualClock(ageMs));
        Assert.True(app.Start());
        hotkeys.Trigger();
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        if (shouldRun) Assert.True(Assert.Single(centering.Calls).Manual);
        else Assert.Empty(centering.Calls);
    }

    // Keep requests fresh unless the test advances time between enqueue and execution.
    private sealed class ManualClock(long stepMs = 0) : TimeProvider
    {
        private long _time;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Interlocked.Add(ref _time, stepMs);
        public void Advance(long milliseconds) => Interlocked.Add(ref _time, milliseconds);
    }

    [Fact]
    public async Task SelfDisposal_DefersOwnedProviderUntilTheCurrentManualOperationHasReturned()
    {
        using var settings = CreateSettings();
        var keyboard = new Keyboard();
        var hotkeys = new Hotkeys();
        var centering = new Centering();
        var monitor = new MonitorFake();
        var services = new ServiceCollection();
        services.AddSingleton<IKeyboardHook>(_ => keyboard);
        services.AddSingleton<IHotkeyDetector>(_ => hotkeys);
        services.AddSingleton<ICenteringService>(_ => centering);
        services.AddSingleton<IWindowMonitor>(_ => monitor);
        services.AddSingleton<CenterStageApplication>(sp => new CenterStageApplication(
            sp.GetRequiredService<IKeyboardHook>(), sp.GetRequiredService<IHotkeyDetector>(), sp.GetRequiredService<ICenteringService>(),
            settings, new ApplicationExclusionService(), sp.GetRequiredService<IWindowMonitor>(), NullLogger<CenterStageApplication>.Instance,
            () => new IntPtr(1), window => new(new(window, 1, 1), new Rectangle(100, 100, 500, 400)), new ManualClock()));
        using var provider = services.BuildServiceProvider();
        var app = CenterStageApplication.FromOwnedProvider(provider);
        var disposedInsideOperation = -1;
        var keyboardDisposedInsideOperation = -1;
        centering.Action = () =>
        {
            app.Dispose();
            disposedInsideOperation = centering.Disposals;
            keyboardDisposedInsideOperation = keyboard.Disposals;
        };
        Assert.True(app.Start()); hotkeys.Trigger();
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await app.DisposalCompletion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(0, disposedInsideOperation);
        Assert.Equal(0, keyboardDisposedInsideOperation);
        Assert.Equal(1, centering.Disposals);
        Assert.Equal(1, keyboard.Disposals);
        Assert.Equal(1, monitor.Disposals);
    }

    [Fact]
    public async Task RealDetector_CapturesOnRecognizingThread_AndWorkerLogsOnlyTheAction()
    {
        using var settings = CreateSettings();
        using var detector = new HotkeyDetector();
        var caller = Environment.CurrentManagedThreadId;
        var capturedOn = 0;
        var logger = new CapturingLogger<CenterStageApplication>();
        var centering = new Centering();
        using var app = new CenterStageApplication(new Keyboard(), detector, centering, settings,
            new ApplicationExclusionService(), new MonitorFake(), logger,
            () => { capturedOn = Environment.CurrentManagedThreadId; return new IntPtr(1); },
            window => new(new(window, 1, 1), new Rectangle(100, 100, 500, 400)), new ManualClock());
        Assert.True(app.Start());
        for (var press = 0; press < 3; press++)
        {
            detector.ProcessKeyEvent(0xA0, new IntPtr(0x0100), IntPtr.Zero);
            detector.ProcessKeyEvent(0xA0, new IntPtr(0x0101), IntPtr.Zero);
        }
        Assert.Equal(caller, capturedOn);
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(Assert.Single(centering.Calls).Manual);
        Assert.Equal("Manual centering requested", Assert.Single(logger.Messages));
    }

    [Fact]
    public void UnrelatedPreferenceChanges_PreserveHeldKeysAndPartialShortcut()
    {
        using var settings = CreateSettings();
        using var detector = new HotkeyDetector();
        var calls = 0;
        detector.HotkeyDetected += () => calls++;
        using var app = new CenterStageApplication(new Keyboard(), detector, new Centering(), settings,
            new ApplicationExclusionService(), new MonitorFake(), new CapturingLogger<CenterStageApplication>(), () => IntPtr.Zero);
        Assert.True(app.Start());
        void Tap() { detector.ProcessKeyEvent(0xA0, 0x100, 0); detector.ProcessKeyEvent(0xA0, 0x101, 0); }
        detector.ProcessKeyEvent(0xA2, 0x100, 0);
        settings.UpdateSettings(s => s.IsSidebarCollapsed = !s.IsSidebarCollapsed);
        Tap(); Tap(); Tap();
        Assert.Equal(0, calls);
        detector.ProcessKeyEvent(0xA2, 0x101, 0);
        Tap(); Tap();
        settings.UpdateSettings(s => s.ShowNotifications = !s.ShowNotifications);
        Tap();
        Assert.Equal(1, calls);
    }

    [Fact]
    public void CancelledReservation_DoesNotReachTheNativeMove_AndIsReportedAsUnattempted()
    {
        using var settings = CreateSettings();
        var monitor = new MonitorFake { ReservationValid = false };
        var centering = new Centering();
        using var app = Create(settings, new Keyboard(), new Hotkeys(), centering, monitor);
        Assert.True(app.Start());
        monitor.Emit(new IntPtr(1));
        Assert.Empty(centering.Calls);
        Assert.False(Assert.Single(monitor.Completions).Attempted);
    }

    private sealed class Keyboard : IKeyboardHook
    {
        private Action<int, IntPtr, IntPtr>? _handlers;
        public int Subscribers => _handlers?.GetInvocationList().Length ?? 0;
        public bool AllowInstall { get; set; } = true;
        public bool ThrowInstall { get; set; }
        public bool ThrowUninstall { get; set; }
        public Action? Uninstalled { get; set; }
        public bool IsHookInstalled { get; private set; }
        public int Disposals { get; private set; }
        public event Action<int, IntPtr, IntPtr> KeyboardEvent { add => _handlers += value; remove => _handlers -= value; }
        public bool InstallHook()
        {
            if (ThrowInstall) throw new InvalidOperationException("simulated hook install failure");
            return IsHookInstalled = AllowInstall;
        }
        public bool UninstallHook()
        {
            if (ThrowUninstall) throw new InvalidOperationException("simulated hook uninstall failure");
            IsHookInstalled = false;
            Uninstalled?.Invoke();
            return true;
        }
        public void Dispose() => Disposals++;
    }

    private sealed class Hotkeys : IHotkeyDetector
    {
        private Action? _handlers;
        public int Subscribers => _handlers?.GetInvocationList().Length ?? 0;
        public int Disposals { get; private set; }
        public TimeSpan Timeout { get; private set; }
        public event Action HotkeyDetected { add => _handlers += value; remove => _handlers -= value; }
        public void Trigger() => _handlers?.Invoke();
        public void SetTimeout(TimeSpan timeout) => Timeout = timeout;
        public void SetHotkey(string key) { }
        public void SetPressCount(int count) { }
        public void ProcessKeyEvent(int key, IntPtr message, IntPtr data) { }
        public void Dispose() => Disposals++;
    }

    private sealed class MonitorFake : IWindowMonitor
    {
        private EventHandler<List<IntPtr>>? _handlers;
        public int Subscribers => _handlers?.GetInvocationList().Length ?? 0;
        public int Starts { get; private set; }
        public int Disposals { get; private set; }
        public bool IsMonitoring { get; private set; }
        public string? DetectionError => null;
        public bool ReservationValid { get; set; } = true;
        public List<(bool Success, bool Attempted)> Completions { get; } = new();
        public ConcurrentQueue<WindowIdentity> Suppressed { get; } = new();
        public event Action? DetectionStateChanged { add { } remove { } }
        public CenteringReservation? TryReserve(IntPtr window) => IsMonitoring ? new(1, 1, new(window, 1, 1)) : null;
        public bool IsReservationCurrent(CenteringReservation reservation) => IsMonitoring && ReservationValid;
        public bool IsReservationActive(CenteringReservation reservation) => IsMonitoring && ReservationValid;
        public void SuppressAutomatic(WindowIdentity identity) => Suppressed.Enqueue(identity);
        public void Complete(CenteringReservation reservation, bool success, bool attempted) => Completions.Add((success, attempted));
        public event EventHandler<List<IntPtr>>? NewWindowsDetected { add => _handlers += value; remove => _handlers -= value; }
        public void Emit(params IntPtr[] handles) => _handlers?.Invoke(this, handles.ToList());
        public void StartMonitoring() { Starts++; IsMonitoring = true; }
        public void StopMonitoring() => IsMonitoring = false;
        public Action? OnWaitForIdle { get; set; }
        public void WaitForIdle() => OnWaitForIdle?.Invoke();
        public void Dispose() => Disposals++;
    }

    private sealed class Centering : ICenteringService
    {
        public ConcurrentQueue<(IntPtr Window, bool Manual)> Calls { get; } = new();
        public Action? Action { get; set; }
        public int Disposals { get; private set; }
        public bool CenterWindow(IntPtr handle, bool isManual = false) { Calls.Enqueue((handle, isManual)); Action?.Invoke(); return true; }
        public bool CenterWindowWhenValid(IntPtr handle, Func<bool> canMove) => canMove() && CenterWindow(handle);
        public CenteringOutcome CenterWindowGuarded(IntPtr handle, bool manual, Func<bool> canMove, Func<bool> active) =>
            !active() || !canMove() ? new(CenteringStatus.Canceled, false) :
            new(CenterWindow(handle, manual) ? CenteringStatus.Centered : CenteringStatus.Failed, true);
        public CenteringStatistics GetStats() => new();
        public void ResetStats() { }
        public event EventHandler? StatisticsChanged { add { } remove { } }
        public void Dispose() => Disposals++;
    }

    public void Dispose() => _dir.Dispose();
}
