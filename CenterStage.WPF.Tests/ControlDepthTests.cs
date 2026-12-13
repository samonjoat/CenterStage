using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using CenterStage.WPF.Helpers;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class ControlDepthTests
{
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task RaisedControlsGainDepthInLightAndDark_StayFlatInHighContrast_AndKeepTheirSize(string theme) => RunAsync(async () =>
    {
        var panel = new StackPanel();
        panel.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
        Button Make(string style) => new() { Content = "Test", Style = (Style)panel.FindResource(style), HorizontalAlignment = HorizontalAlignment.Left };
        var secondary = Make("Button.Secondary");
        var primary = Make("Button.Primary");
        var flat = Make("Button.Secondary");
        flat.Template = (ControlTemplate)panel.FindResource("AppFlatButtonTemplate");
        var toggle = new ToggleButton { Style = (Style)panel.FindResource("AppSwitch"), IsChecked = true, HorizontalAlignment = HorizontalAlignment.Left };
        var field = new TextBox { Style = (Style)panel.FindResource("CompactTextBoxStyle"), Width = 120 };
        foreach (var child in new UIElement[] { secondary, primary, flat, toggle, field }) panel.Children.Add(child);
        await ShowInWindowAsync(panel, async _ =>
        {
            await Idle();
            var depth = theme != "HighContrast";
            foreach (var button in new[] { secondary, primary })
            {
                var lift = Assert.IsType<Border>(button.Template.FindName("lift", button));
                var sheen = Assert.IsType<Border>(button.Template.FindName("sheen", button));
                Assert.Equal(depth, lift.Effect is DropShadowEffect);
                Assert.Equal(depth, sheen.Background is LinearGradientBrush);
                Assert.Same(button.Background, lift.Background);
                Assert.Equal(flat.ActualWidth, button.ActualWidth);
                Assert.Equal(flat.ActualHeight, button.ActualHeight);
            }
            var thumb = Assert.IsType<Ellipse>(toggle.Template.FindName("Thumb", toggle));
            Assert.Equal(depth, thumb.Effect is DropShadowEffect);
            Assert.Equal(depth, Assert.IsType<Border>(toggle.Template.FindName("Shade", toggle)).Background is LinearGradientBrush);
            Assert.Equal(depth, Assert.IsType<Border>(field.Template.FindName("Inset", field)).Background is LinearGradientBrush);

            secondary.IsEnabled = false;
            await Idle();
            Assert.Null(Assert.IsType<Border>(secondary.Template.FindName("lift", secondary)).Effect);
        }, 400, 300);
    });

    [Fact]
    public Task SegmentedCapFollowsTheCheckedOption_HidesWithNone_AndMirrorsDisabledState() => RunAsync(async () =>
    {
        var previous = ControlMotion.AnimationsEnabled;
        ControlMotion.AnimationsEnabled = () => false;
        try
        {
            var options = new StackPanel { Orientation = Orientation.Horizontal };
            var app = System.Windows.Application.Current;
            var segments = Enumerable.Range(0, 3).Select(i => new ToggleButton
                { Content = "Option " + i, Width = 61, Style = (Style)app.FindResource("SegmentedToggleStyle") }).ToArray();
            foreach (var segment in segments) options.Children.Add(segment);
            segments[0].IsChecked = true;
            var cap = new Control { Style = (Style)app.FindResource("SegmentedCap") };
            var host = new Grid();
            host.Children.Add(cap);
            host.Children.Add(options);
            var well = new Border { Style = (Style)app.FindResource("SegmentedWellBorder"), Child = host, HorizontalAlignment = HorizontalAlignment.Left };
            await ShowInWindowAsync(well, async _ =>
            {
                await Idle();
                void AssertUnder(ToggleButton segment)
                {
                    Assert.Equal(Visibility.Visible, cap.Visibility);
                    Assert.Equal(segment.TranslatePoint(new Point(), host).X, cap.TranslatePoint(new Point(), host).X, 3);
                    Assert.Equal(segment.ActualWidth, cap.ActualWidth, 3);
                }
                AssertUnder(segments[0]);
                Assert.False(cap.IsHitTestVisible);

                segments[0].IsChecked = false; segments[2].IsChecked = true;
                await Idle();
                AssertUnder(segments[2]);

                segments[2].IsChecked = false;
                await Idle();
                Assert.NotEqual(Visibility.Visible, cap.Visibility);

                segments[1].IsChecked = true; segments[1].IsEnabled = false;
                await Idle();
                AssertUnder(segments[1]);
                Assert.False(cap.IsEnabled);
            }, 400, 200);
        }
        finally { ControlMotion.AnimationsEnabled = previous; }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SwitchKnobGlidesFromItsOldSpotOnlyWhenAnimationsAreOn(bool animations) => RunAsync(async () =>
    {
        var previous = ControlMotion.AnimationsEnabled;
        ControlMotion.AnimationsEnabled = () => animations;
        try
        {
            var toggle = new ToggleButton { Style = (Style)System.Windows.Application.Current.FindResource("AppSwitch") };
            await ShowInWindowAsync(new Grid { Children = { toggle } }, async _ =>
            {
                await Idle();
                toggle.IsChecked = true;
                var thumb = Assert.IsType<Ellipse>(toggle.Template.FindName("Thumb", toggle));
                Assert.Equal(HorizontalAlignment.Right, thumb.HorizontalAlignment);
                // An animation takes effect on the next rendered frame.
                var frame = new TaskCompletionSource();
                EventHandler? rendered = null;
                rendered = (_, _) => { CompositionTarget.Rendering -= rendered; frame.TrySetResult(); };
                CompositionTarget.Rendering += rendered;
                await frame.Task;
                var offset = thumb.RenderTransform is TranslateTransform shift ? shift.X : 0;
                if (animations) Assert.InRange(offset, -16.01, -4); else Assert.Equal(0, offset);
                await Task.Delay(400);
                await Idle();
                Assert.Equal(0, thumb.RenderTransform is TranslateTransform done ? done.X : 0, 3);
            }, 200, 120);
        }
        finally { ControlMotion.AnimationsEnabled = previous; }
    });
}
