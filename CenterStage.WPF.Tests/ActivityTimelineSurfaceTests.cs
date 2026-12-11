using CenterStage.Core;
using CenterStage.Core.Models;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class ActivityTimelineSurfaceTests
{
    [Fact]
    public Task SelectedHourUpdatesInPlace() => WpfTestThread.Run(async () =>
    {
        var clock = new Clock();
        var hour = clock.Now.UtcDateTime.Date.AddHours(1);
        var stats = new CenteringStatistics();
        void Record(int minute) => stats.CenteringEvents.Add(new CenteringEvent
            { Timestamp = hour.AddMinutes(minute), WasSuccessful = true });
        Record(5);
        using var model = new StatisticsViewModel(stats, clock);
        var chart = new ActivityTimeline { DataContext = model };
        var window = new Window { Content = chart, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await model.LoadTimelineDataAsync(TimePeriod.Today);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var bars = Assert.IsType<System.Windows.Controls.ListBox>(chart.FindName("ActivityBars"));
            bars.SelectedIndex = 1;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var detail = Assert.Single(Assert.IsType<DockPanel>(chart.Content).Children.OfType<TextBlock>(),
                text => DockPanel.GetDock(text) == Dock.Bottom);
            Assert.Equal($"{hour:MMM d, h tt} (local)\n1 centering", detail.Text);
            Record(6);
            clock.AdvancePastThrottle();
            model.UpdateStats(stats);
            await model.PendingTimelineUpdate;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(1, bars.SelectedIndex);
            Assert.Equal($"{hour:MMM d, h tt} (local)\n2 centerings", detail.Text);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ChartExcludesUnsuccessfulAttempts() => WpfTestThread.Run(async () =>
    {
        var clock = new Clock();
        var day = clock.Now.UtcDateTime.Date;
        var stats = new CenteringStatistics();
        void Record(int minute, bool success) => stats.CenteringEvents.Add(new CenteringEvent
            { Timestamp = day.AddMinutes(minute), WasSuccessful = success });
        Record(5, false);
        Record(60, true);
        Record(61, true);
        using var model = new StatisticsViewModel(stats, clock);
        var chart = new ActivityTimeline { DataContext = model };
        var window = new Window { Content = chart, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await model.LoadTimelineDataAsync(TimePeriod.Today);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var bars = Assert.IsType<System.Windows.Controls.ListBox>(chart.FindName("ActivityBars"));
            string BarName(int hour) => FrameworkElementAutomationPeer.CreatePeerForElement(
                Assert.IsType<ListBoxItem>(bars.ItemContainerGenerator.ContainerFromIndex(hour)))!.GetName();
            Assert.EndsWith("\n0 centerings", BarName(0));
            Assert.EndsWith("\n2 centerings", BarName(1));
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ActivityBarsIdentifyTheirMeasure() => WpfTestThread.Run(async () =>
    {
        var chart = new ActivityTimeline();
        var window = new Window { Content = chart, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var bars = Assert.IsType<System.Windows.Controls.ListBox>(chart.FindName("ActivityBars"));
            Assert.Equal("Successful centerings by local time",
                FrameworkElementAutomationPeer.CreatePeerForElement(bars)!.GetName());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ActivityChartExplainsArrowKeyNavigation() => WpfTestThread.Run(async () =>
    {
        var chart = new ActivityTimeline();
        var window = new Window { Content = chart, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var bars = Assert.IsType<System.Windows.Controls.ListBox>(chart.FindName("ActivityBars"));
            Assert.Equal("Use arrow keys to inspect each time bucket.",
                FrameworkElementAutomationPeer.CreatePeerForElement(bars)!.GetHelpText());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task RealTimeline_BindsAllPeriods_ExposesBucketsAndHeights_AndUpdatesContrastColors()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var clock = new Clock();
            var stats = new CenteringStatistics();
            foreach (var minute in new[] { 0, 60, 61 })
                stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime.Date.AddMinutes(minute), WasSuccessful = true });
            using var model = new StatisticsViewModel(stats, clock);
            var chart = new ActivityTimeline { DataContext = model };
            var window = new System.Windows.Window { Content = chart, Width = 430, Height = 280, ShowActivated = false, ShowInTaskbar = false };
            window.SetResourceReference(System.Windows.Window.BackgroundProperty, "Surface.Card");
            try
            {
                window.Show();
                foreach (var pair in new[] { (TimePeriod.Today, 24), (TimePeriod.Week, 7), (TimePeriod.Month, 30) })
                {
                    await model.LoadTimelineDataAsync(pair.Item1);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var list = Assert.IsType<System.Windows.Controls.ListBox>(chart.FindName("ActivityBars"));
                    Assert.Equal(pair.Item2, list.Items.Count);
                    Assert.Equal(3, model.TimelineData.Sum(item => item.Count));
                    for (var index = 0; index < list.Items.Count; index++)
                    {
                        var item = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(index));
                        var name = FrameworkElementAutomationPeer.CreatePeerForElement(item)!.GetName();
                        Assert.Equal(model.TimelineData[index].TooltipText, name);
                        Assert.NotNull(item.FocusVisualStyle);
                        Assert.True(item.ActualWidth > 0);
                    }
                    list.SelectedIndex = 2;
                    var selected = list.SelectedItem;
                    clock.AdvancePastThrottle();
                    model.UpdateStats(stats);
                    await model.PendingTimelineUpdate;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Same(selected, list.SelectedItem);
                    if (pair.Item1 != TimePeriod.Today)
                        Assert.DoesNotContain("12 AM", ((TimelineDataPoint)selected).TooltipText);
                }
                await model.LoadTimelineDataAsync(TimePeriod.Today);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var bars = Descendants(chart).OfType<Border>().Where(item => item.Name == "ActivityBar").ToArray();
                Assert.Equal(24, bars.Length);
                Assert.Equal(75, bars[0].ActualHeight); Assert.Equal(150, bars[1].ActualHeight);
                Assert.Equal(2, model.ChartMaximum);
                Assert.Equal("3 successful centerings (local time)", model.TimelineSummary);
                chart.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri("/CenterStage;component/Themes/HighContrast.xaml", UriKind.Relative) });
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(SystemColors.WindowTextColor, Assert.IsType<SolidColorBrush>(bars[1].Background).Color);
                var bitmap = new RenderTargetBitmap(430, 280, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window); Assert.Equal(430, bitmap.PixelWidth);
                clock.AdvancePastThrottle();
                model.UpdateStats(new CenteringStatistics());
                await model.PendingTimelineUpdate;
                Assert.Equal(1, model.ChartMaximum);
                Assert.All(model.TimelineData, point => Assert.Equal(0, point.BarHeight));
                Assert.StartsWith("0 successful", model.TimelineSummary);
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact]
    public Task EmptyTopAppsMessageFollowsReport() => WpfTestThread.Run(async () =>
    {
        using var model = new StatisticsViewModel(new CenteringStatistics(), new Clock());
        var page = new StatisticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            page.DataContext = model;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var message = Assert.Single(Descendants(page).OfType<TextBlock>(),
                text => text.Text == "No centering activity recorded yet.");
            Assert.True(message.IsVisible);
            var report = new CenteringStatistics();
            report.ApplicationCounts["first.exe"] = 1;
            model.UpdateStats(report);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(message.IsVisible);
            model.UpdateStats(new CenteringStatistics());
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(message.IsVisible);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task TopAppRowsClearAndRepopulate() => WpfTestThread.Run(async () =>
    {
        var stats = new CenteringStatistics();
        stats.ApplicationCounts["first.exe"] = 4;
        stats.ApplicationCounts["second.exe"] = 2;
        using var model = new StatisticsViewModel(stats, new Clock());
        var page = new StatisticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            page.DataContext = model;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var rows = Assert.Single(Descendants(page).OfType<ItemsControl>(), control =>
                control.GetBindingExpression(ItemsControl.ItemsSourceProperty)?.ParentBinding.Path.Path == "TopApplications");
            string[] RowText() => Descendants(rows).OfType<TextBlock>()
                .Where(text => text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path is "AppName" or "Count")
                .Select(text => text.Text).ToArray();
            Assert.Equal(new[] { "First", "4", "Second", "2" }, RowText());
            model.UpdateStats(new CenteringStatistics());
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Empty(rows.Items);
            Assert.Empty(RowText());
            var fresh = new CenteringStatistics();
            fresh.ApplicationCounts["third.exe"] = 1;
            model.UpdateStats(fresh);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(new[] { "Third", "1" }, RowText());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task LastCenteringClearsOnEmptySnapshot() => WpfTestThread.Run(async () =>
    {
        var clock = new Clock();
        using var model = new StatisticsViewModel(new CenteringStatistics
        {
            LastCenteringTime = clock.Now.UtcDateTime
        }, clock);
        var page = new StatisticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            page.DataContext = model;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var value = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == "LastCentering");
            Assert.Equal(clock.Now.UtcDateTime.ToString("h:mm tt"), value.Text);
            model.UpdateStats(new CenteringStatistics());
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal("Never", value.Text);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task CenteringCardsShowTotalAndManualCounts() => WpfTestThread.Run(async () =>
    {
        var stats = new CenteringStatistics { TotalCenteringAttempts = 5, SuccessfulCenterings = 5, ManualCenteredWindows = 2 };
        using var model = new StatisticsViewModel(stats, new Clock());
        var page = new StatisticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            page.DataContext = model;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            TextBlock ValueFor(string label)
            {
                var caption = Assert.Single(Descendants(page).OfType<TextBlock>(), text => text.Text == label);
                var card = Assert.IsType<StackPanel>(caption.Parent);
                return Assert.Single(card.Children.OfType<TextBlock>(), text => text != caption);
            }
            var total = ValueFor("Windows Centered");
            var manual = ValueFor("Manual Centerings");
            Assert.Equal(("5", "2"), (total.Text, manual.Text));
            stats.TotalCenteringAttempts++;
            stats.SuccessfulCenterings++;
            model.UpdateStats(stats);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(("6", "2"), (total.Text, manual.Text));
            stats.TotalCenteringAttempts++;
            stats.SuccessfulCenterings++;
            stats.ManualCenteredWindows++;
            model.UpdateStats(stats);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(("7", "3"), (total.Text, manual.Text));
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task FailedAttemptsShowsOnlyFailures() => WpfTestThread.Run(async () =>
    {
        var stats = new CenteringStatistics { TotalCenteringAttempts = 7, SuccessfulCenterings = 5, FailedCenterings = 2 };
        using var model = new StatisticsViewModel(stats, new Clock());
        var page = new StatisticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            page.DataContext = model;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var caption = Assert.Single(Descendants(page).OfType<TextBlock>(), text => text.Text == "Failed Attempts");
            var card = Assert.IsType<StackPanel>(caption.Parent);
            var value = Assert.Single(card.Children.OfType<TextBlock>(), text => text != caption);
            Assert.Equal("2", value.Text);
            stats.TotalCenteringAttempts++;
            stats.FailedCenterings++;
            model.UpdateStats(stats);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal("3", value.Text);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ChartSummaryTextFollowsRange() => WpfTestThread.Run(async () =>
    {
        var clock = new Clock();
        var stats = new CenteringStatistics();
        foreach (var hoursAgo in new[] { 1, 24, 25 })
            stats.CenteringEvents.Add(new CenteringEvent
                { Timestamp = clock.Now.UtcDateTime.AddHours(-hoursAgo), WasSuccessful = true });
        using var model = new StatisticsViewModel(stats, clock);
        var chart = new ActivityTimeline { DataContext = model };
        var window = new Window { Content = chart, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            var summary = Assert.Single(Assert.IsType<DockPanel>(chart.Content).Children.OfType<TextBlock>(),
                text => DockPanel.GetDock(text) == Dock.Top);
            foreach (var (period, total) in new[] { (TimePeriod.Today, 1), (TimePeriod.Week, 3), (TimePeriod.Today, 1) })
            {
                await model.LoadTimelineDataAsync(period);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal($"{total} successful centerings (local time)", summary.Text);
            }
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ActivityHourCanBeSelectedThroughAutomation() => WpfTestThread.Run(async () =>
    {
        var clock = new Clock();
        var day = clock.Now.UtcDateTime.Date;
        var stats = new CenteringStatistics();
        foreach (var minute in new[] { 0, 60, 61 })
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = day.AddMinutes(minute), WasSuccessful = true });
        using var model = new StatisticsViewModel(stats, clock);
        var chart = new ActivityTimeline { DataContext = model };
        var window = new Window { Content = chart, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await model.LoadTimelineDataAsync(TimePeriod.Today);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var bars = Assert.IsType<System.Windows.Controls.ListBox>(chart.FindName("ActivityBars"));
            var items = FrameworkElementAutomationPeer.CreatePeerForElement(bars)!.GetChildren();
            var detail = Assert.Single(Assert.IsType<DockPanel>(chart.Content).Children.OfType<TextBlock>(),
                text => DockPanel.GetDock(text) == Dock.Bottom);
            foreach (var (hour, count) in new[] { (0, "1 centering"), (1, "2 centerings") })
            {
                var item = Assert.IsAssignableFrom<System.Windows.Automation.Provider.ISelectionItemProvider>(
                    items[hour].GetPattern(PatternInterface.SelectionItem));
                item.Select();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(item.IsSelected);
                Assert.Same(bars.Items[hour], Assert.Single(bars.SelectedItems.Cast<object>()));
                Assert.Equal($"{day.AddHours(hour):MMM d, h tt} (local)\n{count}", detail.Text);
            }
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ChartDetailsFollowSelectedBar() => WpfTestThread.Run(async () =>
    {
        var clock = new Clock();
        var day = clock.Now.UtcDateTime.Date;
        var stats = new CenteringStatistics();
        foreach (var minute in new[] { 0, 60, 61 })
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = day.AddMinutes(minute), WasSuccessful = true });
        using var model = new StatisticsViewModel(stats, clock);
        var chart = new ActivityTimeline { DataContext = model };
        var window = new Window { Content = chart, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await model.LoadTimelineDataAsync(TimePeriod.Today);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var bars = Assert.IsType<System.Windows.Controls.ListBox>(chart.FindName("ActivityBars"));
            var detail = Assert.Single(Assert.IsType<DockPanel>(chart.Content).Children.OfType<TextBlock>(),
                text => DockPanel.GetDock(text) == Dock.Bottom);
            foreach (var (hour, count) in new[] { (0, "1 centering"), (1, "2 centerings") })
            {
                bars.SelectedIndex = hour;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal($"{day.AddHours(hour):MMM d, h tt} (local)\n{count}", detail.Text);
            }
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task StatisticsSaveWarningFollowsRecovery() => WpfTestThread.Run(async () =>
    {
        const string warning = "Statistics could not be saved.";
        using var model = new StatisticsViewModel(new CenteringStatistics { PersistenceError = warning }, new Clock());
        var page = new StatisticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            page.DataContext = model;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var status = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                System.Windows.Automation.AutomationProperties.GetHelpText(text) == "Statistics persistence status");
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(status)!;
            Assert.Equal(warning, status.Text);
            Assert.Equal(warning, peer.GetName());
            model.UpdateStats(new CenteringStatistics());
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(string.Empty, status.Text);
            Assert.Equal(string.Empty, peer.GetName());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ChartRetryMessageFollowsRecovery() => WpfTestThread.Run(async () =>
    {
        var clock = new Clock();
        var stats = new CenteringStatistics();
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime, WasSuccessful = true });
        var attempts = 0;
        using var model = new StatisticsViewModel(stats, clock, (snapshot, period, now, zone, token) =>
            ++attempts == 1 ? throw new InvalidOperationException("Test refresh failure") :
                Task.FromResult(TimelineAggregation.Build(snapshot, period, now, zone, token)));
        var page = new StatisticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            page.DataContext = model;
            await model.LoadTimelineDataAsync(TimePeriod.Today);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var status = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                System.Windows.Automation.AutomationProperties.GetHelpText(text) == "Activity chart status");
            const string retry = "The activity chart could not be refreshed. Select a period to retry.";
            Assert.Equal(retry, status.Text);
            await model.LoadTimelineDataAsync(TimePeriod.Week);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var chart = Assert.Single(Descendants(page).OfType<ActivityTimeline>());
            Assert.Contains(Descendants(chart).OfType<TextBlock>(), text => text.Text == "1 successful centerings (local time)");
            Assert.Equal(string.Empty, status.Text);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ChartScaleFollowsBusiestHour() => WpfTestThread.Run(async () =>
    {
        var clock = new Clock();
        var stats = new CenteringStatistics();
        void AddSuccess(int minute) => stats.CenteringEvents.Add(new CenteringEvent
        { Timestamp = clock.Now.UtcDateTime.AddMinutes(-minute), WasSuccessful = true });
        AddSuccess(1);
        AddSuccess(2);
        using var model = new StatisticsViewModel(stats, clock);
        var chart = new ActivityTimeline { DataContext = model };
        var window = new Window { Content = chart, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await model.LoadTimelineDataAsync(TimePeriod.Today);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var scale = Assert.IsType<TextBlock>(chart.FindName("MaximumLabel"));
            Assert.Equal("2", scale.Text);
            AddSuccess(3);
            clock.AdvancePastThrottle();
            model.UpdateStats(stats);
            await model.PendingTimelineUpdate;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal("3", scale.Text);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task LastCenteringLabelTracksZoneChange() => WpfTestThread.Run(async () =>
    {
        static TimeZoneInfo Zone(int hours) => TimeZoneInfo.CreateCustomTimeZone(
            $"test-{hours}", TimeSpan.FromHours(hours), "Test zone", "Test zone");
        var clock = new Clock { Zone = Zone(1) };
        using var model = new StatisticsViewModel(new CenteringStatistics
            { LastCenteringTime = clock.Now.UtcDateTime }, clock);
        var page = new StatisticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            page.DataContext = model;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var value = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == "LastCentering");
            Assert.Equal("1:00 PM", value.Text);
            clock.Zone = Zone(2);
            model.RefreshCalendar();
            await model.PendingTimelineUpdate;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal("2:00 PM", value.Text);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; window.Close(); }
    }, TestContext.Current.CancellationToken);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index); yield return child;
            foreach (var item in Descendants(child)) yield return item;
        }
    }
    private sealed class Clock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Interlocked.Read(ref _timestamp);
        public void AdvancePastThrottle() => Interlocked.Add(ref _timestamp, 1001);
        public DateTimeOffset Now => new(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Utc;
        public override TimeZoneInfo LocalTimeZone => Zone;
    }
}
