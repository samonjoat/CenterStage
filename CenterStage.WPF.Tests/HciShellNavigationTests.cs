using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Helpers;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using MaterialDesignThemes.Wpf;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class HciShellNavigationTests
{
    [Fact]
    public void FirstLaunchShowsNavigationLabels() => Assert.False(new AppSettings().IsSidebarCollapsed);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SidebarChevronPointsInDirectionOfNextClick(bool collapsed) => WithWindow(window =>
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
    }, collapsed);

    [Fact]
    public Task SidebarToggleHasHoverAndPressBackgrounds() => WithWindow(window =>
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
    public Task ExclusionsOwnsSaveErrorsUntilReturningToGeneral() => WithWindow(async window =>
    {
        var status = (TextBlock)window.FindName("WindowSaveErrorText");
        var content = (ContentControl)window.FindName("PageContent");
        var model = Assert.IsType<SettingsViewModel>(window.DataContext);
        Assert.IsType<GeneralSettingsPage>(content.Content);
        Assert.Equal(Visibility.Collapsed, status.Visibility);
        Assert.True(StatusAnnouncement.IsListening(status));

        ((Button)window.FindName("ExclusionsNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.IsType<ExclusionsPage>(content.Content);
        model.AddExclusion(@"C:\invalid\sample.exe");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.False(string.IsNullOrWhiteSpace(model.SaveError));
        Assert.Equal(model.SaveError, status.Text);
        Assert.False(status.IsVisible);
        Assert.False(StatusAnnouncement.GetEnabled(status));
        Assert.False(StatusAnnouncement.IsListening(status));

        ((Button)window.FindName("GeneralNavButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.IsType<GeneralSettingsPage>(content.Content);
        Assert.True(status.IsVisible);
        Assert.True(StatusAnnouncement.GetEnabled(status));
        Assert.True(StatusAnnouncement.IsListening(status));
        model.AddExclusion("sample.exe");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal(Visibility.Collapsed, status.Visibility);
    });

    private static Task WithWindow(Func<MainWindow, Task> check, bool collapsed = false) => WpfTestThread.Run(async () =>
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.");
        try
        {
            using var settings = new SettingsService(Path.Combine(root.FullName, "settings.json"));
            settings.UpdateSettings(value => value.IsSidebarCollapsed = collapsed);
            using var theme = new ThemeService(settings, () => false, false);
            var window = new MainWindow(settings, theme)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false
            };
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await check(window);
            }
            finally { window.Close(); }
        }
        finally { root.Delete(true); }
    }, TestContext.Current.CancellationToken);
}
