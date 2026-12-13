using CenterStage.Core.Hotkeys;

namespace CenterStage.Core.Tests;

public sealed class HotkeyGestureTests
{
    [Theory]
    [InlineData("Shift", 0x10)] [InlineData("Shift", 0xA0)] [InlineData("Shift", 0xA1)]
    [InlineData("Control", 0x11)] [InlineData("Control", 0xA2)] [InlineData("Control", 0xA3)]
    [InlineData("Alt", 0x12)] [InlineData("Alt", 0xA4)] [InlineData("Alt", 0xA5)]
    public void CompleteTaps_RecognizeConfiguredKey_OncePerSequence(string hotkey, int key)
    {
        var clock = new Clock(); using var detector = new HotkeyDetector(clock: clock);
        detector.SetHotkey(hotkey); detector.SetPressCount(2);
        var calls = 0; detector.HotkeyDetected += () => calls++;
        for (var index = 0; index < 4; index++) { Tap(detector, key, system: index % 2 == 0); clock.Advance(20); }
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData(500, 1)] [InlineData(501, 0)]
    public void TimeoutBoundary_UsesMonotonicTime_AndNeverReadsWallClock(int elapsed, int expected)
    {
        var clock = new Clock(); using var detector = new HotkeyDetector(clock: clock);
        detector.SetPressCount(2); var calls = 0; detector.HotkeyDetected += () => calls++;
        Tap(detector, 0xA0); clock.Advance(elapsed); Tap(detector, 0xA1);
        Assert.Equal(expected, calls);
    }

    [Fact]
    public void ReconfigurationStartsFreshInputEpoch_WithoutKeysReleasedWhileUnsubscribedStickingDown()
    {
        using var detector = new HotkeyDetector(); detector.SetPressCount(2);
        var calls = 0; detector.HotkeyDetected += () => calls++;
        Event(detector, 0x41, true); // A key-up can occur while the application hook is stopped.
        detector.SetTimeout(detector.Timeout); // Start reapplies settings; old physical state is no longer authoritative.
        Tap(detector, 0xA0); Tap(detector, 0xA1);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void AnotherKeyAlreadyHeld_BlocksModifierTapsUntilItIsReleased()
    {
        using var detector = new HotkeyDetector(); detector.SetPressCount(2);
        var calls = 0; detector.HotkeyDetected += () => calls++;
        Event(detector, 0x41, true); Tap(detector, 0xA0); Tap(detector, 0xA0);
        Assert.Equal(0, calls);
        Event(detector, 0x41, false); Tap(detector, 0xA0); Tap(detector, 0xA1);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void SwitchingToAnAlreadyHeldModifier_DoesNotLeaveAPermanentChordBlock()
    {
        using var detector = new HotkeyDetector(); detector.SetPressCount(2);
        var calls = 0; detector.HotkeyDetected += () => calls++;
        Event(detector, 0xA2, true); detector.SetHotkey("Control"); Event(detector, 0xA2, false);
        Tap(detector, 0xA2); Tap(detector, 0xA3); Assert.Equal(1, calls);
    }

    [Fact]
    public void RepeatOrUnmatchedRelease_DoesNotInventTaps_AndOverlapInvalidatesTheGesture()
    {
        using var detector = new HotkeyDetector(); detector.SetPressCount(2);
        var calls = 0; detector.HotkeyDetected += () => calls++;
        Event(detector, 0xA0, false); Event(detector, 0xA0, true); Event(detector, 0xA0, true); Event(detector, 0xA1, false);
        Event(detector, 0xA1, true); Event(detector, 0xA0, false); Event(detector, 0xA1, false);
        Tap(detector, 0xA0); Assert.Equal(0, calls); Tap(detector, 0xA1); Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("interruption")] [InlineData("key")] [InlineData("count")] [InlineData("timeout")] [InlineData("held")]
    public void InterruptedOrReconfiguredSequence_CannotUseEarlierTaps(string change)
    {
        var clock = new Clock(); using var detector = new HotkeyDetector(clock: clock);
        detector.SetPressCount(2); var calls = 0; detector.HotkeyDetected += () => calls++;
        Tap(detector, 0xA0);
        switch (change)
        {
            case "interruption": Event(detector, 0x41, true); Event(detector, 0x41, false); break;
            case "key": detector.SetHotkey("Control"); detector.SetHotkey("Shift"); break;
            case "count": detector.SetPressCount(2); break;
            case "timeout": detector.SetTimeout(TimeSpan.FromMilliseconds(500)); break;
            case "held": Event(detector, 0xA0, true); clock.Advance(501); Event(detector, 0xA0, false); break;
        }
        Tap(detector, 0xA0); Assert.Equal(0, calls); Tap(detector, 0xA1); Assert.Equal(1, calls);
    }

    [Fact]
    public void ChordAndConfigChangeWhileHeld_DoNotCountTheLaterRelease_AndDisposalStopsDelivery()
    {
        using var detector = new HotkeyDetector(); detector.SetPressCount(2);
        var calls = 0; detector.HotkeyDetected += () => calls++;
        Event(detector, 0xA0, true); Event(detector, 0x41, true); Event(detector, 0x41, false); Event(detector, 0xA0, false);
        Event(detector, 0xA0, true); detector.SetPressCount(2); Event(detector, 0xA0, false);
        Tap(detector, 0xA0); Assert.Equal(0, calls); detector.Dispose(); Tap(detector, 0xA1); Assert.Equal(0, calls);
        Assert.Throws<ObjectDisposedException>(() => detector.SetPressCount(3));
    }

    [Fact]
    public void SubscriberFailureAndReentrantConfiguration_DoNotHoldTheStateLockOrSuppressOtherSubscribers()
    {
        using var detector = new HotkeyDetector(); detector.SetPressCount(2);
        detector.HotkeyDetected += () => throw new InvalidOperationException("isolated fixture");
        var calls = 0;
        detector.HotkeyDetected += () =>
        {
            Assert.True(Task.Run(() => detector.SetPressCount(2)).Wait(TimeSpan.FromSeconds(2)));
            calls++;
        };
        Tap(detector, 0xA0); Tap(detector, 0xA0); Assert.Equal(1, calls);
    }

    [Fact]
    public void AltChordsAndInvalidPressCounts_AreRejectedCleanly()
    {
        using var detector = new HotkeyDetector();
        detector.Configure("Alt", 2, TimeSpan.FromMilliseconds(500));
        var calls = 0; detector.HotkeyDetected += () => calls++;
        // AltGr sends synthetic LControl + RMenu together; must not trigger Alt taps.
        Event(detector, 0xA2, true); Event(detector, 0xA5, true, system: true);
        Event(detector, 0xA5, false, system: true); Event(detector, 0xA2, false);
        Tap(detector, 0xA4, system: true);
        Assert.Equal(0, calls);
        Tap(detector, 0xA5, system: true);
        Assert.Equal(1, calls);

        Assert.Throws<ArgumentOutOfRangeException>(() => detector.SetPressCount(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => detector.SetPressCount(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => detector.Configure("Alt", 5, TimeSpan.FromMilliseconds(500)));
        Assert.Throws<ArgumentOutOfRangeException>(() => detector.SetHotkey("Meta"));
    }

    private static void Tap(HotkeyDetector detector, int key, bool system = false)
    { Event(detector, key, true, system); Event(detector, key, false, system); }
    private static void Event(HotkeyDetector detector, int key, bool down, bool system = false) =>
        detector.ProcessKeyEvent(key, (IntPtr)(system ? down ? 0x104 : 0x105 : down ? 0x100 : 0x101), IntPtr.Zero);
    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _ticks;
        public override DateTimeOffset GetUtcNow() => throw new InvalidOperationException("Gesture time must be monotonic");
        public void Advance(int milliseconds) => _ticks += milliseconds;
    }
}
