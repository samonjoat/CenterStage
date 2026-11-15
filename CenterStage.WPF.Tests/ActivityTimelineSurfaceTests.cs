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

public sealed class ActivityTimelineSurfaceTests
{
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
                    list.SelectedIndex = 0;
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
                model.UpdateStats(new CenteringStatistics());
                await model.PendingTimelineUpdate;
                Assert.Equal(1, model.ChartMaximum);
                Assert.All(model.TimelineData, point => Assert.Equal(0, point.BarHeight));
                Assert.StartsWith("0 successful", model.TimelineSummary);
            }
            finally { window.Close(); }
        }, token);
    }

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
        public DateTimeOffset Now => new(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
