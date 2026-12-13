using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CenterStage.Core.Settings;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;
using RadioButton = System.Windows.Controls.RadioButton;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class HciGeneralSettingsTests
{
    [Fact]
    public Task GeneralHasOnePageHeadingAndUsesTheAppThemeRadioStyle() =>
        WithSettingsPageAsync<GeneralSettingsPage>((page, _, _) =>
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
    public Task MasterSwitchAndResumeButtonFollowBothLocalAndExternalChanges() =>
        WithSettingsPageAsync<GeneralSettingsPage>(async (page, model, settings) =>
        {
            model.AutoCenterNewWindows = false;
            var toggle = Assert.IsType<ToggleButton>(page.FindName("EnableCenterStageSwitch"));
            var resume = Assert.IsType<Button>(page.FindName("ResumeButton"));
            var peer = Peer(toggle);
            Assert.Equal("Enable CenterStage", peer.GetName());
            var provider = Assert.IsAssignableFrom<IToggleProvider>(peer.GetPattern(PatternInterface.Toggle));
            foreach (var enabled in new[] { false, true })
            {
                provider.Toggle();
                await Idle();
                Assert.Equal(enabled, toggle.IsChecked);
                Assert.Equal(enabled, model.IsEnabled);
                Assert.Equal(enabled, settings.LoadSettings().IsEnabled);
                Assert.Equal(!enabled, model.IsPaused);
                Assert.Equal(!enabled, resume.IsVisible);
                Assert.False(settings.LoadSettings().AutoCenterNewWindows);
            }

            settings.UpdateSettings(s => s.IsEnabled = false);
            await Idle();
            Assert.False(toggle.IsChecked);
            Assert.True(resume.IsVisible);
            resume.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Assert.True(toggle.IsChecked);
            Assert.False(resume.IsVisible);
        });

    [Fact]
    public Task LegacyTimeoutIsPreservedOnOpenUntilTheSliderIsEdited()
    {
        string? originalFile = null;
        return WithSettingsPageAsync<GeneralSettingsPage>(async (page, _, settings) =>
        {
            var slider = Assert.IsType<Slider>(page.FindName("timeoutSlider"));
            Assert.Equal(300d, slider.Minimum);
            Assert.Equal(2000d, slider.Maximum);
            Assert.Equal(300d, slider.Value);
            Assert.Contains(Descendants(page).OfType<TextBlock>(), text => text.Text == "100ms");
            Assert.Equal(originalFile, File.ReadAllText(settings.SettingsPath));
            Assert.IsAssignableFrom<IRangeValueProvider>(Peer(slider).GetPattern(PatternInterface.RangeValue)).SetValue(400);
            await Idle();
            using var reopened = new SettingsService(settings.SettingsPath);
            Assert.Equal(TimeSpan.FromMilliseconds(400), reopened.LoadSettings().HotkeyTimeout);
        }, prepare: settings =>
        {
            settings.UpdateSettings(s => s.HotkeyTimeout = TimeSpan.FromMilliseconds(100));
            originalFile = File.ReadAllText(settings.SettingsPath);
        });
    }
}
