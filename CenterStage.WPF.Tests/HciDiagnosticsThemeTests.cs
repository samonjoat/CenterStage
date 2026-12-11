using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.Core;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class HciDiagnosticsThemeTests
{
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task ButtonsAndFiltersRenderThemeOutlineAndDisabledLabels(string theme) => WpfTestThread.Run(async () =>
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
        var window = Host(panel);
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var expectedOutline = Assert.IsType<SolidColorBrush>(palette["Control.Outline"]);
            var comboToggle = Assert.IsType<ToggleButton>(combo.Template.FindName("DropDownToggle", combo));
            var borders = new[]
            {
                Assert.IsType<Border>(secondary.Template.FindName("bd", secondary)),
                Assert.IsType<Border>(toggle.Template.FindName("bd", toggle)),
                Assert.IsType<Border>(comboToggle.Template.FindName("Box", comboToggle))
            };
            Assert.All(borders, border => Assert.Equal(expectedOutline.Color, Assert.IsType<SolidColorBrush>(border.BorderBrush).Color));
            // High Contrast may assign the same color to several roles. Change just the outline.
            panel.Resources["Control.Outline"] = Brushes.DimGray;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.All(borders, border => Assert.Equal(Colors.DimGray, Assert.IsType<SolidColorBrush>(border.BorderBrush).Color));
            Assert.Equal('O', Assert.Single(Descendants(primary).OfType<AccessText>()).AccessKey);
            foreach (var button in buttons) button.IsEnabled = false;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var disabled = Assert.IsType<SolidColorBrush>(palette["BtnDisabledFg"]);
            if (theme == "HighContrast") Assert.Equal(SystemColors.GrayTextColor, disabled.Color);
            foreach (var button in buttons)
            {
                var label = Assert.Single(Descendants(button).OfType<TextBlock>());
                Assert.Equal(disabled.Color, Assert.IsType<SolidColorBrush>(label.Foreground).Color);
                var border = Assert.IsType<Border>(button.Template.FindName("bd", button));
                Assert.Equal(1d, border.Opacity);
            }
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task RestartNoticeRemainsVisibleWhenConsoleLoggingIsSwitchedOff() => WpfTestThread.Run(async () =>
    {
        var directory = Directory.CreateTempSubdirectory("CenterStage.Tests.RestartNotice.");
        try
        {
            using var settings = new SettingsService(Path.Combine(directory.FullName, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            var page = new DiagnosticsOptionsPage { DataContext = model };
            var window = Host(page);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var toggle = Assert.IsType<ToggleButton>(page.FindName("EnableConsoleDiagnosticsSwitch"));
                var notice = Assert.Single(Descendants(page).OfType<TextBlock>(),
                    text => text.Text == "Console logging changes take effect after restarting CenterStage.");
                foreach (var enabled in new[] { true, false })
                {
                    toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, enabled);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Equal(enabled, model.EnableConsoleDiagnostics);
                    Assert.True(notice.IsVisible);
                }
            }
            finally { window.Close(); }
        }
        finally { directory.Delete(true); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task LastCenteringTileShowsTheFullLocalTimestampOnHover() => WpfTestThread.Run(async () =>
    {
        var page = new StatisticsPage();
        var window = Host(page);
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var model = Assert.IsType<StatisticsViewModel>(page.DataContext);
            var value = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
                text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == "LastCentering");
            Assert.Equal("No windows centered yet.", value.ToolTip);
            var local = new DateTime(2001, 9, 17, 10, 45, 0, DateTimeKind.Local);
            model.UpdateStats(new CenteringStatistics { LastCenteringTime = local.ToUniversalTime() });
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(local.ToString("MMM d, yyyy"), value.Text);
            Assert.Equal(local.ToString("MMM d, yyyy, h:mm tt"), value.ToolTip);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    private static Window Host(FrameworkElement content) => new()
    {
        Content = content, Left = -10000, Top = -10000, Width = 650, Height = 550,
        ShowActivated = false, ShowInTaskbar = false
    };

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
