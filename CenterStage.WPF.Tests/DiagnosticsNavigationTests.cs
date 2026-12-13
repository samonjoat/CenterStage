using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class DiagnosticsNavigationTests
{
    [Fact]
    public Task DirectLogsAndStatisticsTabs_ReleaseAndRecreateReadersAndRetainPeriod() =>
        WithMainWindowAsync(async (window, _) =>
        {
            Assert.Null(window.FindName("DiagnosticsNavButton"));
            var logsButton = Assert.IsType<Button>(window.FindName("LogsNavButton"));
            var statsButton = Assert.IsType<Button>(window.FindName("StatisticsNavButton"));
            var general = Assert.IsType<GeneralSettingsPage>(((ContentControl)window.FindName("PageContent")).Content);
            Assert.Null(general.FindName("EnableConsoleDiagnosticsSwitch"));
            var content = Assert.IsType<ContentControl>(window.FindName("PageContent"));
            Assert.IsType<Button>(window.FindName("ExclusionsNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Assert.IsType<ExclusionsPage>(content.Content);
            Assert.IsType<Button>(window.FindName("AboutNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Assert.IsType<AboutPage>(content.Content);
            logsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            var logs = Assert.IsType<DebugLogsPage>(content.Content);
            var oldReader = Assert.IsType<DebugLogViewModel>(logs.DataContext);
            Assert.Single(Descendants(logs).OfType<ToggleButton>(), toggle => toggle.Name == "FileLoggingSwitch");
            Assert.Null(logs.FindName("EnableConsoleDiagnosticsSwitch"));
            Rect Bounds(FrameworkElement element) => element.TransformToAncestor(logs).TransformBounds(new Rect(element.RenderSize));
            var filter = Bounds(Assert.IsType<ComboBox>(logs.FindName("LogLevelFilter")));
            Assert.Equal(16, filter.Left, 1);
            Assert.Equal(124, filter.Width, 1);
            double last = filter.Right;
            foreach (var label in new[] { "Copy", "Refresh", "Clear", "Folder" })
            {
                var button = Descendants(logs).OfType<Button>().Single(candidate => Equals(candidate.Content, label));
                var bounds = Bounds(button);
                Assert.True(bounds.Left > last);
                if (label != "Copy") Assert.Equal(6, bounds.Left - last, 1);
                Assert.InRange(Math.Abs(bounds.Top + bounds.Height / 2 - filter.Top - filter.Height / 2), 0, 1);
                last = bounds.Right;
            }
            Assert.Equal(16, logs.ActualWidth - last, 1);
            statsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            var statistics = Assert.IsType<StatisticsPage>(content.Content);
            var oldStatistics = Assert.IsType<StatisticsViewModel>(statistics.DataContext);
            await oldStatistics.PendingTimelineUpdate;
            Assert.IsType<ToggleButton>(statistics.FindName("WeekButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await oldStatistics.PendingTimelineUpdate;
            Assert.Equal(TimePeriod.Week, oldStatistics.SelectedTimePeriod);
            Assert.Equal(7, oldStatistics.TimelineData.Count);
            await oldReader.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Null(logs.DataContext);
            window.AboutNavButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            Assert.Null(statistics.DataContext);
            statsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            Assert.Same(statistics, content.Content);
            var replacementStatistics = Assert.IsType<StatisticsViewModel>(statistics.DataContext);
            Assert.NotSame(oldStatistics, replacementStatistics);
            await replacementStatistics.PendingTimelineUpdate;
            Assert.Equal(TimePeriod.Week, replacementStatistics.SelectedTimePeriod);
            Assert.Equal(7, replacementStatistics.TimelineData.Count);
            Assert.True(Assert.IsType<ToggleButton>(statistics.FindName("WeekButton")).IsChecked);
            Assert.False(Assert.IsType<ToggleButton>(statistics.FindName("TodayButton")).IsChecked);
            Assert.False(Assert.IsType<ToggleButton>(statistics.FindName("MonthButton")).IsChecked);
            logsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            Assert.Same(logs, content.Content);
            Assert.Null(statistics.DataContext);
            var replacementReader = Assert.IsType<DebugLogViewModel>(logs.DataContext);
            Assert.NotSame(oldReader, replacementReader);
            await replacementReader.PendingRead;

            Assert.IsType<Button>(window.FindName("GeneralNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Assert.Same(general, Assert.IsType<GeneralSettingsPage>(content.Content));
            Assert.Null(logs.DataContext);
            Assert.False(replacementReader.CanRefresh);
            await replacementReader.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            logsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            Assert.Same(logs, Assert.IsType<DebugLogsPage>(content.Content));
            var revisitedReader = Assert.IsType<DebugLogViewModel>(logs.DataContext);
            Assert.NotSame(replacementReader, revisitedReader);
            await revisitedReader.PendingRead;
            Assert.True(revisitedReader.CanRefresh);
        }, prepare: s => s.UpdateSettings(v => v.IsSidebarCollapsed = false));

    [Fact]
    public Task ActivityPeriodButtons_KeepOneSelectionMatchingTheModel() => ShowAsync<StatisticsPage>(async page =>
    {
        var token = TestContext.Current.CancellationToken;
        var model = Assert.IsType<StatisticsViewModel>(page.DataContext);
        Assert.Contains(Descendants(page).OfType<TextBlock>(), label => label.Text == "Chart period" && label.IsVisible);
        Assert.Contains(Descendants(page).OfType<TextBlock>(), label => label.Text == "Since last reset" && label.IsVisible);
        var periods = new[] { ("TodayButton", TimePeriod.Today, 24), ("WeekButton", TimePeriod.Week, 7), ("MonthButton", TimePeriod.Month, 30) };
        var buttons = periods.Select(p => Assert.IsType<ToggleButton>(page.FindName(p.Item1))).ToArray();
        var click = typeof(ToggleButton).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!;
        for (int i = 0; i < buttons.Length; i++)
        {
            for (int press = 0; press < 2; press++)
            {
                click.Invoke(buttons[i], null);
                await model.PendingTimelineUpdate.WaitAsync(TimeSpan.FromSeconds(5), token);
                Assert.Same(buttons[i], Assert.Single(buttons, button => button.IsChecked == true));
                Assert.Equal(periods[i].Item2, model.SelectedTimePeriod);
                Assert.Equal(periods[i].Item3, model.TimelineData.Count);
            }
        }
    }, offscreen: false);

    [Fact]
    public Task ActivityButtonsNameTheirFullTimeRanges() => ShowAsync<StatisticsPage>(page =>
    {
        foreach (var (id, name) in new[] { ("TodayButton", "Today, local time"),
            ("WeekButton", "7 Days, including today"), ("MonthButton", "30 Days, including today") })
            Assert.Equal(name, new ToggleButtonAutomationPeer(Assert.IsType<ToggleButton>(page.FindName(id))).GetName());
    });

    [Fact]
    public Task BothDiagnosticPagesExposePurposeAndHeading() => WithMainWindowAsync(async (window, _) =>
    {
        foreach (var button in new[] { window.StatisticsNavButton, window.LogsNavButton })
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            var page = Assert.IsAssignableFrom<FrameworkElement>(window.PageContent.Content);
            var title = page is DebugLogsPage ? page : Descendants(page).OfType<TextBlock>().Single(t => t.Text == "Statistics");
            Assert.Equal(Peer(button).GetName(), Peer(title).GetName());
            Assert.Equal(AutomationHeadingLevel.Level1, Peer(title).GetHeadingLevel());
        }
    });
}
