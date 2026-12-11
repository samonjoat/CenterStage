using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Helpers;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using ThemeMode = CenterStage.Core.Settings.ThemeMode;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using ListBox = System.Windows.Controls.ListBox;
using Window = System.Windows.Window;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class AccessibilitySurfaceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("Light", ThemeMode.Light)]
    [InlineData("Dark", ThemeMode.Dark)]
    [InlineData("System (match Windows)", ThemeMode.System)]
    public Task ThemeChoiceRoundTripsThroughAutomation(string name, ThemeMode expected) => WpfTestThread.Run(async () =>
    {
        foreach (var reopening in new[] { false, true })
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            var page = new GeneralSettingsPage { DataContext = model };
            var window = Host(page);
            try
            {
                window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var choices = Descendants(page).OfType<System.Windows.Controls.RadioButton>().Select(Peer)
                    .ToDictionary(p => p.GetName(), p => Assert.IsAssignableFrom<ISelectionItemProvider>(p.GetPattern(PatternInterface.SelectionItem)));
                Assert.Equal(3, choices.Count);
                if (!reopening)
                {
                    choices[expected == ThemeMode.Light ? "Dark" : "Light"].Select();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.False(choices[name].IsSelected);
                    choices[name].Select(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                }
                Assert.Equal(name, Assert.Single(choices, entry => entry.Value.IsSelected).Key);
                Assert.Equal(expected, settings.LoadSettings().Theme);
            }
            finally { window.Close(); }
        }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ShortcutInstructionsAndControls_FollowConfigurationChanges()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            var page = new GeneralSettingsPage { DataContext = model };
            var window = Host(page);
            try
            {
                window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var instructions = Descendants(page).OfType<TextBlock>().Single(text => text.Text.StartsWith("Configure the hotkey"));
                model.Hotkey = "Control"; model.HotkeyPressCount = 4; model.HotkeyTimeoutMilliseconds = 1600;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Contains("4 times", instructions.Text);
                Assert.Equal("Control", Assert.IsType<System.Windows.Controls.ComboBox>(page.FindName("HotkeyComboBox")).SelectedItem);
                Assert.Equal(4, Assert.IsType<Slider>(page.FindName("pressCountSlider")).Value);
                Assert.Equal(1600, Assert.IsType<Slider>(page.FindName("timeoutSlider")).Value);
                model.Hotkey = "Shift"; model.HotkeyPressCount = 2; model.HotkeyTimeoutMilliseconds = 800;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Contains("2 times", instructions.Text);
                Assert.Equal("Shift", Assert.IsType<System.Windows.Controls.ComboBox>(page.FindName("HotkeyComboBox")).SelectedItem);
                Assert.Equal(2, Assert.IsType<Slider>(page.FindName("pressCountSlider")).Value);
                Assert.Equal(800, Assert.IsType<Slider>(page.FindName("timeoutSlider")).Value);
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact]
    public Task GeneralPauseStatus_ExposesMessageUntilResumed() => WpfTestThread.Run(async () =>
    {
        using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
        settings.UpdateSettings(s => s.IsEnabled = false);
        using var theme = new ThemeService(settings, () => false, false);
        using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
        var page = new GeneralSettingsPage { DataContext = model };
        var window = Host(page);
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var status = Descendants(page).OfType<TextBlock>().Single(text =>
                AutomationProperties.GetHelpText(text) == "Automatic centering status");
            Assert.True(status.IsVisible);
            Assert.Equal("CenterStage is paused. Automatic centering and the keyboard shortcut are off.", status.Text);
            Assert.Equal(status.Text, Peer(status).GetName());
            Assert.Equal(AutomationLiveSetting.Polite, Peer(status).GetLiveSetting());
            var resume = Assert.IsType<Button>(page.FindName("ResumeButton"));
            Assert.IsAssignableFrom<IInvokeProvider>(Peer(resume).GetPattern(PatternInterface.Invoke)).Invoke();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(status.IsVisible);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task GeneralIdentifiesItsThreeSettingsSections() => WpfTestThread.Run(async () =>
    {
        var page = new GeneralSettingsPage();
        var window = Host(page);
        try
        {
            window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var texts = Descendants(page).OfType<TextBlock>().ToArray();
            foreach (var (title, level) in new[] { ("BEHAVIOR", AutomationHeadingLevel.Level2),
                ("HOTKEY CONFIGURATION", AutomationHeadingLevel.Level2),
                ("APPEARANCE", AutomationHeadingLevel.Level2),
                ("Minimize to tray", AutomationHeadingLevel.None) })
            {
                var peer = Peer(Assert.Single(texts, text => text.Text == title));
                Assert.Equal(title, peer.GetName());
                Assert.Equal(level, peer.GetHeadingLevel());
            }
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ExclusionSearchKeepsNameWhileTyping() => WpfTestThread.Run(async () =>
    {
        var page = new ExclusionsPage();
        var window = Host(page);
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var search = Assert.IsType<TextBox>(page.FindName("SearchTextBox"));
            var peer = Peer(search);
            var value = Assert.IsAssignableFrom<IValueProvider>(peer.GetPattern(PatternInterface.Value));
            Assert.Empty(value.Value);
            Assert.Equal("Search exclusions", peer.GetName());
            value.SetValue("player");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal("player", value.Value);
            Assert.Equal("Search exclusions", peer.GetName());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ExclusionListTitleExposesHeading() => WpfTestThread.Run(async () =>
    {
        var page = new ExclusionsPage();
        var window = Host(page);
        try
        {
            window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var texts = Descendants(page).OfType<TextBlock>().ToArray();
            var heading = Peer(Assert.Single(texts, text => text.Text == "EXCLUSION LIST"));
            Assert.Equal("EXCLUSION LIST", heading.GetName());
            Assert.Equal(AutomationHeadingLevel.Level2, heading.GetHeadingLevel());
            var caption = Assert.Single(texts, text => text.Text == "Applications skipped when 'Automatically center new windows' is on. Manual shortcuts are also blocked unless allowed in General.");
            Assert.Equal(AutomationHeadingLevel.None, Peer(caption).GetHeadingLevel());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task LoggingSectionsExposeHeadings() => WpfTestThread.Run(async () =>
    {
        var page = new DiagnosticsOptionsPage();
        var window = Host(page);
        try
        {
            window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var texts = Descendants(page).OfType<TextBlock>().ToArray();
            foreach (var (title, level) in new[] { ("FILE LOGGING", AutomationHeadingLevel.Level2),
                ("CONSOLE LOGGING", AutomationHeadingLevel.Level2), ("Enable console logging", AutomationHeadingLevel.None),
                ("Save diagnostic logs to file", AutomationHeadingLevel.None) })
            {
                var peer = Peer(Assert.Single(texts, text => text.Text == title));
                Assert.Equal(title, peer.GetName());
                Assert.Equal(level, peer.GetHeadingLevel());
            }
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task StatisticsIdentifiesItsReportSections() => WpfTestThread.Run(async () =>
    {
        var page = new StatisticsPage();
        var window = Host(page);
        try
        {
            window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var texts = Descendants(page).OfType<TextBlock>().ToArray();
            Assert.DoesNotContain(texts, text => text.Text == "Statistics");
            foreach (var (title, level) in new[] { ("KEY METRICS", AutomationHeadingLevel.Level2),
                ("ACTIVITY TIMELINE", AutomationHeadingLevel.Level2),
                ("TOP APPLICATIONS", AutomationHeadingLevel.Level2),
                ("Failed Attempts", AutomationHeadingLevel.None) })
                Assert.Equal(level, Peer(Assert.Single(texts, text => text.Text == title)).GetHeadingLevel());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task AboutExposesItsHeadingStructure() => WpfTestThread.Run(async () =>
    {
        var page = new AboutPage();
        var window = Host(page);
        try
        {
            window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var texts = Descendants(page).OfType<TextBlock>().ToArray();
            foreach (var (title, level) in new[] { ("About", AutomationHeadingLevel.Level1),
                ("CENTER A WINDOW", AutomationHeadingLevel.Level2), ("KEEP IT RUNNING IN THE TRAY", AutomationHeadingLevel.Level2),
                ("YOUR WORKSPACE, YOUR SETTINGS", AutomationHeadingLevel.Level2) })
                Assert.Equal(level, Peer(Assert.Single(texts, text => text.Text == title)).GetHeadingLevel());
            Assert.Equal(AutomationHeadingLevel.None, Peer(Assert.IsType<TextBlock>(page.FindName("AboutShortcut"))).GetHeadingLevel());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task SelectedShortcutFollowsSettings()
    {
        return WpfTestThread.Run(async () =>
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            var page = new GeneralSettingsPage { DataContext = model };
            var window = Host(page);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var combo = Assert.IsType<System.Windows.Controls.ComboBox>(page.FindName("HotkeyComboBox"));
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                var exposedCombo = await Task.Run(() => AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "HotkeyComboBox")), TestContext.Current.CancellationToken);
                Assert.NotNull(exposedCombo);
                var selection = Assert.IsAssignableFrom<ISelectionProvider>(Peer(combo).GetPattern(PatternInterface.Selection));
                foreach (var key in new[] { "Control", "Shift" })
                {
                    model.Hotkey = key;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var selected = Assert.Single(selection.GetSelection());
                    Assert.Equal(key, selected.GetPropertyValue(AutomationElementIdentifiers.NameProperty.Id));
                }
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task ShortcutSliderAutomation_ReportsRangesAndTracksSettingChanges()
    {
        return WpfTestThread.Run(async () =>
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            var page = new GeneralSettingsPage { DataContext = model };
            var window = Host(page);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var presses = RangeFor("pressCountSlider");
                var timeout = RangeFor("timeoutSlider");
                AssertRange(presses, 2, 5, model.HotkeyPressCount);
                AssertRange(timeout, 300, 2000, model.HotkeyTimeoutMilliseconds);

                var nextCount = model.HotkeyPressCount == 5 ? 2 : 5;
                var nextTimeout = model.HotkeyTimeoutMilliseconds == 2000 ? 300 : 2000;
                model.HotkeyPressCount = nextCount;
                model.HotkeyTimeoutMilliseconds = nextTimeout;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                AssertRange(presses, 2, 5, nextCount);
                AssertRange(timeout, 300, 2000, nextTimeout);
            }
            finally { window.Close(); }

            IRangeValueProvider RangeFor(string name) => Assert.IsAssignableFrom<IRangeValueProvider>(
                Peer(Assert.IsType<Slider>(page.FindName(name))).GetPattern(PatternInterface.RangeValue));
            static void AssertRange(IRangeValueProvider range, double minimum, double maximum, double value)
            {
                Assert.Equal(minimum, range.Minimum);
                Assert.Equal(maximum, range.Maximum);
                Assert.Equal(value, range.Value);
            }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task WindowGlyphsAndCollapsedNavigation_HaveStableActionNamesAndKeyboardFocus()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            var window = new CenterStage.WPF.MainWindow(settings, theme) { ShowActivated = true, ShowInTaskbar = false };
            try
            {
                window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                foreach (var pair in new[] { ("MinimizeButton", "Minimize to tray"), ("CloseButton", "Close to tray"),
                    ("GeneralNavButton", "General Settings"), ("ExclusionsNavButton", "Application Exclusions"),
                    ("AboutNavButton", "About"), ("DiagnosticsNavButton", "Diagnostics") })
                {
                    var button = Assert.IsType<Button>(window.FindName(pair.Item1));
                    Assert.Equal(pair.Item2, Peer(button).GetName());
                    Assert.NotNull(button.FocusVisualStyle);
                }
                var toggle = Assert.IsType<Button>(window.FindName("ToggleSidebarButton"));
                var label = Assert.IsAssignableFrom<FrameworkElement>(window.FindName("GeneralLabel"));
                var initiallyVisible = label.IsVisible;
                var invoke = (IInvokeProvider)Peer(toggle).GetPattern(PatternInterface.Invoke)!;
                Assert.Equal(initiallyVisible ? "Collapse navigation" : "Expand navigation", Peer(toggle).GetName());
                foreach (var visible in new[] { !initiallyVisible, initiallyVisible })
                {
                    invoke.Invoke();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Equal(visible, label.IsVisible);
                    Assert.Equal(visible ? "Collapse navigation" : "Expand navigation", Peer(toggle).GetName());
                }
                Assert.Equal("General Settings", Peer(Assert.IsType<Button>(window.FindName("GeneralNavButton"))).GetName());

                foreach (var visible in new[] { !initiallyVisible, initiallyVisible })
                {
                    Assert.Same(toggle, Keyboard.Focus(toggle));
                    KeyDown(toggle, Key.Enter);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Equal(visible, label.IsVisible);
                    Assert.Same(toggle, Keyboard.FocusedElement);
                    Assert.True(toggle.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
                    var next = Assert.IsAssignableFrom<FrameworkElement>(Keyboard.FocusedElement);
                    Assert.NotSame(toggle, next);
                    Assert.True(next.IsVisible);
                    Assert.Same(window, Window.GetWindow(next));
                }
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact]
    public Task MinimizeToTray_HidesWithoutClosing_AndCanBeShownAgain()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            var window = new CenterStage.WPF.MainWindow(settings, theme) { ShowActivated = false, ShowInTaskbar = false };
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
                    window.Show();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.True(window.IsVisible);
                    ((IInvokeProvider)Peer(minimize).GetPattern(PatternInterface.Invoke)!).Invoke();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.False(window.IsVisible);
                    Assert.False(closed);
                }
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(window.IsVisible);
                ((IInvokeProvider)Peer(close).GetPattern(PatternInterface.Invoke)!).Invoke();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(closed);
                Assert.False(Dispatcher.CurrentDispatcher.HasShutdownStarted);
            }
            finally { if (!closed) window.Close(); }
        }, token);
    }

    [Fact]
    public Task GeneralFields_ExposePurposeNamesAndRangeOrTogglePatterns()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var page = new GeneralSettingsPage();
            var window = Host(page);
            try
            {
                window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                foreach (var field in new[] { ("HotkeyComboBox", "Centering shortcut key"), ("pressCountSlider", "Shortcut press count"),
                    ("timeoutSlider", "Shortcut timeout in milliseconds") })
                {
                    var element = Assert.IsAssignableFrom<FrameworkElement>(page.FindName(field.Item1));
                    Assert.Equal(field.Item2, Peer(element).GetName());
                    if (element is Slider) Assert.NotNull(Peer(element).GetPattern(PatternInterface.RangeValue));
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
                    var toggle = Assert.IsType<System.Windows.Controls.Primitives.ToggleButton>(page.FindName(name));
                    Assert.Equal(purpose, Peer(toggle).GetName());
                    Assert.NotNull(Peer(toggle).GetPattern(PatternInterface.Toggle));
                    Assert.NotNull(toggle.FocusVisualStyle);
                }
            }
            finally { window.Close(); }
        }, token);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public Task ExclusionSelectionAndKeyboardActions_UseThemeRoles_AndStatusExposesTheActualError(string themeName)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            var page = new ExclusionsPage { DataContext = model };
            page.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{themeName}.xaml", UriKind.Relative) });
            var window = Host(page);
            TextBlock? status = null;
            try
            {
                window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var input = Assert.IsType<TextBox>(page.FindName("ExclusionTextBox"));
                var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
                Assert.Equal("Application executable name", Peer(input).GetName());
                Assert.Equal("Excluded applications", Peer(list).GetName());
                input.Text = "CenterStageNonexistentFixture" + Guid.NewGuid().ToString("N");
                KeyDown(input, Key.Enter);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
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
            }
            finally { window.Close(); }
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.NotNull(status);
            Assert.False(StatusAnnouncement.IsListening(status));
        }, token);
    }

    [Fact]
    public Task EquivalentExclusionNamesRoundTripAsOneRule() => WpfTestThread.Run(async () =>
    {
        var path = Path.Combine(_directory, "settings.json");
        using var settings = new SettingsService(path);
        using var theme = new ThemeService(settings, () => false, false);
        using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
        var page = new ExclusionsPage { DataContext = model };
        var window = Host(page);
        const string canonical = "equivalent-fixture.exe";
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var input = Assert.IsType<TextBox>(page.FindName("ExclusionTextBox"));
            var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
            foreach (var spelling in new[] { canonical, "EQUIVALENT-Fixture" })
            {
                input.Text = spelling;
                KeyDown(input, Key.Enter);
            }
            Assert.Equal(canonical, Assert.Single(list.Items.Cast<string>()));
            using (var reopened = new SettingsService(path))
            {
                var saved = reopened.LoadSettings();
                Assert.Equal(canonical, Assert.Single(saved.ExcludedApplications));
                Assert.Equal(canonical, Assert.Single(saved.GetExcludedApplications()));
            }
            list.SelectedItem = canonical;
            KeyDown(list, Key.Delete);
            Assert.Empty(list.Items);
            using var afterRemoval = new SettingsService(path);
            var cleared = afterRemoval.LoadSettings();
            Assert.Empty(cleared.ExcludedApplications);
            Assert.Empty(cleared.GetExcludedApplications());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task FailedRemovalPreservesExclusionUntilRetry() => WpfTestThread.Run(async () =>
    {
        const string target = "remove-fixture.exe", other = "keep-fixture.exe";
        var path = Path.Combine(_directory, "settings.json");
        using var settings = new SettingsService(path);
        settings.UpdateSettings(s => s.ExcludedApplications.AddRange([target, other]));
        using var theme = new ThemeService(settings, () => false, false);
        using var model = new SettingsViewModel(settings, theme);
        var page = new ExclusionsPage { DataContext = model };
        var window = Host(page);
        try
        {
            window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
            var status = Descendants(page).OfType<TextBlock>().Single(text =>
                AutomationProperties.GetHelpText(text) == "Exclusion save status");
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                list.SelectedItem = target;
                KeyDown(list, Key.Delete);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Contains(target, list.Items.Cast<string>());
                Assert.Contains(other, list.Items.Cast<string>());
                Assert.True(status.IsVisible);
                Assert.False(string.IsNullOrWhiteSpace(model.SaveError));
                Assert.Equal(model.SaveError, status.Text);
            }
            list.SelectedItem = target;
            KeyDown(list, Key.Delete);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Empty(status.Text);
            Assert.Equal(other, Assert.Single(list.Items.Cast<string>()));
            using var reopened = new SettingsService(path);
            Assert.Equal(other, Assert.Single(reopened.LoadSettings().GetExcludedApplications()));
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task ExclusionSaveRetry_PreservesInputUntilCommitted()
    {
        return WpfTestThread.Run(async () =>
        {
            var path = Path.Combine(_directory, "settings.json");
            using var settings = new SettingsService(path);
            settings.UpdateSettings(snapshot => snapshot.IsEnabled = false);
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            var page = new ExclusionsPage { DataContext = model };
            var window = Host(page);
            const string name = "retry-fixture.exe";
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var input = Assert.IsType<TextBox>(page.FindName("ExclusionTextBox"));
                var status = Descendants(page).OfType<TextBlock>().Single(text =>
                    AutomationProperties.GetHelpText(text) == "Exclusion save status");
                input.Text = name;
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    KeyDown(input, Key.Enter);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Equal(name, input.Text);
                    Assert.Empty(model.ExcludedApplications);
                    Assert.True(status.IsVisible);
                    Assert.False(string.IsNullOrWhiteSpace(model.SaveError));
                    Assert.Equal(model.SaveError, status.Text);
                }

                KeyDown(input, Key.Enter);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Empty(input.Text);
                Assert.Empty(status.Text);
                Assert.Equal(name, Assert.Single(model.ExcludedApplications));
                using var reopened = new SettingsService(path);
                Assert.Equal(name, Assert.Single(reopened.LoadSettings().GetExcludedApplications()));
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task AddFollowsTypedName()
    {
        return WpfTestThread.Run(async () =>
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            var page = new ExclusionsPage { DataContext = model };
            var window = Host(page);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var input = Assert.IsType<TextBox>(page.FindName("ExclusionTextBox"));
                var add = Peer(Descendants(page).OfType<Button>().Single(button =>
                    AutomationProperties.GetName(button) == "Add exclusion"));
                Assert.False(add.IsEnabled());
                input.Text = "   ";
                Assert.False(add.IsEnabled());
                input.Text = "typed-name.exe";
                Assert.True(add.IsEnabled());
                KeyDown(input, Key.Enter);
                Assert.Equal("typed-name.exe", Assert.Single(model.ExcludedApplications));
                Assert.Empty(input.Text);
                Assert.False(add.IsEnabled());
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task AddRecognisesAnExistingExclusion() => WpfTestThread.Run(async () =>
    {
        using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
        using var theme = new ThemeService(settings, () => false, false);
        using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
        model.AddExclusion("editor.exe");
        var page = new ExclusionsPage { DataContext = model };
        var window = Host(page);
        try
        {
            window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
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
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task RemoveAvailabilityTracksVisibleSelection()
    {
        return WpfTestThread.Run(async () =>
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            model.AddExclusion("editor.exe");
            model.AddExclusion("player.exe");
            var page = new ExclusionsPage { DataContext = model };
            var window = Host(page);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
                var remove = Peer(Descendants(page).OfType<Button>().Single(button =>
                    AutomationProperties.GetName(button) == "Remove selected exclusion"));
                Assert.Null(list.SelectedItem);
                Assert.False(remove.IsEnabled());
                list.SelectedItem = "editor.exe";
                Assert.True(remove.IsEnabled());
                Assert.IsType<TextBox>(page.FindName("SearchTextBox")).Text = "player";
                Assert.Null(list.SelectedItem);
                Assert.False(remove.IsEnabled());
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task EscapeClearsOnlyAnActiveExclusionSearch()
    {
        return WpfTestThread.Run(async () =>
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            model.AddExclusion("editor.exe");
            model.AddExclusion("player.exe");
            var page = new ExclusionsPage { DataContext = model };
            var window = Host(page);
            try
            {
                window.ShowActivated = true;
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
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
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task FilteredDelete_RemovesOnlySelectedRule()
    {
        return WpfTestThread.Run(async () =>
        {
            var path = Path.Combine(_directory, "settings.json");
            using var settings = new SettingsService(path);
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings.LoadSettings(), settings, theme);
            model.AddExclusion("editor.exe");
            model.AddExclusion("player.exe");
            var page = new ExclusionsPage { DataContext = model };
            var window = Host(page);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var search = Assert.IsType<TextBox>(page.FindName("SearchTextBox"));
                var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
                Assert.Equal(new[] { "editor.exe", "player.exe" }, list.Items.Cast<string>());
                search.Text = "player";
                Assert.Equal("player.exe", Assert.Single(list.Items.Cast<string>()));
                list.SelectedItem = list.Items[0];
                KeyDown(list, Key.Delete);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Empty(list.Items);
                search.Clear();
                Assert.Equal("editor.exe", Assert.Single(list.Items.Cast<string>()));
            }
            finally { window.Close(); }

            using var reopened = new SettingsService(path);
            Assert.Equal("editor.exe", Assert.Single(reopened.LoadSettings().GetExcludedApplications()));
        }, TestContext.Current.CancellationToken);
    }

    private static AutomationPeer Peer(FrameworkElement element) => FrameworkElementAutomationPeer.CreatePeerForElement(element)!;
    private static Window Host(FrameworkElement content) => new() { Content = content, Width = 640, Height = 500,
        ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow };
    private static bool KeyDown(UIElement target, Key key)
    {
        var args = new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), 0, key)
            { RoutedEvent = Keyboard.KeyDownEvent };
        target.RaiseEvent(args);
        return args.Handled;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
