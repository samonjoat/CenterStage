using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class DiagnosticsNavigationTests
{
    [Fact]
    public Task Diagnostics_IsLast_AndOwnsLogsStatisticsAndLoggingOptions()
    {
        return WpfTestThread.Run(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
            try
            {
                using var settings = new SettingsService(Path.Combine(root, "settings.json"));
                settings.UpdateSettings(value => value.IsSidebarCollapsed = false);
                using var theme = new ThemeService(settings, () => false, false);
                var window = new CenterStage.WPF.MainWindow(settings, theme)
                { Width = 720, Height = 620, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show(); await Idle();
                    var diagnosticButton = Assert.IsType<Button>(window.FindName("DiagnosticsNavButton"));
                    Assert.Null(window.FindName("StatisticsNavButton"));
                    Assert.Null(window.FindName("DebugLogsNavButton"));
                    var sidebar = Assert.IsType<StackPanel>(diagnosticButton.Parent);
                    Assert.Equal(new[] { "AboutNavButton", "DiagnosticsNavButton" },
                        sidebar.Children.OfType<Button>().Where(button => button.Name.EndsWith("NavButton")).Select(button => button.Name));
                    var primary = Assert.IsType<StackPanel>(((Button)window.FindName("GeneralNavButton")).Parent);
                    Assert.Equal(new[] { "GeneralNavButton", "ExclusionsNavButton" },
                        primary.Children.OfType<Button>().Where(button => button.Name.EndsWith("NavButton")).Select(button => button.Name));
                    var general = Assert.IsType<GeneralSettingsPage>(((ContentControl)window.FindName("PageContent")).Content);
                    Assert.Null(general.FindName("EnableConsoleDiagnosticsSwitch"));
                    var content = Assert.IsType<ContentControl>(window.FindName("PageContent"));
                    Assert.IsType<Button>(window.FindName("ExclusionsNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Idle();
                    Assert.IsType<ExclusionsPage>(content.Content);
                    Assert.IsType<Button>(window.FindName("AboutNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Idle();
                    Assert.IsType<AboutPage>(content.Content);
                    diagnosticButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
                    var page = Assert.IsType<DiagnosticsPage>(content.Content);
                    var tabs = Descendants(page).OfType<TabControl>().Single();
                    Assert.Equal(new[] { "Logs", "Statistics", "Logging" }, tabs.Items.Cast<TabItem>().Select(item => (string)item.Header));
                    var logs = Assert.Single(Descendants(page).OfType<DebugLogsPage>());
                    var oldReader = Assert.IsType<CenterStage.WPF.ViewModels.DebugLogViewModel>(logs.DataContext);
                    var expandedWidth = page.ActualWidth;
                    foreach (var collapsed in new[] { false, true })
                    {
                        if (collapsed)
                        {
                            ((Button)window.FindName("ToggleSidebarButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            await Idle();
                            Assert.True(page.ActualWidth > expandedWidth);
                        }
                        var filter = Assert.IsType<ComboBox>(logs.FindName("LogLevelFilter"));
                        var filterBounds = filter.TransformToAncestor(page).TransformBounds(new Rect(filter.RenderSize));
                        var filterCenterY = filterBounds.Top + filterBounds.Height / 2;
                        foreach (var label in new[] { "Refresh", "Clear", "Open Folder" })
                        {
                            var button = Descendants(logs).OfType<Button>().Single(candidate => Equals(candidate.Content, label));
                            var bounds = button.TransformToAncestor(page).TransformBounds(new Rect(button.RenderSize));
                            Assert.InRange(bounds.Left, 0, page.ActualWidth);
                            Assert.InRange(bounds.Right, 0, page.ActualWidth + 1);
                            var buttonCenterY = bounds.Top + bounds.Height / 2;
                            Assert.InRange(Math.Abs(buttonCenterY - filterCenterY), 0, 2);
                        }
                    }
                    tabs.SelectedIndex = 1; await Idle();
                    var statistics = Assert.Single(Descendants(page).OfType<StatisticsPage>());
                    var oldStatistics = Assert.IsType<StatisticsViewModel>(statistics.DataContext);
                    await oldStatistics.PendingTimelineUpdate;
                    Assert.IsType<ToggleButton>(statistics.FindName("WeekButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await oldStatistics.PendingTimelineUpdate;
                    Assert.Equal(TimePeriod.Week, oldStatistics.SelectedTimePeriod);
                    Assert.Equal(7, oldStatistics.TimelineData.Count);
                    await oldReader.Completion.WaitAsync(TimeSpan.FromSeconds(3));
                    Assert.Null(logs.DataContext);
                    tabs.SelectedIndex = 2; await Idle();
                    Assert.Null(statistics.DataContext);
                    Assert.Single(Descendants(page).OfType<ToggleButton>(), toggle => toggle.Name == "EnableConsoleDiagnosticsSwitch");
                    Assert.Single(Descendants(page).OfType<ToggleButton>(), toggle => toggle.Name == "FileLoggingSwitch");
                    tabs.SelectedIndex = 1; await Idle();
                    var replacementStatistics = Assert.IsType<StatisticsViewModel>(statistics.DataContext);
                    Assert.NotSame(oldStatistics, replacementStatistics);
                    await replacementStatistics.PendingTimelineUpdate;
                    Assert.Equal(TimePeriod.Week, replacementStatistics.SelectedTimePeriod);
                    Assert.Equal(7, replacementStatistics.TimelineData.Count);
                    Assert.True(Assert.IsType<ToggleButton>(statistics.FindName("WeekButton")).IsChecked);
                    Assert.False(Assert.IsType<ToggleButton>(statistics.FindName("TodayButton")).IsChecked);
                    Assert.False(Assert.IsType<ToggleButton>(statistics.FindName("MonthButton")).IsChecked);
                    tabs.SelectedIndex = 0; await Idle();
                    Assert.Single(Descendants(page).OfType<DebugLogsPage>());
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
                    diagnosticButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
                    Assert.Same(page, Assert.IsType<DiagnosticsPage>(content.Content));
                    var revisitedReader = Assert.IsType<DebugLogViewModel>(logs.DataContext);
                    Assert.NotSame(replacementReader, revisitedReader);
                    await revisitedReader.PendingRead;
                    Assert.True(revisitedReader.CanRefresh);
                }
                finally { window.Close(); }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task ActivityPeriodButtons_KeepOneSelectionMatchingTheModel()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var page = new StatisticsPage();
            var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show(); await Idle();
                var model = Assert.IsType<StatisticsViewModel>(page.DataContext);
                var periods = new[] { ("TodayButton", TimePeriod.Today, 24), ("WeekButton", TimePeriod.Week, 7),
                    ("MonthButton", TimePeriod.Month, 30) };
                var buttons = periods.Select(p => Assert.IsType<ToggleButton>(page.FindName(p.Item1))).ToArray();
                // OnClick toggles the control before raising Click, just like a user activation.
                var click = typeof(ToggleButton).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)!;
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
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact]
    public Task ActivityButtonsNameTheirFullTimeRanges() => WpfTestThread.Run(async () =>
    {
        var page = new StatisticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show(); await Idle();
            foreach (var (id, name) in new[] { ("TodayButton", "24h, Last 24 hours"),
                ("WeekButton", "7d, Last 7 days"), ("MonthButton", "30d, Last 30 days") })
            {
                var button = Assert.IsType<ToggleButton>(page.FindName(id));
                Assert.Equal(name, new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(button).GetName());
            }
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task DiagnosticsTitleIsLevelOne() => WpfTestThread.Run(async () =>
    {
        var page = new DiagnosticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show(); await Idle();
            var title = Assert.Single(Descendants(page).OfType<TextBlock>(), text => text.Text == "Diagnostics");
            var peer = new System.Windows.Automation.Peers.TextBlockAutomationPeer(title);
            Assert.Equal(System.Windows.Automation.AutomationHeadingLevel.Level1, peer.GetHeadingLevel());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task DiagnosticsTabNamesMatchTheirPurpose() => WpfTestThread.Run(async () =>
    {
        var page = new DiagnosticsPage();
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show(); await Idle();
            var tabs = Assert.Single(Descendants(page).OfType<TabControl>());
            var peer = new System.Windows.Automation.Peers.TabControlAutomationPeer(tabs);
            var items = peer.GetChildren().OfType<System.Windows.Automation.Peers.TabItemAutomationPeer>().ToArray();
            foreach (var (header, expected) in new[] { ("Logs", "Diagnostic logs"),
                ("Statistics", "Diagnostic statistics"), ("Logging", "Logging controls") })
            {
                var tab = Assert.Single(tabs.Items.Cast<TabItem>(), item => Equals(item.Header, header));
                Assert.Equal(expected, Assert.Single(items, item => ReferenceEquals(item.Item, tab)).GetName());
            }
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public Task DiagnosticsTabs_DistinguishSelectedFromUnselectedText(string theme) => WpfTestThread.Run(async () =>
    {
        var resources = WpfTestResources.Create();
        resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
        var page = new DiagnosticsPage();
        page.Resources.MergedDictionaries.Add(resources);
        var window = new Window { Content = page, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show(); await Idle();
            var tabs = Assert.Single(Descendants(page).OfType<TabControl>());
            var selected = Assert.IsType<TabItem>(tabs.Items[0]);
            var unselected = Assert.IsType<TabItem>(tabs.Items[1]);
            var selectedText = Descendants(Assert.IsType<Border>(selected.Template.FindName("TabSurface", selected))).OfType<TextBlock>().Single();
            var unselectedText = Descendants(Assert.IsType<Border>(unselected.Template.FindName("TabSurface", unselected))).OfType<TextBlock>().Single();

            var expectedPrimary = Assert.IsType<SolidColorBrush>(resources["Text.Primary"]).Color;
            var expectedMuted = Assert.IsType<SolidColorBrush>(resources["Text.Muted"]).Color;
            Assert.Equal(expectedPrimary, Assert.IsType<SolidColorBrush>(selectedText.Foreground).Color);
            Assert.Equal(expectedMuted, Assert.IsType<SolidColorBrush>(unselectedText.Foreground).Color);
            Assert.NotEqual(expectedPrimary, expectedMuted);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
