using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using CenterStage.Core;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class HciDiagnosticsThemeTests
{
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task ButtonsAndFiltersRenderThemeOutlineAndDisabledLabels(string theme) => RunAsync(async () =>
    {
        var panel = new StackPanel();
        var palette = new ResourceDictionary { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) };
        panel.Resources.MergedDictionaries.Add(palette);
        var secondary = new Button { Content = "Refresh", Style = (Style)panel.FindResource("Button.Secondary") };
        var toggle = new ToggleButton { Content = "24h", Style = (Style)panel.FindResource("SegmentedToggleStyle") };
        var combo = new ComboBox();
        var primary = new Button { Content = "_Open File", Style = (Style)panel.FindResource("Button.Primary") };
        var danger = new Button { Content = "Clear", Style = (Style)panel.FindResource("Button.DangerPrimary") };
        var ordinary = new Button { Content = "Close" };
        ButtonBase[] buttons = [secondary, toggle, primary, danger, ordinary];
        foreach (var button in buttons) panel.Children.Add(button);
        panel.Children.Add(combo);
        var well = new Border { Style = (Style)panel.FindResource("SegmentedWellBorder") };
        var quiet = new Border { Style = (Style)panel.FindResource("QuietPanelStyle") };
        panel.Children.Add(well);
        panel.Children.Add(quiet);
        await ShowInWindowAsync(panel, async _ =>
        {
            var expectedOutline = theme == "HighContrast" ? SystemColors.WindowTextColor : Color.FromArgb(0, 0, 0, 0);
            var comboToggle = Assert.IsType<ToggleButton>(combo.Template.FindName("DropDownToggle", combo));
            var input = Assert.IsType<Border>(comboToggle.Template.FindName("Box", comboToggle));
            Assert.Equal(Assert.IsType<SolidColorBrush>(palette["Border.Input"]).Color, Assert.IsType<SolidColorBrush>(input.BorderBrush).Color);
            var borders = new[] { secondary, primary, danger, ordinary }
                .Select(b => Assert.IsType<Border>(b.Template.FindName("bd", b))).Append(well).Append(quiet).ToArray();
            Assert.All(borders, border =>
            {
                Assert.Equal(new Thickness(1), border.BorderThickness);
                Assert.Equal(expectedOutline, Assert.IsType<SolidColorBrush>(border.BorderBrush).Color);
            });
            Assert.Equal(Assert.IsType<SolidColorBrush>(palette["Accent"]).Color, Assert.IsType<SolidColorBrush>(primary.Background).Color);
            Assert.NotEqual(Assert.IsType<SolidColorBrush>(primary.Foreground).Color, Assert.IsType<SolidColorBrush>(primary.Background).Color);
            panel.Resources["Border.Restrained"] = Brushes.DimGray;
            await Idle();
            Assert.All(borders, border => Assert.Equal(Colors.DimGray, Assert.IsType<SolidColorBrush>(border.BorderBrush).Color));
            Assert.Equal('O', Assert.Single(Descendants(primary).OfType<AccessText>()).AccessKey);
            foreach (var button in buttons) button.IsEnabled = false;
            await Idle();
            var disabled = Assert.IsType<SolidColorBrush>(palette["BtnDisabledFg"]);
            if (theme == "HighContrast") Assert.Equal(SystemColors.GrayTextColor, disabled.Color);
            foreach (var button in buttons)
            {
                var label = Assert.Single(Descendants(button).OfType<TextBlock>());
                Assert.Equal(disabled.Color, Assert.IsType<SolidColorBrush>(label.Foreground).Color);
                Assert.Equal(1d, Assert.IsType<Border>(button.Template.FindName("bd", button)).Opacity);
            }
        }, 720, 560);
    });

    [Fact]
    public Task LastCenteringTileShowsTheFullLocalTimestampOnHover() =>
        ShowAsync<StatisticsPage>(async page =>
        {
            var model = Assert.IsType<StatisticsViewModel>(page.DataContext);
            var value = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == "LastCentering");
            Assert.False(model.ReportAvailable);
            Assert.Equal("Last centering time unavailable.", value.ToolTip);
            model.UpdateStats(new CenteringStatistics());
            await Idle();
            Assert.Equal("No windows centered yet.", value.ToolTip);
            var local = new DateTime(2001, 9, 17, 10, 45, 0, DateTimeKind.Local);
            model.UpdateStats(new CenteringStatistics { LastCenteringTime = local.ToUniversalTime() });
            await Idle();
            Assert.Equal(local.ToString("MMM d, yyyy"), value.Text);
            Assert.Equal(local.ToString("MMM d, yyyy, h:mm tt"), value.ToolTip);
        }, 720, 560);
}
