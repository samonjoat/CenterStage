using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CenterStage.WPF.Helpers;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class HciShellNavigationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LegacySidebarPreferenceDoesNotHideTabsOrChangeOnNavigation(bool collapsed) =>
        WithMainWindowAsync(async (window, settings) =>
        {
            Assert.Null(window.FindName("ToggleSidebarButton"));
            foreach (var tab in new[] { window.GeneralNavButton, window.ExclusionsNavButton, window.StatisticsNavButton, window.LogsNavButton, window.AboutNavButton })
            {
                Assert.True(tab.IsVisible);
                tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Idle();
                Assert.Equal("Active", tab.Tag);
                Assert.True(window.EnableCenterStageSwitch.IsVisible);
                Assert.True(window.ResumeButton.IsVisible);
                Assert.Equal(collapsed, settings.LoadSettings().IsSidebarCollapsed);
            }
        }, prepare: s => s.UpdateSettings(v => { v.IsSidebarCollapsed = collapsed; v.IsEnabled = false; }));

    [Fact]
    public Task ExclusionsOwnsSaveErrorsUntilReturningToGeneral() =>
        WithMainWindowAsync(async (window, _) =>
        {
            var status = (TextBlock)window.FindName("WindowSaveErrorText");
            var content = (ContentControl)window.FindName("PageContent");
            var model = Assert.IsType<SettingsViewModel>(window.DataContext);
            Assert.IsType<GeneralSettingsPage>(content.Content);
            Assert.Equal(Visibility.Collapsed, status.Visibility);
            Assert.True(StatusAnnouncement.IsListening(status));

            ((Button)window.FindName("ExclusionsNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Assert.IsType<ExclusionsPage>(content.Content);
            model.AddExclusion(@"C:\invalid\sample.exe");
            await Idle();
            Assert.False(string.IsNullOrWhiteSpace(model.SaveError));
            Assert.Equal(model.SaveError, status.Text);
            Assert.False(status.IsVisible);
            Assert.False(StatusAnnouncement.GetEnabled(status));
            Assert.False(StatusAnnouncement.IsListening(status));

            ((Button)window.FindName("GeneralNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Assert.IsType<GeneralSettingsPage>(content.Content);
            Assert.True(status.IsVisible);
            Assert.True(StatusAnnouncement.GetEnabled(status));
            Assert.True(StatusAnnouncement.IsListening(status));
            model.AddExclusion("sample.exe");
            await Idle();
            Assert.Equal(Visibility.Collapsed, status.Visibility);
        });

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task ActiveTab_UsesThemeSelectedColors_AcrossNavigationAndThemeSwitch(string theme) =>
        WithMainWindowAsync(async (window, _) =>
        {
            var palette = new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) };
            window.Resources.MergedDictionaries.Add(palette);
            await Idle();

            var general = (Button)window.FindName("GeneralNavButton");
            var exclusions = (Button)window.FindName("ExclusionsNavButton");
            void AssertState(Button button, bool active, ResourceDictionary currentPalette)
            {
                var indicator = Assert.IsType<Border>(button.Template.FindName("Indicator", button));
                var label = Assert.Single(Descendants(button).OfType<TextBlock>());
                var expectedFg = Assert.IsType<SolidColorBrush>(currentPalette[active ? "Text.Primary" : "Text.Muted"]).Color;
                Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(button.Background).Color);
                Assert.Equal(expectedFg, Assert.IsType<SolidColorBrush>(label.Foreground).Color);
                Assert.Equal(active, indicator.IsVisible);
                Assert.Equal(2, indicator.Height);
                Assert.Equal(Assert.IsType<SolidColorBrush>(currentPalette["Accent"]).Color, Assert.IsType<SolidColorBrush>(indicator.Background).Color);
                Assert.True(EnhancedThemeSystemTests.Contrast(expectedFg,
                    Assert.IsType<SolidColorBrush>(currentPalette["Surface.Chrome"]).Color) >= 4.5);
            }

            AssertState(general, active: true, palette);
            AssertState(exclusions, active: false, palette);

            exclusions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            AssertState(general, active: false, palette);
            AssertState(exclusions, active: true, palette);

            var alternate = new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{(theme == "Dark" ? "Light" : "Dark")}.xaml", UriKind.Relative) };
            window.Resources.MergedDictionaries.Remove(palette);
            window.Resources.MergedDictionaries.Add(alternate);
            await Idle();
            AssertState(general, active: false, alternate);
            AssertState(exclusions, active: true, alternate);
        });
}
