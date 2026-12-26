using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CenterStage.Core;
using CenterStage.Core.Models;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class ActivityTimelineSurfaceTests
{
    private static CenteringStatistics StatsAt(DateTime origin, params int[] minutes)
    {
        var stats = new CenteringStatistics();
        foreach (var minute in minutes)
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = origin.AddMinutes(minute), WasSuccessful = true });
        return stats;
    }

    [Fact]
    public Task SelectedHourOutlineMovesInHighContrast() =>
        WithTimelineAsync(new CenteringStatistics(), new FakeClock(), async (_, _, bars) =>
        {
            Assert.Equal(24, bars.Items.Count);
            foreach (var selected in new[] { 1, 2 })
            {
                bars.SelectedIndex = selected;
                await Idle();
                for (var hour = 0; hour < bars.Items.Count; hour++)
                {
                    var item = Assert.IsType<ListBoxItem>(bars.ItemContainerGenerator.ContainerFromIndex(hour));
                    var border = Assert.IsType<Border>(item.Template.FindName("Selection", item));
                    Assert.Equal(hour == selected ? SystemColors.WindowTextColor : Colors.Transparent,
                        Assert.IsType<SolidColorBrush>(border.BorderBrush).Color);
                }
            }
        }, themeName: "HighContrast");

    [Fact]
    public Task MovingAcrossFocusedBarsKeepsOneSelectionAndMatchingReadout() => RunAsync(async () =>
    {
        var clock = new FakeClock();
        using var model = new StatisticsViewModel(StatsAt(clock.Now.UtcDateTime.Date, 60, 120, 121), clock);
        var chart = new ActivityTimeline { DataContext = model };
        var window = CreateWindow(chart, offscreen: false, showActivated: true);
        try
        {
            window.Show();
            await model.LoadTimelineDataAsync(TimePeriod.Today);
            await Idle();
            var bars = chart.ActivityBars;
            var first = Assert.IsType<ListBoxItem>(bars.ItemContainerGenerator.ContainerFromIndex(1));
            var second = Assert.IsType<ListBoxItem>(bars.ItemContainerGenerator.ContainerFromIndex(2));
            Assert.True(first.Focus());
            first.IsSelected = true;
            Assert.Equal("01:00 · 1 window", chart.BucketReadout.Text);
            second.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                { RoutedEvent = Mouse.MouseEnterEvent });
            await Idle();
            Assert.True(second.IsSelected);
            Assert.False(first.IsSelected);
            Assert.Equal("02:00 · 2 windows", chart.BucketReadout.Text);
            Assert.True(second.IsKeyboardFocused);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task TabLeavesActivityBarsInOneStep() => RunAsync(async () =>
    {
        using var model = new StatisticsViewModel(new CenteringStatistics(), new FakeClock());
        var chart = new ActivityTimeline { DataContext = model };
        var before = new Button();
        var after = new Button();
        var window = CreateWindow(new StackPanel { Children = { before, chart, after } }, offscreen: false, showActivated: true);
        try
        {
            window.Show();
            await model.LoadTimelineDataAsync(TimePeriod.Today);
            await Idle();
            var bars = Assert.IsType<ListBox>(chart.FindName("ActivityBars"));
            var next = new TraversalRequest(FocusNavigationDirection.Next);
            Assert.True(before.Focus());
            Assert.True(before.MoveFocus(next));
            Assert.True(bars.IsKeyboardFocusWithin);
            var current = Assert.IsAssignableFrom<UIElement>(Keyboard.FocusedElement);
            Assert.True(current.MoveFocus(next));
            Assert.True(after.IsKeyboardFocused, "One Tab from the hours must reach the following button.");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ActivityBarToolTipsIdentifyTheirHour()
    {
        var clock = new FakeClock();
        var day = clock.Now.UtcDateTime.Date;
        return WithTimelineAsync(StatsAt(day, 60, 120, 121), clock, (_, _, bars) =>
        {
            var first = Assert.IsType<ListBoxItem>(bars.ItemContainerGenerator.ContainerFromIndex(1));
            var second = Assert.IsType<ListBoxItem>(bars.ItemContainerGenerator.ContainerFromIndex(2));
            Assert.False(first.IsSelected);
            Assert.False(second.IsSelected);
            Assert.Equal($"{day.AddHours(1):MMM d, h tt} (local)\n1 centering", first.ToolTip);
            Assert.Equal($"{day.AddHours(2):MMM d, h tt} (local)\n2 centerings", second.ToolTip);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task DailyHourCaptionsMatchBarPositions() =>
        WithTimelineAsync(new CenteringStatistics(), new FakeClock(), (chart, _, bars) =>
        {
            Assert.Equal(24, bars.Items.Count);
            Assert.Equal("00:00", chart.StartLabel.Text);
            Assert.Equal("12:00", chart.MiddleLabel.Text);
            Assert.Equal("23:00", chart.EndLabel.Text);
            Assert.Equal(12, bars.SelectedIndex);
            Assert.Equal("12:00 · 0 windows", chart.BucketReadout.Text);
            Assert.True(chart.StartLabel.TranslatePoint(new Point(), chart).X < chart.MiddleLabel.TranslatePoint(new Point(), chart).X);
            Assert.True(chart.MiddleLabel.TranslatePoint(new Point(), chart).X < chart.EndLabel.TranslatePoint(new Point(), chart).X);
            return Task.CompletedTask;
        });

    [Fact]
    public Task SelectedHourUpdatesInPlace()
    {
        var clock = new FakeClock();
        var hour = clock.Now.UtcDateTime.Date.AddHours(1);
        var stats = StatsAt(hour, 5);
        return WithTimelineAsync(stats, clock, async (chart, model, bars) =>
        {
            bars.SelectedIndex = 1;
            await Idle();
            var detail = chart.BucketReadout;
            Assert.Equal("01:00 · 1 window", detail.Text);
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = hour.AddMinutes(6), WasSuccessful = true });
            clock.AdvancePastThrottle();
            model.UpdateStats(stats);
            await model.PendingTimelineUpdate;
            await Idle();
            Assert.Equal(1, bars.SelectedIndex);
            Assert.Equal("01:00 · 2 windows", detail.Text);
        });
    }

    [Fact]
    public Task ChartExcludesUnsuccessfulAttempts()
    {
        var clock = new FakeClock();
        var day = clock.Now.UtcDateTime.Date;
        var stats = StatsAt(day, 60, 61);
        stats.CenteringEvents.Add(new CenteringEvent { Timestamp = day.AddMinutes(5), WasSuccessful = false });
        return WithTimelineAsync(stats, clock, (_, _, bars) =>
        {
            string BarName(int hour) => Peer(Assert.IsType<ListBoxItem>(bars.ItemContainerGenerator.ContainerFromIndex(hour))).GetName();
            Assert.EndsWith("\n0 centerings", BarName(0));
            Assert.EndsWith("\n2 centerings", BarName(1));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task ActivityBarsIdentifyTheirMeasure() => ShowAsync<ActivityTimeline>(chart =>
        Assert.Equal("Successful centerings by local time",
            Peer(Assert.IsType<ListBox>(chart.FindName("ActivityBars"))).GetName()));

    [Fact]
    public Task ActivityChartExplainsArrowKeyNavigation() => ShowAsync<ActivityTimeline>(chart =>
        Assert.Equal("Use arrow keys to inspect each time bucket.",
            Peer(Assert.IsType<ListBox>(chart.FindName("ActivityBars"))).GetHelpText()));

    [Fact]
    public Task RealTimeline_BindsAllPeriods_ExposesBucketsAndHeights_AndUpdatesContrastColors() => RunAsync(async () =>
    {
        var clock = new FakeClock();
        var stats = StatsAt(clock.Now.UtcDateTime.Date, 0, 60, 61);
        using var model = new StatisticsViewModel(stats, clock);
        var chart = new ActivityTimeline { DataContext = model };
        var window = CreateWindow(chart, 430, 280, offscreen: false);
        window.SetResourceReference(Window.BackgroundProperty, "Surface.Card");
        try
        {
            window.Show();
            foreach (var (period, expectedCount) in new[] { (TimePeriod.Today, 24), (TimePeriod.Week, 7), (TimePeriod.Month, 30) })
            {
                await model.LoadTimelineDataAsync(period);
                await Idle();
                var list = Assert.IsType<ListBox>(chart.FindName("ActivityBars"));
                Assert.Equal(expectedCount, list.Items.Count);
                Assert.Equal(3, model.TimelineData.Sum(item => item.Count));
                for (var index = 0; index < list.Items.Count; index++)
                {
                    var item = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(index));
                    Assert.Equal(model.TimelineData[index].TooltipText, Peer(item).GetName());
                    Assert.NotNull(item.FocusVisualStyle);
                    Assert.True(item.ActualWidth > 0);
                }
                list.SelectedIndex = 2;
                var selected = list.SelectedItem;
                clock.AdvancePastThrottle();
                model.UpdateStats(stats);
                await model.PendingTimelineUpdate;
                await Idle();
                Assert.Same(selected, list.SelectedItem);
                if (period != TimePeriod.Today)
                    Assert.DoesNotContain("12 AM", ((TimelineDataPoint)selected).TooltipText);
            }
            await model.LoadTimelineDataAsync(TimePeriod.Today);
            await Idle();
            var bars = Descendants(chart).OfType<Border>().Where(item => item.Name == "ActivityBar").ToArray();
            Assert.Equal(24, bars.Length);
            Assert.Equal(74, bars[0].ActualHeight); Assert.Equal(148, bars[1].ActualHeight);
            Assert.All(bars.Skip(2), bar => Assert.Equal(0, bar.ActualHeight));
            Assert.Equal(2, model.ChartMaximum);
            Assert.Equal("3 successful centerings (local time)", model.TimelineSummary);
            chart.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri("/CenterStage;component/Themes/HighContrast.xaml", UriKind.Relative) });
            await Idle();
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
    });

    [Fact]
    public Task HighContrastRankingBarKeepsEmptyTrackDistinctFromFilledPart() => RunAsync(async () =>
    {
        var stats = new CenteringStatistics();
        stats.ApplicationCounts["one.exe"] = 4;
        stats.ApplicationCounts["two.exe"] = 1;
        using var model = new StatisticsViewModel(stats, new FakeClock());
        await WithStatisticsPageAsync(model, async page =>
        {
            page.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri("/CenterStage;component/Themes/HighContrast.xaml", UriKind.Relative) });
            await Idle();
            var progress = Assert.Single(Descendants(page).OfType<ProgressBar>(), bar => bar.Value == 25);
            var track = Assert.IsType<Grid>(progress.Template.FindName("PART_Track", progress));
            var fill = Assert.IsType<Border>(progress.Template.FindName("PART_Indicator", progress));
            var empty = Assert.Single(track.Children.OfType<Border>(), b => b != fill);
            Assert.Equal(track.ActualWidth / 4, fill.ActualWidth, 4);
            Assert.Equal(SystemColors.WindowColor, Assert.IsType<SolidColorBrush>(empty.Background).Color);
            Assert.Equal(SystemColors.WindowTextColor, Assert.IsType<SolidColorBrush>(fill.Background).Color);
            Assert.Equal(SystemColors.WindowTextColor, Assert.IsType<SolidColorBrush>(empty.BorderBrush).Color);
        });
    });

    [Fact]
    public Task EmptyTopAppsMessageFollowsReport() => RunAsync(async () =>
    {
        using var model = new StatisticsViewModel(new CenteringStatistics(), new FakeClock());
        await WithStatisticsPageAsync(model, async page =>
        {
            var message = Assert.Single(Descendants(page).OfType<TextBlock>(), text => text.Text == "No centering activity recorded yet.");
            Assert.True(message.IsVisible);
            var report = new CenteringStatistics();
            report.ApplicationCounts["first.exe"] = 1;
            model.UpdateStats(report);
            await Idle();
            Assert.False(message.IsVisible);
            model.UpdateStats(new CenteringStatistics());
            await Idle();
            Assert.True(message.IsVisible);
        });
    });

    [Fact]
    public Task MissingApplicationCountsDoNotImplyNoActivity() => RunAsync(async () =>
    {
        using var model = new StatisticsViewModel(new CenteringStatistics(), new FakeClock());
        await WithStatisticsPageAsync(model, async page =>
        {
            var message = Assert.Single(Descendants(page).OfType<TextBlock>(), text => text.Text == "No centering activity recorded yet.");
            foreach (var report in new[]
            {
                new CenteringStatistics { TotalCenteringAttempts = 1, SuccessfulCenterings = 1 },
                new CenteringStatistics { TotalCenteringAttempts = 1, FailedCenterings = 1 },
                new CenteringStatistics { LastCenteringTime = new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc) },
                new CenteringStatistics { PersistenceError = "Statistics unavailable." }
            })
            {
                model.UpdateStats(report);
                await Idle();
                Assert.True(message.IsVisible);
                Assert.Equal("No application counts available.", message.Text);
            }
            model.UpdateStats(new CenteringStatistics());
            await Idle();
            Assert.Equal("No centering activity recorded yet.", message.Text);
        });
    });

    [Fact]
    public Task TopAppTooltipsKeepDistinctFullNames() => RunAsync(async () =>
    {
        const string prefix = "Shared workspace document editing application ";
        var stats = new CenteringStatistics();
        stats.ApplicationCounts[prefix + "east.exe"] = 4;
        stats.ApplicationCounts[prefix + "west.exe"] = 2;
        using var model = new StatisticsViewModel(stats, new FakeClock());
        await WithStatisticsPageAsync(model, page =>
        {
            var names = Descendants(page).OfType<TextBlock>().Where(text =>
                text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == "AppName").ToArray();
            Assert.Equal(2, names.Length);
            Assert.Equal(new[] { prefix + "east", prefix + "west" },
                names.Select(name => Assert.IsType<string>(name.ToolTip)).ToArray());
            return Task.CompletedTask;
        });
    });

    [Fact]
    public Task TopAppRowsClearAndRepopulate() => RunAsync(async () =>
    {
        var stats = new CenteringStatistics();
        stats.ApplicationCounts["first.exe"] = 4;
        stats.ApplicationCounts["second.exe"] = 2;
        using var model = new StatisticsViewModel(stats, new FakeClock());
        await WithStatisticsPageAsync(model, async page =>
        {
            var rows = Assert.Single(Descendants(page).OfType<ItemsControl>(), control =>
                control.GetBindingExpression(ItemsControl.ItemsSourceProperty)?.ParentBinding.Path.Path == "TopApplications");
            string[] RowText() => Descendants(rows).OfType<TextBlock>()
                .Where(text => text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path is "AppName" or "Count")
                .Select(text => text.Text).ToArray();
            Assert.Equal(new[] { "First", "4", "Second", "2" }, RowText());
            model.UpdateStats(new CenteringStatistics());
            await Idle();
            Assert.Empty(rows.Items);
            Assert.Empty(RowText());
            var fresh = new CenteringStatistics();
            fresh.ApplicationCounts["third.exe"] = 1;
            model.UpdateStats(fresh);
            await Idle();
            Assert.Equal(new[] { "Third", "1" }, RowText());
        });
    });

    [Fact]
    public Task LastCenteringClearsOnEmptySnapshot() => RunAsync(async () =>
    {
        var clock = new FakeClock();
        using var model = new StatisticsViewModel(new CenteringStatistics { LastCenteringTime = clock.Now.UtcDateTime }, clock);
        await WithStatisticsPageAsync(model, async page =>
        {
            var value = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == "LastCentering");
            Assert.Equal(clock.Now.UtcDateTime.ToString("h:mm tt"), value.Text);
            Assert.Equal(clock.Now.UtcDateTime.ToString("MMM d, yyyy, h:mm tt"), Assert.IsType<string>(value.ToolTip));
            model.UpdateStats(new CenteringStatistics());
            await Idle();
            Assert.Equal("Never", value.Text);
            Assert.Equal("No windows centered yet.", Assert.IsType<string>(value.ToolTip));
        });
    });

    [Fact]
    public Task ManualAutoHelpAccountsForCenteringsWithoutARecordedMethod() => RunAsync(async () =>
    {
        var stats = new CenteringStatistics
        {
            TotalCenteringAttempts = 9, SuccessfulCenterings = 9, ManualCenteredWindows = 3, AutoCenteredWindows = 4
        };
        using var model = new StatisticsViewModel(stats, new FakeClock());
        await WithStatisticsPageAsync(model, async page =>
        {
            var caption = Assert.Single(Descendants(page).OfType<TextBlock>(), text => text.Text == "Manual / Auto");
            var value = Assert.Single(Assert.IsType<StackPanel>(caption.Parent).Children.OfType<TextBlock>(), text => text != caption);
            Assert.Equal("3 / 4", value.Text);
            const string expected = "Manual: 3. Automatic: 4. Method not recorded: 2.";
            Assert.Equal(expected, value.ToolTip);
            Assert.Equal(expected, System.Windows.Automation.AutomationProperties.GetHelpText(value));
            stats.AutoCenteredWindows = 6;
            model.UpdateStats(stats);
            await Idle();
            Assert.Equal("Manual: 3. Automatic: 6.", value.ToolTip);
        });
    });

    [Fact]
    public Task CenteringCardsShowTotalAndManualCounts() => RunAsync(async () =>
    {
        var stats = new CenteringStatistics { TotalCenteringAttempts = 5, SuccessfulCenterings = 5, ManualCenteredWindows = 2, AutoCenteredWindows = 3 };
        using var model = new StatisticsViewModel(stats, new FakeClock());
        await WithStatisticsPageAsync(model, async page =>
        {
            TextBlock ValueFor(string label)
            {
                var caption = Assert.Single(Descendants(page).OfType<TextBlock>(), text => text.Text == label);
                return Assert.Single(Assert.IsType<StackPanel>(caption.Parent).Children.OfType<TextBlock>(), text => text != caption);
            }
            var total = ValueFor("Total Centered");
            var manual = ValueFor("Manual / Auto");
            Assert.Equal(("5", "2 / 3"), (total.Text, manual.Text));
            stats.TotalCenteringAttempts++; stats.SuccessfulCenterings++; stats.AutoCenteredWindows++;
            model.UpdateStats(stats); await Idle();
            Assert.Equal(("6", "2 / 4"), (total.Text, manual.Text));
            stats.TotalCenteringAttempts++; stats.SuccessfulCenterings++; stats.ManualCenteredWindows++;
            model.UpdateStats(stats); await Idle();
            Assert.Equal(("7", "3 / 4"), (total.Text, manual.Text));
        });
    });

    [Fact]
    public Task SuccessHelpExplainsAttemptsWithoutRecordedOutcomes() => RunAsync(async () =>
    {
        var stats = new CenteringStatistics { TotalCenteringAttempts = 12, SuccessfulCenterings = 9, FailedCenterings = 2 };
        using var model = new StatisticsViewModel(stats, new FakeClock());
        await WithStatisticsPageAsync(model, async page =>
        {
            var caption = Assert.Single(Descendants(page).OfType<TextBlock>(), text => text.Text == "Success Rate");
            var value = Assert.Single(Assert.IsType<StackPanel>(caption.Parent).Children.OfType<TextBlock>(), text => text != caption);
            const string expected = "75.0% (2 failed). 9 of 12 attempts succeeded. Missing outcomes: 1.";
            Assert.Equal(expected, value.ToolTip);
            Assert.Equal(expected, System.Windows.Automation.AutomationProperties.GetHelpText(value));
            stats.FailedCenterings = 3;
            model.UpdateStats(stats);
            await Idle();
            Assert.Equal("75.0% (3 failed)", value.ToolTip);
        });
    });

    [Fact]
    public Task FailedAttemptsShowsOnlyFailures() => RunAsync(async () =>
    {
        var stats = new CenteringStatistics { TotalCenteringAttempts = 7, SuccessfulCenterings = 5, FailedCenterings = 2 };
        using var model = new StatisticsViewModel(stats, new FakeClock());
        await WithStatisticsPageAsync(model, async page =>
        {
            var caption = Assert.Single(Descendants(page).OfType<TextBlock>(), text => text.Text == "Success Rate");
            var value = Assert.Single(Assert.IsType<StackPanel>(caption.Parent).Children.OfType<TextBlock>(), text => text != caption);
            Assert.Equal("71.4% (2 failed)", value.ToolTip);
            stats.TotalCenteringAttempts++; stats.FailedCenterings++;
            model.UpdateStats(stats); await Idle();
            Assert.Equal("62.5% (3 failed)", value.ToolTip);
        });
    });

    [Fact]
    public Task ChartSummaryTextFollowsRange()
    {
        var clock = new FakeClock();
        var stats = new CenteringStatistics();
        foreach (var hoursAgo in new[] { 1, 24, 25 })
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime.AddHours(-hoursAgo), WasSuccessful = true });
        return WithTimelineAsync(stats, clock, async (chart, model, _) =>
        {
            var summary = chart.ChartTitle;
            foreach (var (period, total) in new[] { (TimePeriod.Today, 1), (TimePeriod.Week, 3), (TimePeriod.Today, 1) })
            {
                await model.LoadTimelineDataAsync(period);
                await Idle();
                Assert.Equal($"{total} successful centerings (local time)", summary.ToolTip);
            }
        });
    }

    [Fact]
    public Task ActivityHourCanBeSelectedThroughAutomation()
    {
        var clock = new FakeClock();
        var day = clock.Now.UtcDateTime.Date;
        return WithTimelineAsync(StatsAt(day, 0, 60, 61), clock, async (chart, _, bars) =>
        {
            var items = Peer(bars).GetChildren();
            var detail = chart.BucketReadout;
            foreach (var (hour, count) in new[] { (0, "1 window"), (1, "2 windows") })
            {
                var item = Assert.IsAssignableFrom<ISelectionItemProvider>(items[hour].GetPattern(PatternInterface.SelectionItem));
                item.Select();
                await Idle();
                Assert.True(item.IsSelected);
                Assert.Same(bars.Items[hour], Assert.Single(bars.SelectedItems.Cast<object>()));
                Assert.Equal($"{hour:00}:00 · {count}", detail.Text);
            }
        });
    }

    [Fact]
    public Task ChartDetailsFollowSelectedBar()
    {
        var clock = new FakeClock();
        var day = clock.Now.UtcDateTime.Date;
        return WithTimelineAsync(StatsAt(day, 0, 60, 61), clock, async (chart, _, bars) =>
        {
            var detail = chart.BucketReadout;
            foreach (var (hour, count) in new[] { (0, "1 window"), (1, "2 windows") })
            {
                bars.SelectedIndex = hour;
                await Idle();
                Assert.Equal($"{hour:00}:00 · {count}", detail.Text);
            }
        });
    }

    [Fact]
    public Task StatisticsSaveWarningFollowsRecovery() => RunAsync(async () =>
    {
        const string warning = "Statistics could not be saved.";
        using var model = new StatisticsViewModel(new CenteringStatistics { PersistenceError = warning }, new FakeClock());
        await WithStatisticsPageAsync(model, async page =>
        {
            var status = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                AutomationProperties.GetHelpText(text) == "Statistics persistence status");
            var peer = Peer(status);
            Assert.Equal(warning, status.Text);
            Assert.Equal(warning, peer.GetName());
            model.UpdateStats(new CenteringStatistics());
            await Idle();
            Assert.Equal(string.Empty, status.Text);
            Assert.Equal(string.Empty, peer.GetName());
        });
    });

    [Fact]
    public Task ChartRetryMessageFollowsRecovery() => RunAsync(async () =>
    {
        var clock = new FakeClock();
        var stats = StatsAt(clock.Now.UtcDateTime, 0);
        var attempts = 0;
        using var model = new StatisticsViewModel(stats, clock, (snapshot, period, now, zone, token) =>
            ++attempts == 1 ? throw new InvalidOperationException("Test refresh failure") :
                Task.FromResult(TimelineAggregation.Build(snapshot, period, now, zone, token)));
        await WithStatisticsPageAsync(model, async page =>
        {
            await model.LoadTimelineDataAsync(TimePeriod.Today);
            await Idle();
            var status = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                AutomationProperties.GetHelpText(text) == "Activity chart status");
            Assert.Equal("The activity chart could not be refreshed. Select a period to retry.", status.Text);
            var chart = Assert.Single(Descendants(page).OfType<ActivityTimeline>());
            Assert.Equal(status.Text, chart.ChartTitle.ToolTip);
            Assert.Equal(status.Text, AutomationProperties.GetHelpText(chart.ChartTitle));
            await model.LoadTimelineDataAsync(TimePeriod.Week);
            await Idle();
            Assert.Equal("1 successful centerings (local time)", chart.ChartTitle.ToolTip);
            Assert.Equal("1 successful centerings (local time)", AutomationProperties.GetHelpText(chart.ChartTitle));
            Assert.Equal(string.Empty, status.Text);
        });
    });

    [Fact]
    public Task ChartScaleFollowsBusiestHour()
    {
        var clock = new FakeClock();
        var stats = StatsAt(clock.Now.UtcDateTime, -1, -2);
        return WithTimelineAsync(stats, clock, async (chart, model, _) =>
        {
            chart.ActivityBars.SelectedIndex = 11; await Idle();
            Assert.Equal(2, model.ChartMaximum);
            Assert.Equal("11:00 · 2 windows", chart.BucketReadout.Text);
            stats.CenteringEvents.Add(new CenteringEvent { Timestamp = clock.Now.UtcDateTime.AddMinutes(-3), WasSuccessful = true });
            clock.AdvancePastThrottle();
            model.UpdateStats(stats);
            await model.PendingTimelineUpdate;
            await Idle();
            Assert.Equal(3, model.ChartMaximum);
            Assert.Equal("11:00 · 3 windows", chart.BucketReadout.Text);
        });
    }

    [Fact]
    public Task LastCenteringLabelTracksZoneChange() => RunAsync(async () =>
    {
        static TimeZoneInfo Zone(int hours) => TimeZoneInfo.CreateCustomTimeZone(
            $"test-{hours}", TimeSpan.FromHours(hours), "Test zone", "Test zone");
        var clock = new FakeClock { Zone = Zone(1) };
        using var model = new StatisticsViewModel(new CenteringStatistics { LastCenteringTime = clock.Now.UtcDateTime }, clock);
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            await WithStatisticsPageAsync(model, async page =>
            {
                var value = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                    text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == "LastCentering");
                Assert.Equal("1:00 PM", value.Text);
                clock.Zone = Zone(2);
                model.RefreshCalendar();
                await model.PendingTimelineUpdate;
                await Idle();
                Assert.Equal("2:00 PM", value.Text);
            });
        }
        finally { CultureInfo.CurrentCulture = culture; }
    });
}
