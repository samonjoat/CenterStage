using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CenterStage.Core.Settings;
using CenterStage.WPF.ViewModels;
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
            Assert.Equal(AutomationHeadingLevel.Level1, Peer(page).GetHeadingLevel());
            Assert.Equal("General", Peer(page).GetName());

            Assert.True(page.ThemeModeSystem.IsChecked);
            var choices = Descendants(page).OfType<RadioButton>().Where(radio => radio.GroupName == "ThemeMode").ToArray();
            Assert.Equal(new[] { "Light", "Dark", "System (match Windows)" },
                choices.Select(radio => Peer(radio).GetName()));
            Assert.All(choices, radio =>
            {
                Assert.Same(page.FindResource("SegmentedRadioStyle"), radio.Style);
                Assert.Equal(Peer(radio).GetName(), radio.ToolTip);
                Assert.IsType<MaterialDesignThemes.Wpf.PackIcon>(radio.Content);
                Assert.NotNull(radio.FocusVisualStyle);
            });
            return Task.CompletedTask;
        });

    [Fact]
    public Task MasterSwitchAndResumeButtonFollowBothLocalAndExternalChanges() =>
        WithMainWindowAsync(async (page, settings) =>
        {
            var model = Assert.IsType<SettingsViewModel>(page.DataContext);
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
                Assert.Equal(!enabled, page.PausedPill.IsVisible);
                Assert.Contains(resume, Descendants(page.PausedPill));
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
    public Task HighContrastSliderShowsRemainingRangeAgainstWindow() =>
        WithSettingsPageAsync<GeneralSettingsPage>(async (page, _, _) =>
        {
            page.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri("/CenterStage;component/Themes/HighContrast.xaml", UriKind.Relative) });
            await Idle();
            var slider = page.timeoutSlider;
            var track = Assert.IsType<Track>(slider.Template.FindName("PART_Track", slider));
            var empty = Assert.Single(Descendants(track.IncreaseRepeatButton).OfType<Border>());
            Assert.Equal(new Thickness(1), empty.BorderThickness);
            Assert.Equal(SystemColors.WindowTextColor, Assert.IsType<System.Windows.Media.SolidColorBrush>(empty.BorderBrush).Color);
            Assert.Equal(SystemColors.WindowColor, Assert.IsType<System.Windows.Media.SolidColorBrush>(empty.Background).Color);
        });

    [Fact]
    public Task ModifierSelectionPersistsAndPreviewLeavesTheSettingsAlone() =>
        WithSettingsPageAsync<GeneralSettingsPage>(async (page, _, settings) =>
        {
            var control = Assert.IsAssignableFrom<ISelectionItemProvider>(Peer(page.ModifierControl).GetPattern(PatternInterface.SelectionItem));
            control.Select(); await Idle();
            using var reopened = new SettingsService(settings.SettingsPath);
            Assert.Equal("Control", reopened.LoadSettings().Hotkey);
            Assert.Equal("Triple-tap Ctrl", page.ShortcutSummary.Text);
            var saved = File.ReadAllText(settings.SettingsPath);
            page.TryShortcutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(SystemParameters.ClientAreaAnimation, page.PreviewOffset.HasAnimatedProperties);
            Assert.Equal(SystemParameters.ClientAreaAnimation, page.PreviewScale.HasAnimatedProperties);
            Assert.Equal(SystemParameters.ClientAreaAnimation, page.PreviewRotate.HasAnimatedProperties);
            Assert.Equal("Test shortcut preview", Peer(page.TryShortcutButton).GetName());
            Assert.Equal(saved, File.ReadAllText(settings.SettingsPath));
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
            Assert.Contains(Descendants(page).OfType<TextBlock>(), text => text.Text == "100 ms");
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
