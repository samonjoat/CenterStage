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
        var toggle = new ToggleButton { Content = "24h" };
        var combo = new ComboBox();
        var primary = new Button { Content = "_Open File", Style = (Style)panel.FindResource("Button.Primary") };
        var danger = new Button { Content = "Clear", Style = (Style)panel.FindResource("Button.DangerPrimary") };
        var ordinary = new Button { Content = "Close" };
        ButtonBase[] buttons = [secondary, toggle, primary, danger, ordinary];
        foreach (var button in buttons) panel.Children.Add(button);
        panel.Children.Add(combo);
        await ShowInWindowAsync(panel, async _ =>
        {
            var expectedOutline = Assert.IsType<SolidColorBrush>(palette["Control.Outline"]);
            var comboToggle = Assert.IsType<ToggleButton>(combo.Template.FindName("DropDownToggle", combo));
            var borders = new[]
            {
                Assert.IsType<Border>(secondary.Template.FindName("bd", secondary)),
                Assert.IsType<Border>(toggle.Template.FindName("bd", toggle)),
                Assert.IsType<Border>(comboToggle.Template.FindName("Box", comboToggle))
            };
            Assert.All(borders, border => Assert.Equal(expectedOutline.Color, Assert.IsType<SolidColorBrush>(border.BorderBrush).Color));
            panel.Resources["Control.Outline"] = Brushes.DimGray;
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
    public Task RestartNoticeRemainsVisibleWhenConsoleLoggingIsSwitchedOff() =>
        WithSettingsPageAsync<DiagnosticsOptionsPage>(async (page, model, _) =>
        {
            var toggle = Assert.IsType<ToggleButton>(page.FindName("EnableConsoleDiagnosticsSwitch"));
            var notice = Assert.Single(Descendants(page).OfType<TextBlock>(),
                text => text.Text == "Console logging changes take effect after restarting CenterStage.");
            foreach (var enabled in new[] { true, false })
            {
                toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, enabled);
                await Idle();
                Assert.Equal(enabled, model.EnableConsoleDiagnostics);
                Assert.True(notice.IsVisible);
            }
        });

    [Fact]
    public Task LastCenteringTileShowsTheFullLocalTimestampOnHover() =>
        ShowAsync<StatisticsPage>(async page =>
        {
            var model = Assert.IsType<StatisticsViewModel>(page.DataContext);
            var value = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == "LastCentering");
            Assert.Equal("No windows centered yet.", value.ToolTip);
            var local = new DateTime(2001, 9, 17, 10, 45, 0, DateTimeKind.Local);
            model.UpdateStats(new CenteringStatistics { LastCenteringTime = local.ToUniversalTime() });
            await Idle();
            Assert.Equal(local.ToString("MMM d, yyyy"), value.Text);
            Assert.Equal(local.ToString("MMM d, yyyy, h:mm tt"), value.ToolTip);
        }, 720, 560);
}
