using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class EnhancedThemeSystemTests
{
    public static IEnumerable<object[]> ColorPairs()
    {
        var pairs = new (string Foreground, string Background, double Minimum)[]
        {
            ("Text.Muted", "Surface.Chrome", 4.5), ("Text.ListSelected", "Surface.ListSelected", 4.5),
            ("Text.Control.Selected", "Accent", 4.5), ("Text.Muted", "Surface.Soft", 4.5),
            ("Text.Primary", "Surface.Window", 4.5), ("Text.Primary", "Surface.Card", 4.5),
            ("Text.Muted", "Surface.Window", 4.5), ("Text.Muted", "Surface.Card", 4.5),
            ("BtnFg", "BtnBg", 4.5), ("BtnFg", "BtnHover", 4.5), ("BtnFg", "BtnPressed", 4.5),
            ("Text.Control.Selected", "Surface.Control.Selected", 4.5),
            ("TitleBar.Foreground", "TitleBar.Background", 4.5),
            ("Control.Outline", "Surface.Control.Idle", 3), ("Control.Outline", "Surface.Card", 3),
            ("Brush.Focus.Outer", "Surface.Window", 3), ("Brush.Focus.Outer", "Surface.Card", 3),
            ("Brush.Focus.Inner", "Surface.Control.Selected", 3),
            ("Accent", "Surface.Card", 4.5), ("BtnDangerBg", "Surface.Card", 4.5),
            ("TitleBar.CloseButtonForeground", "TitleBar.CloseButtonHover", 3),
            ("TitleBar.CloseButtonForeground", "TitleBar.CloseButtonPressed", 3)
        };
        foreach (var theme in new[] { "Light", "Dark" })
        {
            foreach (var pair in pairs) yield return new object[] { theme, pair.Foreground, pair.Background, pair.Minimum };
            yield return new object[] { theme, "Switch.Border.Off", "Surface.Card", 3.0 };
            foreach (var state in new[] { "Off", "OffHover", "OffPressed", "On", "OnHover", "OnPressed" })
            {
                yield return new object[] { theme, state.StartsWith("Off") ? "Switch.Thumb.Off" : "Switch.Thumb.On", "Switch.Track." + state, 3.0 };
                if (state.StartsWith("On")) yield return new object[] { theme, "Switch.Track." + state, "Surface.Card", 3.0 };
            }
        }
    }

    [Theory]
    [MemberData(nameof(ColorPairs))]
    public Task ActualCompiledPalette_MeetsTheNamedTextOrMeaningfulStateContrast(string theme, string foreground, string background, double minimum)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(() =>
        {
            var dictionary = new ResourceDictionary { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) };
            var fore = Assert.IsType<SolidColorBrush>(dictionary[foreground]).Color;
            var back = Assert.IsType<SolidColorBrush>(dictionary[background]).Color;
            var ratio = Contrast(fore, back);
            Assert.True(ratio >= minimum, $"{theme}: {foreground}/{background} is {ratio:F3}:1; expected at least {minimum}:1.");
            return Task.CompletedTask;
        }, token);
    }

    internal static double Contrast(Color foreground, Color background)
    {
        static double Linear(byte value)
        {
            var s = value / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        Assert.Equal(255, foreground.A); Assert.Equal(255, background.A);
        var first = Luminance(foreground); var second = Luminance(background);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }
}
