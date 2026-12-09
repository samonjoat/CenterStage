using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Services;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class ThemeDispatcherSubscriptionTests
{
    [Fact]
    public Task BackgroundSignals_ReturnWhileUiIsBusy_AndCoalesceLatestStateOnTheOwnerThread()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var theme = new ThemeStub();
            var dispatcher = Dispatcher.CurrentDispatcher;
            var calls = 0;
            var observed = false;
            using var subscription = new ThemeDispatcherSubscription(theme, dispatcher, () =>
            {
                Assert.True(dispatcher.CheckAccess());
                calls++;
                observed = theme.IsDarkMode;
            }, ex => throw new InvalidOperationException("Unexpected UI refresh error", ex));
            var producer = Task.Run(() =>
            {
                for (var i = 0; i < 100; i++) theme.Signal(i == 99);
            }, token);
            Assert.True(producer.Wait(TimeSpan.FromSeconds(2), token), "Theme producers must not synchronously wait on a busy dispatcher.");
            Assert.Equal(0, calls);
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.Equal(1, calls);
            Assert.True(observed);
        }, token);
    }

    [Fact]
    public Task Disposal_UnsubscribesAndInvalidatesAlreadyQueuedRefresh()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var theme = new ThemeStub();
            var calls = 0;
            using var subscription = new ThemeDispatcherSubscription(theme, Dispatcher.CurrentDispatcher,
                () => calls++, ex => throw ex);
            theme.Signal(true);
            subscription.Dispose();
            theme.Signal(false);
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.Equal(0, calls);
            Assert.Equal(0, theme.Subscribers);
        }, token);
    }

    [Fact]
    public Task RefreshFailure_IsReportedToOwner_AndLaterSignalsCanRetry()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var theme = new ThemeStub();
            var failure = new InvalidOperationException("fixture");
            Exception? observed = null;
            var fail = true;
            var refreshed = false;
            using var subscription = new ThemeDispatcherSubscription(theme, Dispatcher.CurrentDispatcher,
                () => { if (fail) throw failure; refreshed = true; }, ex => observed = ex);
            theme.Signal(true);
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.Same(failure, observed);
            fail = false;
            theme.Signal(false);
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.True(refreshed);
        }, token);
    }

    internal sealed class ThemeStub : IThemeService
    {
        private EventHandler? _changed;
        public int Subscribers => _changed?.GetInvocationList().Length ?? 0;
        public ThemeMode CurrentMode => IsDarkMode ? ThemeMode.Dark : ThemeMode.Light;
        public bool IsDarkMode { get; private set; }
        public event EventHandler? ThemeChanged { add => _changed += value; remove => _changed -= value; }
        public void Signal(bool dark) { IsDarkMode = dark; _changed?.Invoke(this, EventArgs.Empty); }
        public void ApplyTheme(ThemeMode mode) => Signal(mode == ThemeMode.Dark);
        public void UpdateFromSystemTheme() { }
    }
}
