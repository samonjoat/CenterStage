using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Ellipse = System.Windows.Shapes.Ellipse;
using Color = System.Windows.Media.Color;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class AppSwitchTests
{
    [Fact]
    public Task SharedSwitch_RendersCoherentStatesInEveryPalette_AndTogglesThroughAutomation() => RunAsync(async () =>
    {
            var gallery = new StackPanel { Width = 640 };
            var switches = new List<(ToggleButton Toggle, Border Card, string Theme, bool Checked, bool Enabled)>();
            foreach (var theme in new[] { "Light", "Dark", "HighContrast" })
            {
                var content = new StackPanel { Margin = new Thickness(20, 10, 20, 10) };
                var card = new Border { Child = content };
                card.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
                card.SetResourceReference(Border.BackgroundProperty, "Surface.Card");
                var heading = new TextBlock { Text = theme + " — off / on / disabled off / disabled on", Margin = new Thickness(0, 0, 0, 12) };
                heading.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
                content.Children.Add(heading);
                var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
                content.Children.Add(row); gallery.Children.Add(card);
                foreach (var state in new[] { (false, true), (true, true), (false, false), (true, false) })
                {
                    var toggle = new ToggleButton { Style = (Style)System.Windows.Application.Current.FindResource("AppSwitch"),
                        IsChecked = state.Item1, IsEnabled = state.Item2, Margin = new Thickness(0, 0, 60, 0) };
                    System.Windows.Automation.AutomationProperties.SetName(toggle, "Fixture setting");
                    row.Children.Add(toggle);
                    switches.Add((toggle, card, theme, state.Item1, state.Item2));
                }
            }
            var window = CreateWindow(gallery, 660, 340, style: WindowStyle.None);
            window.SizeToContent = SizeToContent.Height;
            try
            {
                window.Show(); await Idle();
                foreach (var state in switches)
                {
                    var toggle = state.Toggle;
                    var track = Assert.IsType<Border>(toggle.Template.FindName("Track", toggle));
                    var thumb = Assert.IsType<Ellipse>(toggle.Template.FindName("Thumb", toggle));
                    Assert.Null(toggle.Template.FindName("Mark", toggle));
                    Assert.Equal(new CornerRadius(9), track.CornerRadius);
                    Assert.Equal(state.Checked ? HorizontalAlignment.Right : HorizontalAlignment.Left, thumb.HorizontalAlignment);
                    Assert.Equal(new Thickness(3, 0, 3, 0), thumb.Margin);
                    var dpi = VisualTreeHelper.GetDpi(thumb);
                    Assert.InRange(Math.Abs(thumb.ActualWidth - 12), 0, 1 / dpi.DpiScaleX);
                    Assert.InRange(Math.Abs(thumb.ActualHeight - 12), 0, 1 / dpi.DpiScaleY);
                    Assert.Equal(34, track.ActualWidth); Assert.Equal(18, track.ActualHeight);
                    Assert.NotNull(toggle.FocusVisualStyle);
                    var suffix = !state.Enabled ? "Disabled" : state.Checked ? "On" : "Off";
                    Assert.Equal(Brush(state.Card, "Switch.Track." + suffix), Assert.IsType<SolidColorBrush>(track.Background).Color);
                    Assert.Equal(Brush(state.Card, "Switch.Thumb." + suffix), Assert.IsType<SolidColorBrush>(thumb.Fill).Color);
                    Assert.Equal(Brush(state.Card, state.Checked && state.Enabled ? "Switch.Track.On" : "Switch.Border." + suffix),
                        Assert.IsType<SolidColorBrush>(track.BorderBrush).Color);
                    if (state.Enabled && state.Theme != "HighContrast")
                    {
                        Assert.True(EnhancedThemeSystemTests.Contrast(Assert.IsType<SolidColorBrush>(thumb.Fill).Color,
                            Assert.IsType<SolidColorBrush>(track.Background).Color) >= 3);
                        Assert.True(EnhancedThemeSystemTests.Contrast(Assert.IsType<SolidColorBrush>(track.BorderBrush).Color,
                            Brush(state.Card, "Surface.Card")) >= 3);
                    }
                }
                // Optional artifact only when explicitly requested by the local validation command.
                if (Environment.GetEnvironmentVariable("CENTERSTAGE_SWITCH_PREVIEW") is { Length: > 0 } preview)
                {
                    var bitmap = new RenderTargetBitmap((int)gallery.ActualWidth, (int)gallery.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(gallery);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var file = File.Create(preview); encoder.Save(file);
                }
                var live = switches.First(item => item.Theme == "Dark" && item.Enabled && !item.Checked);
                var provider = Assert.IsAssignableFrom<IToggleProvider>(Peer(live.Toggle).GetPattern(PatternInterface.Toggle));
                provider.Toggle();
                Assert.True(live.Toggle.IsChecked);
                Assert.Equal(HorizontalAlignment.Right, ((Ellipse)live.Toggle.Template.FindName("Thumb", live.Toggle)).HorizontalAlignment);
                Assert.Equal(Brush(live.Card, "Switch.Track.On"), Assert.IsType<SolidColorBrush>(live.Toggle.Background).Color);
                live.Card.Resources.MergedDictionaries.Clear();
                live.Card.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri("/CenterStage;component/Themes/Light.xaml", UriKind.Relative) });
                await Idle();
                Assert.True(live.Toggle.IsChecked);
                Assert.Equal(Brush(live.Card, "Switch.Track.On"), Assert.IsType<SolidColorBrush>(live.Toggle.Background).Color);
                provider.Toggle(); Assert.False(live.Toggle.IsChecked);
            }
            finally { window.Close(); }
    });

    [Fact]
    public Task AllSixSettings_UseSharedSwitch_AndKeepTwoWayBindingsAndPurposeNames() => WithSettingsPageAsync<GeneralSettingsPage>((page, model, settings) =>
    {
        foreach (var name in new[] { "MinimizeToTray", "StartWithWindows", "AutoCenterNewWindows", "ShowNotifications",
            "AllowManualCenteringOfExcludedApps" })
        {
            var toggle = Assert.IsType<ToggleButton>(page.FindName(name + "Switch"));
            Assert.Same(System.Windows.Application.Current.FindResource("AppSwitch"), toggle.Style);
            Assert.False(string.IsNullOrWhiteSpace(Peer(toggle).GetName()));
        }
        var notifications = Assert.IsType<ToggleButton>(page.FindName("ShowNotificationsSwitch"));
        var preview = Assert.IsType<System.Windows.Controls.Button>(page.FindName("PreviewNotification"));
        Assert.Equal("Test notification", Peer(preview).GetName());
        Assert.True(preview.IsEnabled);
        var before = model.ShowNotifications;
        ((IToggleProvider)Peer(notifications).GetPattern(PatternInterface.Toggle)!).Toggle();
        Assert.Equal(!before, model.ShowNotifications);
        Assert.Equal(!before, settings.LoadSettings().ShowNotifications);
        model.ShowNotifications = before;
        Assert.Equal(before, notifications.IsChecked);
        return Task.CompletedTask;
    });

    private static Color Brush(FrameworkElement owner, string key) => Assert.IsType<SolidColorBrush>(owner.FindResource(key)).Color;
}
