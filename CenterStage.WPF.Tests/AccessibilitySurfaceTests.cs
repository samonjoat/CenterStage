using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Helpers;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBox = System.Windows.Controls.TextBox;
using ThemeMode = CenterStage.Core.Settings.ThemeMode;
using Window = System.Windows.Window;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class AccessibilitySurfaceTests
{
    [Theory]
    [InlineData("Light", ThemeMode.Light)]
    [InlineData("Dark", ThemeMode.Dark)]
    [InlineData("System (match Windows)", ThemeMode.System)]
    public Task ThemeChoiceRoundTripsThroughAutomation(string name, ThemeMode expected) => RunAsync(async () =>
    {
        using var dir = new TempDir();
        foreach (var reopening in new[] { false, true })
        {
            using var settings = new SettingsService(dir.File("settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings, theme);
            var page = new GeneralSettingsPage { DataContext = model };
            var window = CreateWindow(page, offscreen: false, style: WindowStyle.ToolWindow);
            try
            {
                window.Show(); await Idle();
                var choices = Descendants(page).OfType<RadioButton>().Where(r => r.GroupName == "ThemeMode").Select(Peer)
                    .ToDictionary(p => p.GetName(), p => Assert.IsAssignableFrom<ISelectionItemProvider>(p.GetPattern(PatternInterface.SelectionItem)));
                Assert.Equal(3, choices.Count);
                if (!reopening)
                {
                    choices[expected == ThemeMode.Light ? "Dark" : "Light"].Select();
                    await Idle();
                    Assert.False(choices[name].IsSelected);
                    choices[name].Select(); await Idle();
                }
                Assert.Equal(name, Assert.Single(choices, entry => entry.Value.IsSelected).Key);
                Assert.Equal(expected, settings.LoadSettings().Theme);
            }
            finally { window.Close(); }
        }
    });

    [Fact]
    public Task ShortcutInstructionsAndControls_FollowConfigurationChanges() =>
        WithSettingsPageAsync<GeneralSettingsPage>(async (page, model, _) =>
        {
            var instructions = page.ShortcutSummary;
            foreach (var (key, count, timeout, expectedText) in new[] { ("Control", 3, 1600, "3 times"), ("Alt", 3, 1400, "3 times"), ("Shift", 2, 800, "2 times") })
            {
                model.Hotkey = key; model.HotkeyPressCount = count; model.HotkeyTimeoutMilliseconds = timeout;
                await Idle();
                Assert.Contains(expectedText, Assert.IsType<string>(instructions.ToolTip));
                Assert.Equal(key switch { "Control" => "Triple-tap Ctrl", "Alt" => "Triple-tap Alt", _ => "Double-tap Shift" }, instructions.Text);
                Assert.True(Assert.IsType<RadioButton>(page.FindName("Modifier" + key)).IsChecked);
                Assert.True(Assert.IsType<RadioButton>(page.FindName("Tap" + count)).IsChecked);
                Assert.Equal(timeout, Assert.IsType<Slider>(page.FindName("timeoutSlider")).Value);
            }
        });

    [Fact]
    public Task GeneralPauseStatus_ExposesMessageUntilResumed() =>
        WithMainWindowAsync(async (window, _) =>
        {
            var page = Assert.IsType<GeneralSettingsPage>(window.PageContent.Content);
            var status = Descendants(page).OfType<TextBlock>().Single(text =>
                AutomationProperties.GetHelpText(text) == "Automatic centering status");
            Assert.True(status.IsVisible);
            Assert.Equal("CenterStage is paused. Automatic centering and the keyboard shortcut are off.", status.Text);
            Assert.Equal(status.Text, Peer(status).GetName());
            Assert.Equal(AutomationLiveSetting.Polite, Peer(status).GetLiveSetting());
            var resume = Assert.IsType<Button>(window.FindName("ResumeButton"));
            Assert.IsAssignableFrom<IInvokeProvider>(Peer(resume).GetPattern(PatternInterface.Invoke)).Invoke();
            await Idle();
            Assert.False(status.IsVisible);
        }, prepare: s => s.UpdateSettings(v => v.IsEnabled = false));

    [Fact]
    public Task GeneralIdentifiesItsSettingsSections() => ShowAsync<GeneralSettingsPage>(page =>
    {
        var texts = Descendants(page).OfType<TextBlock>().ToArray();
        foreach (var (title, level) in new[] { ("Behavior", AutomationHeadingLevel.Level2),
            ("Shortcut", AutomationHeadingLevel.Level2),
            ("Theme", AutomationHeadingLevel.None),
            ("Minimize to tray", AutomationHeadingLevel.None) })
        {
            var peer = Peer(Assert.Single(texts, text => text.Text == title));
            Assert.Equal(title, peer.GetName());
            Assert.Equal(level, peer.GetHeadingLevel());
        }
    });

    [Fact]
    public Task ExclusionSearchKeepsNameWhileTyping() => ShowAsync<ExclusionsPage>(async page =>
    {
        var search = Assert.IsType<TextBox>(page.FindName("SearchTextBox"));
        var peer = Peer(search);
        var value = Assert.IsAssignableFrom<IValueProvider>(peer.GetPattern(PatternInterface.Value));
        Assert.Empty(value.Value);
        Assert.Equal("Search exclusions", peer.GetName());
        value.SetValue("player");
        await Idle();
        Assert.Equal("player", value.Value);
        Assert.Equal("Search exclusions", peer.GetName());
    });

    [Fact]
    public Task ExclusionListTitleExposesHeading() => ShowAsync<ExclusionsPage>(page =>
    {
        var texts = Descendants(page).OfType<TextBlock>().ToArray();
        var heading = Peer(Assert.Single(texts, text => text.Text == "Excluded apps"));
        Assert.Equal("Excluded apps", heading.GetName());
        Assert.Equal(AutomationHeadingLevel.Level2, heading.GetHeadingLevel());
        var caption = Assert.Single(texts, text => text.Text == "Excluded apps are skipped during automatic centering. Manual shortcut behavior follows your General setting.");
        Assert.Equal(AutomationHeadingLevel.None, Peer(caption).GetHeadingLevel());
    });

    [Fact]
    public Task LoggingSwitchExposesVisibleLabel() => ShowAsync<DebugLogsPage>(page =>
    {
        var label = Assert.Single(Descendants(page).OfType<TextBlock>(), text => text.Text == "Enable logging");
        Assert.Equal(label.Text, Peer(page.FileLoggingSwitch).GetName());
        Assert.Equal(AutomationHeadingLevel.Level1, Peer(page).GetHeadingLevel());
    });

    [Fact]
    public Task StatisticsIdentifiesItsReportSections() => ShowAsync<StatisticsPage>(page =>
    {
        var texts = Descendants(page).OfType<TextBlock>().ToArray();
        foreach (var (title, level) in new[] { ("Statistics", AutomationHeadingLevel.Level1),
            ("Centered", AutomationHeadingLevel.Level2),
            ("Top Applications", AutomationHeadingLevel.Level2),
            ("Success Rate", AutomationHeadingLevel.None) })
            Assert.Equal(level, Peer(Assert.Single(texts, text => text.Text == title)).GetHeadingLevel());
    });

    [Fact]
    public Task AboutExposesItsHeadingStructure() => ShowAsync<AboutPage>(page =>
    {
        var texts = Descendants(page).OfType<TextBlock>().ToArray();
        foreach (var (title, level) in new[] { ("CenterStage", AutomationHeadingLevel.Level1),
            ("Center the active window", AutomationHeadingLevel.Level2), ("System tray", AutomationHeadingLevel.Level2),
            ("Local data", AutomationHeadingLevel.Level2) })
            Assert.Equal(level, Peer(Assert.Single(texts, text => text.Text == title)).GetHeadingLevel());
        Assert.Equal(AutomationHeadingLevel.None, Peer(Assert.IsType<TextBlock>(page.FindName("AboutShortcut"))).GetHeadingLevel());
    });

    [Fact]
    public Task SelectedShortcutFollowsSettings() =>
        WithSettingsPageAsync<GeneralSettingsPage>(async (page, model, _) =>
        {
            var handle = new WindowInteropHelper(Window.GetWindow(page)!).Handle;
            foreach (var key in new[] { "Control", "Alt", "Shift" })
            {
                var exposed = await Task.Run(() => AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "Modifier" + key)), TestContext.Current.CancellationToken);
                Assert.NotNull(exposed);
                model.Hotkey = key;
                await Idle();
                var selected = Assert.Single(Descendants(page).OfType<RadioButton>(), r => r.GroupName == "Modifier" && r.IsChecked == true);
                Assert.Equal("Modifier " + key, Peer(selected).GetName());
                Assert.True(Assert.IsAssignableFrom<ISelectionItemProvider>(Peer(selected).GetPattern(PatternInterface.SelectionItem)).IsSelected);
            }
        });

    [Fact]
    public Task ShortcutSliderAutomation_ReportsRangesAndTracksSettingChanges() =>
        WithSettingsPageAsync<GeneralSettingsPage>(async (page, model, _) =>
        {
            IRangeValueProvider RangeFor(string name) => Assert.IsAssignableFrom<IRangeValueProvider>(
                Peer(Assert.IsType<Slider>(page.FindName(name))).GetPattern(PatternInterface.RangeValue));
            static void AssertRange(IRangeValueProvider range, double min, double max, double value)
            { Assert.Equal(min, range.Minimum); Assert.Equal(max, range.Maximum); Assert.Equal(value, range.Value); }

            Assert.Null(page.FindName("Tap4"));
            Assert.Null(page.FindName("Tap5"));
            var presses = Enumerable.Range(2, 2).ToDictionary(n => n, n => Assert.IsAssignableFrom<ISelectionItemProvider>(
                Peer((RadioButton)page.FindName("Tap" + n)).GetPattern(PatternInterface.SelectionItem)));
            var timeout = RangeFor("timeoutSlider");
            Assert.Equal(model.HotkeyPressCount, Assert.Single(presses, p => p.Value.IsSelected).Key);
            AssertRange(timeout, 300, 2000, model.HotkeyTimeoutMilliseconds);

            var nextCount = model.HotkeyPressCount == 3 ? 2 : 3;
            var nextTimeout = model.HotkeyTimeoutMilliseconds == 2000 ? 300 : 2000;
            model.HotkeyPressCount = nextCount;
            model.HotkeyTimeoutMilliseconds = nextTimeout;
            await Idle();
            Assert.Equal(nextCount, Assert.Single(presses, p => p.Value.IsSelected).Key);
            AssertRange(timeout, 300, 2000, nextTimeout);
        });

    [Fact]
    public Task WindowGlyphsAndTopNavigation_HaveStableActionNamesAndKeyboardFocus() =>
        WithMainWindowAsync(async (window, _) =>
        {
            foreach (var (name, purpose) in new[] { ("MinimizeButton", "Minimize to tray"), ("CloseButton", "Close to tray"),
                ("GeneralNavButton", "General Settings"), ("ExclusionsNavButton", "Application Exclusions"),
                ("AboutNavButton", "About"), ("LogsNavButton", "Logs"), ("StatisticsNavButton", "Statistics") })
            {
                var button = Assert.IsType<Button>(window.FindName(name));
                Assert.Equal(purpose, Peer(button).GetName());
                Assert.NotNull(button.FocusVisualStyle);
            }
            foreach (var toggle in new[] { window.StatisticsNavButton, window.LogsNavButton, window.GeneralNavButton })
            {
                Assert.Same(toggle, Keyboard.Focus(toggle));
                KeyDown(toggle, Key.Enter);
                await Idle();
                Assert.Equal("Active", toggle.Tag);
                Assert.Equal("Selected", Peer(toggle).GetItemStatus());
                Assert.Same(toggle, Keyboard.FocusedElement);
                Assert.True(toggle.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                var next = Assert.IsAssignableFrom<FrameworkElement>(Keyboard.FocusedElement);
                Assert.NotSame(toggle, next);
                Assert.True(next.IsVisible);
                Assert.Same(window, Window.GetWindow(next));
            }
        }, showActivated: true);

    [Fact]
    public Task MinimizeToTray_HidesWithoutClosing_AndCanBeShownAgain() => RunAsync(async () =>
    {
        using var dir = new TempDir();
        using var settings = new SettingsService(dir.File("settings.json"));
        using var theme = new ThemeService(settings, () => false, false);
        var window = new MainWindow(settings, theme) { ShowActivated = false, ShowInTaskbar = false };
        var closed = false;
        window.Closed += (_, _) => closed = true;
        try
        {
            var minimize = Assert.IsType<Button>(window.FindName("MinimizeButton"));
            var close = Assert.IsType<Button>(window.FindName("CloseButton"));
            Assert.Equal("Minimize to tray", minimize.ToolTip);
            Assert.Equal("Close to tray", close.ToolTip);
            for (var cycle = 0; cycle < 2; cycle++)
            {
                window.Show(); await Idle();
                Assert.True(window.IsVisible);
                ((IInvokeProvider)Peer(minimize).GetPattern(PatternInterface.Invoke)!).Invoke();
                await Idle();
                Assert.False(window.IsVisible);
                Assert.False(closed);
            }
            window.Show(); await Idle();
            Assert.True(window.IsVisible);
            ((IInvokeProvider)Peer(close).GetPattern(PatternInterface.Invoke)!).Invoke();
            await Idle();
            Assert.True(closed);
            Assert.False(Dispatcher.CurrentDispatcher.HasShutdownStarted);
        }
        finally { if (!closed) window.Close(); }
    });

    [Fact]
    public Task GeneralFields_ExposePurposeNamesAndRangeOrTogglePatterns() => ShowAsync<GeneralSettingsPage>(page =>
    {
        foreach (var (name, purpose) in new[] { ("ModifierControl", "Modifier Control"),
            ("Tap2", "2 taps"), ("timeoutSlider", "Shortcut timeout in milliseconds") })
        {
            var element = Assert.IsAssignableFrom<FrameworkElement>(page.FindName(name));
            Assert.Equal(purpose, Peer(element).GetName());
            Assert.NotNull(Peer(element).GetPattern(element is Slider ? PatternInterface.RangeValue : PatternInterface.SelectionItem));
        }
        foreach (var (name, purpose) in new[]
        {
            ("MinimizeToTraySwitch", "Minimize to tray"),
            ("StartWithWindowsSwitch", "Launch on startup"),
            ("AutoCenterNewWindowsSwitch", "Automatically center new windows"),
            ("ShowNotificationsSwitch", "Show notifications"),
            ("AllowManualCenteringOfExcludedAppsSwitch", "Allow manual centering of excluded applications")
        })
        {
            var toggle = Assert.IsType<ToggleButton>(page.FindName(name));
            Assert.Equal(purpose, Peer(toggle).GetName());
            Assert.NotNull(Peer(toggle).GetPattern(PatternInterface.Toggle));
            Assert.NotNull(toggle.FocusVisualStyle);
        }
    });

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public async Task ExclusionSelectionAndKeyboardActions_UseThemeRoles_AndStatusExposesTheActualError(string themeName)
    {
        TextBlock? status = null;
        await WithSettingsPageAsync<ExclusionsPage>(async (page, model, _) =>
        {
            var input = Assert.IsType<TextBox>(page.FindName("ExclusionTextBox"));
            var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
            Assert.Equal("Application executable name", Peer(input).GetName());
            Assert.Equal("Excluded applications", Peer(list).GetName());
            input.Text = "CenterStageNonexistentFixture" + Guid.NewGuid().ToString("N");
            KeyDown(input, Key.Enter);
            await Idle();
            Assert.Single(model.ExcludedApplications);
            list.SelectedIndex = 0;
            await Dispatcher.Yield(DispatcherPriority.Background);
            var item = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(0));
            var foreground = Assert.IsType<SolidColorBrush>(item.Foreground).Color;
            var background = Assert.IsType<SolidColorBrush>(item.Background).Color;
            Assert.True(EnhancedThemeSystemTests.Contrast(foreground, background) >= 4.5);
            var label = Descendants(item).OfType<TextBlock>().Single(text => text.Text == model.ExcludedApplications[0]);
            Assert.Equal(foreground, Assert.IsType<SolidColorBrush>(label.Foreground).Color);
            KeyDown(list, Key.Delete);
            Assert.Empty(model.ExcludedApplications);
            input.Text = @"\\untrusted.invalid\share\app.exe";
            KeyDown(input, Key.Enter);
            await Dispatcher.Yield(DispatcherPriority.Background);
            status = Descendants(page).OfType<TextBlock>().Single(text => AutomationProperties.GetHelpText(text) == "Exclusion save status");
            Assert.Contains("executable names", Peer(status).GetName());
            Assert.Equal(AutomationLiveSetting.Polite, Peer(status).GetLiveSetting());
            Assert.True(StatusAnnouncement.IsListening(status));
            Assert.Equal(@"\\untrusted.invalid\share\app.exe", input.Text);
        }, configurePage: page => page.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{themeName}.xaml", UriKind.Relative) }));
        await RunAsync(async () =>
        {
            await Idle();
            Assert.NotNull(status);
            Assert.False(StatusAnnouncement.IsListening(status));
        });
    }

    [Fact]
    public Task EquivalentExclusionNamesRoundTripAsOneRule() =>
        WithSettingsPageAsync<ExclusionsPage>((page, _, settings) =>
        {
            const string canonical = "equivalent-fixture.exe";
            var input = Assert.IsType<TextBox>(page.FindName("ExclusionTextBox"));
            var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
            foreach (var spelling in new[] { canonical, "EQUIVALENT-Fixture" }) { input.Text = spelling; KeyDown(input, Key.Enter); }
            Assert.Equal(canonical, Assert.Single(list.Items.Cast<string>()));
            using (var reopened = new SettingsService(settings.SettingsPath))
            {
                var saved = reopened.LoadSettings();
                Assert.Equal(canonical, Assert.Single(saved.ExcludedApplications));
                Assert.Equal(canonical, Assert.Single(saved.GetExcludedApplications()));
            }
            list.SelectedItem = canonical;
            KeyDown(list, Key.Delete);
            Assert.Empty(list.Items);
            using var afterRemoval = new SettingsService(settings.SettingsPath);
            var cleared = afterRemoval.LoadSettings();
            Assert.Empty(cleared.ExcludedApplications);
            Assert.Empty(cleared.GetExcludedApplications());
            return Task.CompletedTask;
        });

    [Fact]
    public Task FailedRemovalPreservesExclusionUntilRetry() =>
        WithSettingsPageAsync<ExclusionsPage>(async (page, model, settings) =>
        {
            const string target = "remove-fixture.exe", other = "keep-fixture.exe";
            var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
            var status = Descendants(page).OfType<TextBlock>().Single(text => AutomationProperties.GetHelpText(text) == "Exclusion save status");
            using (File.Open(settings.SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                list.SelectedItem = target;
                KeyDown(list, Key.Delete);
                await Idle();
                Assert.Contains(target, list.Items.Cast<string>());
                Assert.Contains(other, list.Items.Cast<string>());
                Assert.True(status.IsVisible);
                Assert.False(string.IsNullOrWhiteSpace(model.SaveError));
                Assert.Equal(model.SaveError, status.Text);
            }
            list.SelectedItem = target;
            KeyDown(list, Key.Delete);
            await Idle();
            Assert.Empty(status.Text);
            Assert.Equal(other, Assert.Single(list.Items.Cast<string>()));
            using var reopened = new SettingsService(settings.SettingsPath);
            Assert.Equal(other, Assert.Single(reopened.LoadSettings().GetExcludedApplications()));
        }, prepare: s => s.UpdateSettings(v => v.ExcludedApplications.AddRange(["remove-fixture.exe", "keep-fixture.exe"])));

    [Fact]
    public Task ExclusionSaveRetry_PreservesInputUntilCommitted() =>
        WithSettingsPageAsync<ExclusionsPage>(async (page, model, settings) =>
        {
            const string name = "retry-fixture.exe";
            var input = Assert.IsType<TextBox>(page.FindName("ExclusionTextBox"));
            var status = Descendants(page).OfType<TextBlock>().Single(text => AutomationProperties.GetHelpText(text) == "Exclusion save status");
            input.Text = name;
            using (File.Open(settings.SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                KeyDown(input, Key.Enter);
                await Idle();
                Assert.Equal(name, input.Text);
                Assert.Empty(model.ExcludedApplications);
                Assert.True(status.IsVisible);
                Assert.False(string.IsNullOrWhiteSpace(model.SaveError));
                Assert.Equal(model.SaveError, status.Text);
            }
            KeyDown(input, Key.Enter);
            await Idle();
            Assert.Empty(input.Text);
            Assert.Empty(status.Text);
            Assert.Equal(name, Assert.Single(model.ExcludedApplications));
            using var reopened = new SettingsService(settings.SettingsPath);
            Assert.Equal(name, Assert.Single(reopened.LoadSettings().GetExcludedApplications()));
        }, prepare: s => s.UpdateSettings(v => v.IsEnabled = false));

    [Fact]
    public Task AddFollowsTypedName() =>
        WithSettingsPageAsync<ExclusionsPage>((page, model, _) =>
        {
            var input = Assert.IsType<TextBox>(page.FindName("ExclusionTextBox"));
            var add = Peer(Descendants(page).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Add exclusion"));
            Assert.False(add.IsEnabled());
            input.Text = "   ";
            Assert.False(add.IsEnabled());
            input.Text = "typed-name.exe";
            Assert.True(add.IsEnabled());
            KeyDown(input, Key.Enter);
            Assert.Equal("typed-name.exe", Assert.Single(model.ExcludedApplications));
            Assert.Empty(input.Text);
            Assert.False(add.IsEnabled());
            return Task.CompletedTask;
        });

    [Fact]
    public Task AddRecognisesAnExistingExclusion() =>
        WithSettingsPageAsync<ExclusionsPage>((page, model, _) =>
        {
            var input = Assert.IsType<TextBox>(page.FindName("ExclusionTextBox"));
            var add = new ButtonAutomationPeer(Assert.IsType<Button>(page.FindName("AddButton")));
            input.Text = "editor.exe";
            Assert.False(add.IsEnabled(), "Add must be unavailable for an existing exclusion.");
            input.Text = "new-app";
            Assert.True(add.IsEnabled());
            input.Text = "EDITOR";
            Assert.False(add.IsEnabled());
            model.RemoveExclusion("editor.exe");
            Assert.True(add.IsEnabled());
            return Task.CompletedTask;
        }, prepare: s => s.UpdateSettings(v => v.ExcludedApplications.Add("editor.exe")));

    [Fact]
    public Task RemoveAvailabilityTracksVisibleSelection() =>
        WithSettingsPageAsync<ExclusionsPage>((page, _, _) =>
        {
            var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
            var remove = Peer(Descendants(page).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Remove selected exclusion"));
            Assert.Null(list.SelectedItem);
            Assert.False(remove.IsEnabled());
            list.SelectedItem = "editor.exe";
            Assert.True(remove.IsEnabled());
            Assert.IsType<TextBox>(page.FindName("SearchTextBox")).Text = "player";
            Assert.Null(list.SelectedItem);
            Assert.False(remove.IsEnabled());
            return Task.CompletedTask;
        }, prepare: s => s.UpdateSettings(v => v.ExcludedApplications.AddRange(["editor.exe", "player.exe"])));

    [Fact]
    public Task EscapeClearsOnlyAnActiveExclusionSearch() =>
        WithSettingsPageAsync<ExclusionsPage>((page, _, _) =>
        {
            var search = Assert.IsType<TextBox>(page.FindName("SearchTextBox"));
            var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
            Assert.Same(search, Keyboard.Focus(search));
            search.Text = "play";
            Assert.Equal("player.exe", Assert.Single(list.Items.Cast<string>()));
            var handled = KeyDown(search, Key.Escape);
            Assert.Empty(search.Text);
            Assert.True(handled);
            Assert.Equal(new[] { "editor.exe", "player.exe" }, list.Items.Cast<string>());
            Assert.Same(search, Keyboard.FocusedElement);
            Assert.False(KeyDown(search, Key.Escape));
            return Task.CompletedTask;
        }, prepare: s => s.UpdateSettings(v => v.ExcludedApplications.AddRange(["editor.exe", "player.exe"])), showActivated: true);

    [Fact]
    public Task ExclusionShortcutsStayWithTheFilteredListAndNeverDeleteFromAnEditor() =>
        WithSettingsPageAsync<ExclusionsPage>(async (page, _, _) =>
        {
            var search = page.SearchTextBox;
            var list = page.ExclusionListBox;
            search.Text = "play";
            list.SelectedIndex = 0;
            Assert.Equal("player.exe", list.SelectedItem);
            KeyDown(page.ExclusionTextBox, Key.Delete);
            Assert.Equal("player.exe", Assert.Single(list.Items.Cast<string>()));
            Assert.True(KeyDown(list, Key.Escape));
            Assert.Empty(search.Text);
            Assert.Equal(2, list.Items.Count);
            Assert.False(KeyDown(list, Key.Escape));
            list.SelectedItem = "editor.exe";
            Assert.True(KeyDown(page.RemoveButton, Key.Delete));
            await Idle();
            Assert.Equal("player.exe", Assert.Single(list.Items.Cast<string>()));
        }, prepare: s => s.UpdateSettings(v => v.ExcludedApplications.AddRange(["editor.exe", "player.exe"])));

    [Fact]
    public Task FilteredDelete_RemovesOnlySelectedRule() =>
        WithSettingsPageAsync<ExclusionsPage>(async (page, _, _) =>
        {
            var search = Assert.IsType<TextBox>(page.FindName("SearchTextBox"));
            var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
            Assert.Equal(new[] { "editor.exe", "player.exe" }, list.Items.Cast<string>());
            search.Text = "player";
            Assert.Equal("player.exe", Assert.Single(list.Items.Cast<string>()));
            list.SelectedItem = list.Items[0];
            KeyDown(list, Key.Delete);
            await Idle();
            Assert.Empty(list.Items);
            search.Clear();
            Assert.Equal("editor.exe", Assert.Single(list.Items.Cast<string>()));
        }, prepare: s => s.UpdateSettings(v => v.ExcludedApplications.AddRange(["editor.exe", "player.exe"])),
        afterClose: path =>
        {
            using var reopened = new SettingsService(path);
            Assert.Equal("editor.exe", Assert.Single(reopened.LoadSettings().GetExcludedApplications()));
        });
}
