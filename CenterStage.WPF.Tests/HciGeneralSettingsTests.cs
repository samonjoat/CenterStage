using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class HciGeneralSettingsTests
{
    [Fact]
    public Task GeneralHasOnePageHeadingAndUsesTheAppThemeRadioStyle() => WithPage((page, _, _) =>
    {
        var heading = Assert.Single(Descendants(page).OfType<TextBlock>(), text =>
            AutomationProperties.GetHeadingLevel(text) == AutomationHeadingLevel.Level1);
        Assert.Equal("General", heading.Text);

        var choices = Descendants(page).OfType<RadioButton>().Where(radio => radio.GroupName == "ThemeMode").ToArray();
        Assert.Equal(new[] { "Light", "Dark", "System (match Windows)" },
            choices.Select(radio => Assert.IsType<string>(radio.Content)));
        Assert.All(choices, radio =>
        {
            Assert.Same(DependencyProperty.UnsetValue, radio.ReadLocalValue(FrameworkElement.StyleProperty));
            Assert.Same(page.FindResource(typeof(RadioButton)), radio.Style);
            Assert.NotNull(radio.FocusVisualStyle);
        });
        return Task.CompletedTask;
    });

    [Fact]
    public Task MasterSwitchAndResumeButtonFollowBothLocalAndExternalChanges() => WithPage(async (page, model, settings) =>
    {
        model.AutoCenterNewWindows = false;
        var toggle = Assert.IsType<ToggleButton>(page.FindName("EnableCenterStageSwitch"));
        var resume = Assert.IsType<Button>(page.FindName("ResumeButton"));
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(toggle)!;
        Assert.Equal("Enable CenterStage", peer.GetName());
        var provider = Assert.IsAssignableFrom<IToggleProvider>(peer.GetPattern(PatternInterface.Toggle));
        foreach (var enabled in new[] { false, true })
        {
            provider.Toggle();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(enabled, toggle.IsChecked);
            Assert.Equal(enabled, model.IsEnabled);
            Assert.Equal(enabled, settings.LoadSettings().IsEnabled);
            Assert.Equal(!enabled, model.IsPaused);
            Assert.Equal(!enabled, resume.IsVisible);
            Assert.False(settings.LoadSettings().AutoCenterNewWindows);
        }

        settings.UpdateSettings(s => s.IsEnabled = false);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.False(toggle.IsChecked);
        Assert.True(resume.IsVisible);
        resume.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.True(toggle.IsChecked);
        Assert.False(resume.IsVisible);
    });

    [Fact]
    public Task LegacyTimeoutIsPreservedOnOpenUntilTheSliderIsEdited()
    {
        string? originalFile = null;
        return WithPage(async (page, _, settings) =>
        {
            var slider = Assert.IsType<Slider>(page.FindName("timeoutSlider"));
            Assert.Equal(300d, slider.Minimum);
            Assert.Equal(2000d, slider.Maximum);
            Assert.Equal(300d, slider.Value);
            Assert.Contains(Descendants(page).OfType<TextBlock>(), text => text.Text == "100ms");
            Assert.Equal(originalFile, File.ReadAllText(settings.SettingsPath));
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(slider)!;
            Assert.IsAssignableFrom<IRangeValueProvider>(peer.GetPattern(PatternInterface.RangeValue)).SetValue(400);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            using var reopened = new SettingsService(settings.SettingsPath);
            Assert.Equal(TimeSpan.FromMilliseconds(400), reopened.LoadSettings().HotkeyTimeout);
        }, settings =>
        {
            settings.UpdateSettings(s => s.HotkeyTimeout = TimeSpan.FromMilliseconds(100));
            originalFile = File.ReadAllText(settings.SettingsPath);
        });
    }

    private static Task WithPage(Func<GeneralSettingsPage, SettingsViewModel, SettingsService, Task> check,
        Action<SettingsService>? prepare = null) => WpfTestThread.Run(async () =>
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.General.");
        try
        {
            var path = Path.Combine(root.FullName, "settings.json");
            if (prepare != null)
            {
                using var seed = new SettingsService(path);
                prepare(seed);
            }
            using var settings = new SettingsService(path);
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings, theme);
            var page = new GeneralSettingsPage { DataContext = model };
            var window = new Window { Content = page, Width = 640, Height = 700,
                Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await check(page, model, settings);
            }
            finally { window.Close(); }
        }
        finally { root.Delete(true); }
    }, TestContext.Current.CancellationToken);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
