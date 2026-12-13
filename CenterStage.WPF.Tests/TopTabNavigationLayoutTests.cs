using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class TopTabNavigationLayoutTests
{
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task FiveTabsShareOneRowAndFitTheFixedWindow(string theme) => WithMainWindowAsync(async (window, _) =>
    {
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
        var root = (FrameworkElement)window.Content;
        var strip = Assert.IsType<StackPanel>(window.GeneralNavButton.Parent);
        var tabs = strip.Children.Cast<Button>().ToArray();
        Assert.Equal(new[] { "General", "Exclusions", "Statistics", "Logs", "About" }, tabs.Select(t => t.Content));
        Assert.Equal(Orientation.Horizontal, strip.Orientation);
        Assert.Equal(36, window.CloseButton.ActualHeight);
        Assert.Equal(38, window.CloseButton.ActualWidth);
        Assert.Equal(38, window.MinimizeButton.ActualWidth);

        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        foreach (var size in new[] { new Size(400, 300), new Size(720, 700), new Size(544, 372) })
        {
            window.Width = size.Width; window.Height = size.Height; await Idle();
            Assert.Equal(544, window.ActualWidth);
            Assert.Equal(372, window.ActualHeight);
            var right = 0d;
            foreach (var tab in tabs)
            {
                var bounds = Bounds(tab);
                Assert.Equal(36, bounds.Top);
                Assert.Equal(68, bounds.Bottom);
                Assert.InRange(bounds.Left, right, 544);
                Assert.InRange(bounds.Right, bounds.Left, 544);
                right = bounds.Right;
            }
        }

        foreach (var tab in tabs)
        {
            tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Assert.Same(tab, Assert.Single(tabs, t => t.Tag as string == "Active"));
            foreach (var candidate in tabs)
            {
                Assert.Equal(0, Assert.IsType<SolidColorBrush>(candidate.Background).Color.A);
                var indicator = Assert.Single(Descendants(candidate).OfType<Border>());
                Assert.Equal(candidate == tab, indicator.IsVisible);
                if (indicator.IsVisible)
                {
                    Assert.Equal(2, indicator.ActualHeight);
                    Assert.Equal(69, Bounds(indicator).Bottom);
                }
                var text = Assert.Single(Descendants(candidate).OfType<TextBlock>());
                var key = candidate == tab ? "Text.Primary" : "Text.Muted";
                Assert.Equal(Assert.IsType<SolidColorBrush>(window.FindResource(key)).Color, Assert.IsType<SolidColorBrush>(text.Foreground).Color);
            }
            var page = Assert.IsAssignableFrom<System.Windows.Controls.UserControl>(window.PageContent.Content);
            if (page is GeneralSettingsPage general)
            {
                Assert.Equal(0, general.GeneralScroll.ScrollableHeight);
                var track = Assert.IsType<Track>(general.timeoutSlider.Template.FindName("PART_Track", general.timeoutSlider));
                var rail = Assert.Single(Descendants(track.IncreaseRepeatButton).OfType<Border>());
                Assert.Equal(4, rail.ActualHeight);
                Assert.Equal(new Thickness(theme == "HighContrast" ? 1 : 0), rail.BorderThickness);
            }
            if (page is StatisticsPage statistics)
            {
                // Dispatcher idle alone does not wait for the background chart calculation.
                var model = Assert.IsType<ViewModels.StatisticsViewModel>(statistics.DataContext);
                await model.PendingTimelineUpdate;
                await Idle();
                Assert.NotEmpty(model.TimelineData);
            }
            if (page is AboutPage about)
            {
                Assert.Equal(0, about.AboutScroll.ScrollableHeight);
                var credit = about.AboutCredit;
                bool HitsName(int x)
                {
                    var hit = credit.InputHitTest(new Point(x, credit.ActualHeight / 2)) as DependencyObject;
                    while (hit != null && hit != credit)
                    {
                        if (hit == about.GitHubLink) return true;
                        hit = LogicalTreeHelper.GetParent(hit);
                    }
                    return false;
                }
                // Test the actual pointer target. WPF reports the same caret position at both inline boundaries.
                var linked = Enumerable.Range(0, (int)credit.ActualWidth).Where(HitsName).ToArray();
                Assert.NotEmpty(linked);
                Assert.True(linked[0] > 0 && linked[^1] < credit.ActualWidth - 1);
                Assert.Equal(linked[^1] - linked[0] + 1, linked.Length);
                Assert.False(HitsName(linked[0] / 2));
                foreach (var inline in about.GitHubLink.Inlines.OfType<System.Windows.Documents.InlineUIContainer>())
                {
                    var icon = Assert.IsType<MaterialDesignThemes.Wpf.PackIcon>(Assert.IsType<Border>(inline.Child).Child);
                    var center = icon.TranslatePoint(new Point(icon.ActualWidth / 2, icon.ActualHeight / 2), credit);
                    Assert.True(HitsName((int)center.X), $"{icon.Kind} at {center}, hit {credit.InputHitTest(center)?.GetType().Name}, link range {linked[0]}..{linked[^1]}.");
                }
            }
            var viewport = new Rect(0, 69, 544, 303);
            Assert.Equal(viewport, Bounds(page));
            var controls = Descendants(page).OfType<FrameworkElement>().Where(e => e.IsVisible &&
                (e is ButtonBase or ComboBox or TextBox or Slider or ListBox or ActivityTimeline ||
                 e is TextBlock && e.Name.Length > 0)).ToArray();
            Assert.NotEmpty(controls);
            foreach (var element in controls)
            {
                var rect = Bounds(element);
                Assert.True(rect.Width > 0 && rect.Height > 0 && viewport.Contains(rect), $"{tab.Content}: {element.Name} {element.GetType()} {rect}");
            }
        }
    });
}
