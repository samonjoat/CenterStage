using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CenterStage.Core.Settings;
using CenterStage.WPF.Helpers;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using MaterialDesignThemes.Wpf;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class HciShellNavigationTests
{
    [Fact]
    public void FirstLaunchShowsNavigationLabels() => Assert.False(new AppSettings().IsSidebarCollapsed);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SidebarChevronPointsInDirectionOfNextClick(bool collapsed) =>
        WithMainWindowAsync((window, _) =>
        {
            var toggle = (Button)window.FindName("ToggleSidebarButton");
            var icon = (PackIcon)window.FindName("ToggleIcon");
            var label = (TextBlock)window.FindName("GeneralLabel");

            void AssertSidebar(bool isCollapsed)
            {
                Assert.Equal(isCollapsed ? Visibility.Collapsed : Visibility.Visible, label.Visibility);
                Assert.Equal(isCollapsed ? PackIconKind.ChevronDoubleRight : PackIconKind.ChevronDoubleLeft, icon.Kind);
            }

            AssertSidebar(collapsed);
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AssertSidebar(!collapsed);
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AssertSidebar(collapsed);
            return Task.CompletedTask;
        }, prepare: s => s.UpdateSettings(v => v.IsSidebarCollapsed = collapsed));

    [Fact]
    public Task SidebarToggleHasHoverAndPressBackgrounds() =>
        WithMainWindowAsync((window, _) =>
        {
            var toggle = (Button)window.FindName("ToggleSidebarButton");
            var triggers = toggle.Template.Triggers.OfType<Trigger>();

            void AssertBackground(DependencyProperty property, string brushKey)
            {
                var trigger = Assert.Single(triggers, t => t.Property == property && Equals(t.Value, true));
                var setter = Assert.Single(trigger.Setters.OfType<Setter>(),
                    s => s.TargetName == "Bd" && s.Property == Border.BackgroundProperty);
                Assert.Equal(brushKey, Assert.IsType<DynamicResourceExtension>(setter.Value).ResourceKey);
            }

            AssertBackground(UIElement.IsMouseOverProperty, "BtnHover");
            AssertBackground(Button.IsPressedProperty, "BtnPressed");
            return Task.CompletedTask;
        });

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
    public Task ActiveSidebarButton_UsesThemeSelectedColors_AcrossNavigationAndThemeSwitch(string theme) =>
        WithMainWindowAsync(async (window, _) =>
        {
            var palette = new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) };
            window.Resources.MergedDictionaries.Add(palette);
            await Idle();

            var general = (Button)window.FindName("GeneralNavButton");
            var exclusions = (Button)window.FindName("ExclusionsNavButton");
            var generalLabel = (TextBlock)window.FindName("GeneralLabel");
            var exclusionsLabel = (TextBlock)window.FindName("ExclusionsLabel");

            void AssertState(Button button, TextBlock label, bool active, ResourceDictionary currentPalette)
            {
                var border = Assert.IsType<Border>(button.Template.FindName("Bd", button));
                var icon = Assert.Single(Descendants(button).OfType<PackIcon>());
                var expectedBg = active ? Assert.IsType<SolidColorBrush>(currentPalette["Nav.Selected"]).Color : Colors.Transparent;
                var expectedFg = Assert.IsType<SolidColorBrush>(currentPalette[active ? "Nav.Selected.Text" : "Text.Primary"]).Color;
                Assert.Equal(expectedBg, Assert.IsType<SolidColorBrush>(border.Background).Color);
                Assert.Equal(expectedFg, Assert.IsType<SolidColorBrush>(label.Foreground).Color);
                Assert.Equal(expectedFg, Assert.IsType<SolidColorBrush>(icon.Foreground).Color);
            }

            AssertState(general, generalLabel, active: true, palette);
            AssertState(exclusions, exclusionsLabel, active: false, palette);

            exclusions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            AssertState(general, generalLabel, active: false, palette);
            AssertState(exclusions, exclusionsLabel, active: true, palette);

            var alternate = new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{(theme == "Dark" ? "Light" : "Dark")}.xaml", UriKind.Relative) };
            window.Resources.MergedDictionaries.Remove(palette);
            window.Resources.MergedDictionaries.Add(alternate);
            await Idle();
            AssertState(general, generalLabel, active: false, alternate);
            AssertState(exclusions, exclusionsLabel, active: true, alternate);
        });
}
