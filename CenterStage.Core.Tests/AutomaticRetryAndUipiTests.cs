using System.Drawing;
using System.IO;
using CenterStage.Core.Hooks;
using CenterStage.Core.Hotkeys;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace CenterStage.Core.Tests;

public sealed class AutomaticRetryAndUipiTests
{
    [Fact]
    public async Task AutomaticAccessDenied_StopsWithoutRetryingOrRecordingFailure()
    {
        using var harness = new Harness((_, _) => new CenteringOutcome(CenteringStatus.Failed, true, 5), showNotifications: true);
        await harness.RunWindowAndDrainAsync(expectedAttempts: 1, extraCycles: 3);

        var stats = harness.Service.GetStats();
        Assert.Equal(1, harness.PlacementCalls);
        Assert.Equal(0, stats.TotalCenteringAttempts);
        Assert.Equal(0, stats.FailedCenterings);
        Assert.Equal(0, stats.SuccessfulCenterings);
        Assert.Empty(harness.Notifications.FailedReasons);
        Assert.Empty(harness.Notifications.SucceededApps);
    }

    [Fact]
    public void ManualAccessDenied_StillRecordsFailureAndNotifies()
    {
        using var harness = new Harness((_, _) => new CenteringOutcome(CenteringStatus.Failed, true, 5), showNotifications: true);
        var outcome = harness.Service.CenterWindowGuarded(new IntPtr(42), isManual: true, () => true, () => true);

        Assert.Equal(CenteringStatus.Failed, outcome.Status);
        Assert.Equal(5, outcome.NativeError);
        var stats = harness.Service.GetStats();
        Assert.Equal(1, stats.TotalCenteringAttempts);
        Assert.Equal(1, stats.FailedCenterings);
        Assert.Equal(0, stats.SuccessfulCenterings);
        Assert.Equal(new[] { "Access denied" }, harness.Notifications.FailedReasons);
    }

    [Fact]
    public async Task AutomaticInvalidHandle_StopsWithoutRetrying_AndRecordsSingleFailure()
    {
        using var harness = new Harness((_, _) => new CenteringOutcome(CenteringStatus.Failed, true, 1400), showNotifications: true);
        await harness.RunWindowAndDrainAsync(expectedAttempts: 1, extraCycles: 3);

        var stats = harness.Service.GetStats();
        Assert.Equal(1, harness.PlacementCalls);
        Assert.Equal(1, stats.TotalCenteringAttempts);
        Assert.Equal(1, stats.FailedCenterings);
        Assert.Equal(0, stats.SuccessfulCenterings);
        Assert.Single(harness.Notifications.FailedReasons);
    }

    [Theory]
    [InlineData(CenteringStatus.TimedOut, 1460)]
    [InlineData(CenteringStatus.Unresponsive, 1460)]
    public async Task AutomaticTransientFailureThenSuccess_RecordsOnlyOneSuccessAndNoFailure(CenteringStatus firstStatus, int firstError)
    {
        using var harness = new Harness((attempt, _) => attempt == 1
            ? new CenteringOutcome(firstStatus, true, firstError)
            : new CenteringOutcome(CenteringStatus.Centered, true), showNotifications: true);

        await harness.RunWindowAndDrainAsync(expectedAttempts: 2, extraCycles: 2);

        var stats = harness.Service.GetStats();
        Assert.Equal(2, harness.PlacementCalls);
        Assert.Equal(1, stats.TotalCenteringAttempts);
        Assert.Equal(1, stats.SuccessfulCenterings);
        Assert.Equal(1, stats.AutoCenteredWindows);
        Assert.Equal(0, stats.FailedCenterings);
        Assert.Empty(harness.Notifications.FailedReasons);
        Assert.Single(harness.Notifications.SucceededApps);
    }

    [Fact]
    public async Task AutomaticExhaustedRetries_RecordsSingleFinalFailure()
    {
        using var harness = new Harness((_, _) => new CenteringOutcome(CenteringStatus.TimedOut, true, 1460), showNotifications: true);
        await harness.RunWindowAndDrainAsync(expectedAttempts: 3, extraCycles: 2);

        var stats = harness.Service.GetStats();
        Assert.Equal(3, harness.PlacementCalls);
        Assert.Equal(1, stats.TotalCenteringAttempts);
        Assert.Equal(1, stats.FailedCenterings);
        Assert.Equal(0, stats.SuccessfulCenterings);
        Assert.Single(harness.Notifications.FailedReasons);
    }

    [Fact]
    public async Task AutomaticTransientFailure_InterruptedByUserMove_RecordsNoFailure()
    {
        WindowTestSignals? signals = null;
        var window = WindowTestSource.Window(handle: 77);
        using var harness = new Harness((_, _) =>
        {
            signals!.Emit(new(window.Identity.Handle, WindowSignalKind.MoveStarted, window.Identity.ThreadId));
            return new CenteringOutcome(CenteringStatus.TimedOut, true, 1460);
        }, showNotifications: true, window: window);
        signals = harness.Signals;

        await harness.RunWindowAndDrainAsync(expectedAttempts: 1, extraCycles: 3);

        var stats = harness.Service.GetStats();
        Assert.Equal(1, harness.PlacementCalls);
        Assert.Equal(0, stats.TotalCenteringAttempts);
        Assert.Equal(0, stats.FailedCenterings);
        Assert.Empty(harness.Notifications.FailedReasons);
    }

    private sealed class Harness : IDisposable
    {
        private readonly TempDir _dir = new(create: true);
        private readonly SettingsService _settings;
        private readonly WindowTestSource _source = new();
        private readonly ManualWindowClock _clock = new();
        private readonly WindowMonitor _monitor;
        private readonly CenterStageApplication _app;
        private readonly WindowObservation _window;
        private readonly TaskCompletionSource _attemptsReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _expectedAttempts = int.MaxValue;
        private int _placementCalls;

        public Harness(Func<int, IntPtr, CenteringOutcome> place, bool showNotifications = false, WindowObservation? window = null)
        {
            _window = window ?? WindowTestSource.Window(handle: 42);
            _settings = new SettingsService(_dir.File("settings.json"));
            _settings.UpdateSettings(s =>
            {
                s.IsEnabled = true;
                s.AutoCenterNewWindows = true;
                s.ShowNotifications = showNotifications;
            });
            Notifications = new RecordingNotifications();
            Service = new CenteringService(new StubBoundsService(), new FixedMonitorService(), new AllowedWindowState(), Notifications, _settings,
                placement: new DelegatePlacementService(handle =>
                {
                    var call = Interlocked.Increment(ref _placementCalls);
                    var result = place(call, handle);
                    if (call >= Volatile.Read(ref _expectedAttempts)) _attemptsReached.TrySetResult();
                    return result;
                }));
            Signals = new WindowTestSignals();
            _monitor = new WindowMonitor(_source, Signals, _settings.LoadSettings, TimeSpan.FromMinutes(1), _clock);
            _app = new CenterStageApplication(new StubKeyboardHook(), new StubHotkeyDetector(), Service, _settings,
                new ApplicationExclusionService(), _monitor, NullLogger<CenterStageApplication>.Instance);
        }

        public CenteringService Service { get; }
        public RecordingNotifications Notifications { get; }
        public WindowTestSignals Signals { get; }
        public int PlacementCalls => Volatile.Read(ref _placementCalls);

        public async Task RunWindowAndDrainAsync(int expectedAttempts, int extraCycles)
        {
            Volatile.Write(ref _expectedAttempts, expectedAttempts);
            TaskCompletionSource? nextCapture = null;
            _source.OnCapture = () =>
            {
                _clock.Advance(350);
                Interlocked.Exchange(ref nextCapture, null)?.TrySetResult();
                return Volatile.Read(ref _source.Current);
            };
            Assert.True(_app.Start());
            _source.Set(_window);
            Signals.Emit(new(_window.Identity.Handle, WindowSignalKind.Created));
            await _attemptsReached.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            // Drive extra reconciliation scans sequentially so Wake coalescing never drops a cycle,
            // guaranteeing CompleteAttempt finished and proving no unwanted retries occur.
            for (var i = 0; i < extraCycles; i++)
            {
                var captured = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref nextCapture, captured);
                Signals.Emit(new(_window.Identity.Handle, WindowSignalKind.Shown));
                await captured.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
            _app.Stop();
        }

        public void Dispose()
        {
            _app.Dispose();
            _monitor.Dispose();
            Signals.Dispose();
            Service.Dispose();
            _settings.Dispose();
            _dir.Dispose();
        }
    }
}
