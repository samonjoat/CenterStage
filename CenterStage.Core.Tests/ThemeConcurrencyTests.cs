using System.IO;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using Microsoft.Win32;

namespace CenterStage.Core.Tests;

public sealed class ThemeConcurrencyTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
    private SettingsService Settings(ThemeMode mode = ThemeMode.Light)
    {
        var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
        settings.UpdateSettings(value => value.Theme = mode);
        return settings;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ObserversCanReadThemeOnAnotherThread_WithoutStateOrPersistenceLocks(bool themeObserver)
    {
        using var settings = Settings();
        using var theme = new ThemeService(settings, () => false, false);
        var readCompleted = false;
        void Read()
        {
            // A busy test runner can starve a pooled task even when the state lock is free.
            var read = Task.Factory.StartNew(() => theme.CurrentMode, TestContext.Current.CancellationToken,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            readCompleted = read.Wait(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        }
        if (themeObserver) theme.ThemeChanged += (_, _) => Read();
        else settings.OnSettingsChanged += _ => Read();
        theme.ApplyTheme(ThemeMode.Dark);
        Assert.True(readCompleted, "Callbacks must run outside the theme state lock.");
        Assert.True(theme.IsDarkMode);
    }

    [Fact]
    public async Task SlowSystemProbe_CannotBlockOrOverwriteANewerExplicitPreference()
    {
        using var settings = Settings();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var theme = new ThemeService(settings, () =>
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return false;
        }, false);
        var old = Task.Run(() => theme.ApplyTheme(ThemeMode.System), TestContext.Current.CancellationToken);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await Task.Run(() => theme.ApplyTheme(ThemeMode.Dark), TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            Assert.Equal(ThemeMode.Dark, theme.CurrentMode);
            Assert.True(theme.IsDarkMode);
        }
        finally { release.Set(); }
        await old.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(ThemeMode.Dark, theme.CurrentMode);
        Assert.Equal(ThemeMode.Dark, settings.LoadSettings().Theme);
    }

    [Fact]
    public void FailedPersistence_DoesNotCommitThemeOrNotifySuccess()
    {
        using var settings = Settings();
        using var theme = new ThemeService(settings, () => false, false);
        var changes = 0;
        theme.ThemeChanged += (_, _) => changes++;
        using (var blocker = new FileStream(settings.SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => theme.ApplyTheme(ThemeMode.Dark));
        Assert.Equal(ThemeMode.Light, theme.CurrentMode);
        Assert.Equal(ThemeMode.Light, settings.LoadSettings().Theme);
        Assert.False(theme.IsDarkMode);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void FailingAndReentrantObservers_DoNotUndoCommittedStateOrSkipOtherObservers()
    {
        using var settings = Settings();
        using var theme = new ThemeService(settings, () => false, false);
        var received = 0;
        theme.ThemeChanged += (_, _) => throw new InvalidOperationException("fixture observer failure");
        theme.ThemeChanged += (_, _) =>
        {
            if (theme.CurrentMode == ThemeMode.Dark) theme.ApplyTheme(ThemeMode.Light);
        };
        theme.ThemeChanged += (_, _) => received++;
        theme.ApplyTheme(ThemeMode.Dark);
        Assert.Equal(2, received);
        Assert.Equal(ThemeMode.Light, theme.CurrentMode);
        Assert.Equal(ThemeMode.Light, settings.LoadSettings().Theme);
    }

    [Fact]
    public void SettingsUpdatesAndReset_RefreshModeEvenWhenEffectiveAppearanceDoesNotChange()
    {
        using var settings = Settings();
        using var theme = new ThemeService(settings, () => false, false);
        var received = 0;
        theme.ThemeChanged += (_, _) => received++;
        theme.ApplyTheme(ThemeMode.System);
        Assert.Equal(1, received);
        Assert.False(theme.IsDarkMode);
        settings.UpdateSettings(value => value.Theme = ThemeMode.Dark);
        Assert.True(theme.IsDarkMode);
        settings.ResetToDefaults();
        Assert.Equal(ThemeMode.System, theme.CurrentMode);
        Assert.False(theme.IsDarkMode);
        Assert.Equal(3, received);
    }

    [Fact]
    public void StartupProbeFailure_RetainsSystemPreference_AndAllowsExplicitTheme()
    {
        using var settings = Settings(ThemeMode.System);
        using var theme = new ThemeService(settings, () => throw new IOException("fixture probe failure"), false);
        Assert.Equal(ThemeMode.System, theme.CurrentMode);
        Assert.False(theme.IsDarkMode);
        theme.ApplyTheme(ThemeMode.Dark);
        Assert.True(theme.IsDarkMode);
    }

    [Fact]
    public void ProbeFailure_RetainsAppearance_AndARecoveryUpdatesIt()
    {
        using var settings = Settings(ThemeMode.Dark);
        var fail = true;
        using var theme = new ThemeService(settings, () => fail ? throw new IOException("fixture probe failure") : false, false);
        theme.ApplyTheme(ThemeMode.System);
        Assert.Equal(ThemeMode.System, theme.CurrentMode);
        Assert.True(theme.IsDarkMode);
        fail = false;
        theme.UpdateFromSystemTheme();
        Assert.False(theme.IsDarkMode);
    }

    [Fact]
    public async Task DisposeDuringProbe_SuppressesLateStateAndNotifications_AndRejectsNewWrites()
    {
        using var settings = Settings();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var theme = new ThemeService(settings, () =>
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return true;
        }, false);
        var changes = 0;
        theme.ThemeChanged += (_, _) => changes++;
        var pending = Task.Run(() => theme.ApplyTheme(ThemeMode.System), TestContext.Current.CancellationToken);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            theme.Dispose();
            Assert.Throws<ObjectDisposedException>(() => theme.ApplyTheme(ThemeMode.Dark));
        }
        finally { release.Set(); }
        await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        settings.UpdateSettings(value => value.Theme = ThemeMode.Dark);
        Assert.Equal(0, changes);
        Assert.Equal(ThemeMode.Light, theme.CurrentMode);
    }

    [Fact]
    public void Debounce_OldQueuedCallbackCannotCancelNewSignal_AndDisposalMakesCallbacksInert()
    {
        using var settings = Settings(ThemeMode.System);
        var clock = new Clock();
        var dark = false;
        var probes = 0;
        using var theme = new ThemeService(settings, () => { probes++; return dark; }, false, clock);
        dark = true;
        theme.NotifySystemPreferenceChanged(UserPreferenceCategory.General);
        clock.Advance(200);
        theme.NotifySystemPreferenceChanged(UserPreferenceCategory.Color);
        clock.Advance(100);
        clock.Timer!.FireStaleCallback();
        Assert.Equal(1, probes);
        clock.Advance(199);
        Assert.False(theme.IsDarkMode);
        clock.Advance(1);
        Assert.True(theme.IsDarkMode);
        Assert.Equal(2, probes);
        Assert.Equal(1, clock.TimersCreated);
        dark = false;
        theme.NotifySystemPreferenceChanged(UserPreferenceCategory.General);
        theme.Dispose();
        clock.Timer.FireStaleCallback();
        clock.Advance(300);
        Assert.Equal(2, probes);
        Assert.True(clock.Timer.Disposed);
    }

    private sealed class Clock : TimeProvider
    {
        private long _milliseconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _milliseconds;
        public TestTimer? Timer;
        public int TimersCreated;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        { TimersCreated++; return Timer = new(this, callback, state); }
        public void Advance(int milliseconds)
        {
            _milliseconds += milliseconds;
            if (Timer is { Disposed: false } timer && timer.Due <= _milliseconds)
            { timer.Due = long.MaxValue; timer.FireStaleCallback(); }
        }
        public sealed class TestTimer(Clock owner, TimerCallback callback, object? state) : ITimer
        {
            public long Due = long.MaxValue;
            public bool Disposed;
            public bool Change(TimeSpan dueTime, TimeSpan period)
            { Due = owner._milliseconds + (long)dueTime.TotalMilliseconds; return true; }
            public void FireStaleCallback() => callback(state);
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
