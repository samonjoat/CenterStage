using System.Windows;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xml.Linq;
using CenterStage.WPF.Services;
using MaterialDesignThemes.Wpf;
using static CenterStage.WPF.Tests.WpfTestHost;
using ThemeStub = CenterStage.WPF.Tests.ThemeDispatcherSubscriptionTests.ThemeStub;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class MonochromeThemeTests
{
    [Fact]
    public Task ActualStartupTheme_DeclaresMonochromePrimaryAndSecondaryColors() => RunAsync(() =>
    {
        // Parse the actual declaration without constructing production App or
        // installing its startup services. Keep the helper resource host honest.
        var document = XDocument.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "CenterStage.WPF/App.xaml"));
        var declaration = document.Descendants().Single(element => element.Name.LocalName is "BundledTheme" or "CustomColorTheme");
        var dictionary = Assert.IsAssignableFrom<ResourceDictionary>(XamlReader.Parse(new XElement(declaration).ToString()));
        var theme = dictionary.GetTheme();
        foreach (var color in new[] { theme.PrimaryMid.Color, theme.SecondaryMid.Color })
            Assert.True(color.R == color.G && color.G == color.B, $"Startup theme must be monochrome, was {color}");
    });

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public Task AppOwnedPalette_UsesNeutralColorsExceptStandardRedCloseStates(string name) => RunAsync(() =>
    {
        var palette = new ResourceDictionary { Source = new Uri($"/CenterStage;component/Themes/{name}.xaml", UriKind.Relative) };
        var colored = new List<string>();
        foreach (var key in palette.Keys)
        {
            var color = palette[key] switch { Color entry => (Color?)entry, SolidColorBrush brush => brush.Color, _ => null };
            if (key is "TitleBar.CloseButtonHover" or "TitleBar.CloseButtonPressed")
            {
                var expected = (string)key == "TitleBar.CloseButtonHover" ? Color.FromRgb(232, 17, 35) : Color.FromRgb(197, 15, 31);
                Assert.Equal(expected, color);
                continue;
            }
            if (color is { } value && (value.R != value.G || value.G != value.B)) colored.Add($"{key}={value}");
            // Depth gradients and shadows are part of the palette too.
            var extra = palette[key] switch
            {
                GradientBrush gradient => gradient.GradientStops.Select(stop => stop.Color),
                Style style => style.Setters.OfType<Setter>().Select(setter => setter.Value).OfType<System.Windows.Media.Effects.DropShadowEffect>().Select(shadow => shadow.Color),
                _ => []
            };
            colored.AddRange(extra.Where(c => c.R != c.G || c.G != c.B).Select(c => $"{key}={c}"));
        }
        Assert.True(colored.Count == 0, string.Join(", ", colored));
    });

    [Fact]
    public Task MaterialAccents_RemainMonochromeAcrossThemeChanges_AndContrastRestoration() => RunAsync(async () =>
    {
        var theme = new ThemeStub();
        var resources = WpfTestResources.Create();
        // A library-provided colored palette must not survive app publication.
        resources.MergedDictionaries[1] = new BundledTheme { BaseTheme = BaseTheme.Light,
            PrimaryColor = MaterialDesignColors.PrimaryColor.Grey, SecondaryColor = MaterialDesignColors.SecondaryColor.Lime };
        var contrast = false;
        using var coordinator = new ThemeResourceCoordinator(theme, Dispatcher.CurrentDispatcher,
            highContrast: () => contrast, subscribeSystem: false);
        coordinator.Initialize(resources);
        foreach (var dark in new[] { false, true, false })
        {
            theme.Signal(dark); await Idle();
            CheckMaterialBrushes(resources);
            contrast = true; coordinator.RequestSystemRefresh();
            await Idle();
            Assert.Equal(SystemColors.HighlightColor, Assert.IsType<SolidColorBrush>(resources["MaterialDesign.Brush.Secondary"]).Color);
            contrast = false; coordinator.RequestSystemRefresh();
            await Idle();
            CheckMaterialBrushes(resources);
        }
    });

    private static void CheckMaterialBrushes(ResourceDictionary resources)
    {
        foreach (var key in new[] { "MaterialDesign.Brush.Primary", "MaterialDesign.Brush.Primary.Light", "MaterialDesign.Brush.Primary.Dark",
            "MaterialDesign.Brush.Secondary", "MaterialDesign.Brush.Secondary.Light", "MaterialDesign.Brush.Secondary.Dark", "MaterialDesign.Brush.ValidationError" })
        {
            var color = Assert.IsType<SolidColorBrush>(resources[key]).Color;
            Assert.True(color.R == color.G && color.G == color.B, $"{key} must be monochrome, was {color}");
        }
    }
}
