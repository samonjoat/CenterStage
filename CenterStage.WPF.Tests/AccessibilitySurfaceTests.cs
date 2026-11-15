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
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using ListBox = System.Windows.Controls.ListBox;
using Window = System.Windows.Window;

namespace CenterStage.WPF.Tests;

public sealed class AccessibilitySurfaceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));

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
    public Task WindowGlyphsAndCollapsedNavigation_HaveStableActionNamesAndFocusStyles()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            using var settings = new SettingsService(Path.Combine(_directory, "settings.json"));
            using var theme = new ThemeService(settings, () => false, false);
            var window = new CenterStage.WPF.MainWindow(settings, theme) { ShowActivated = false, ShowInTaskbar = false };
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
                var before = Peer(toggle).GetName();
                ((IInvokeProvider)Peer(toggle).GetPattern(PatternInterface.Invoke)!).Invoke();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.NotEqual(before, Peer(toggle).GetName());
                Assert.Contains(Peer(toggle).GetName(), new[] { "Expand navigation", "Collapse navigation" });
                Assert.Equal("General Settings", Peer(Assert.IsType<Button>(window.FindName("GeneralNavButton"))).GetName());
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
                foreach (var name in new[] { "MinimizeToTray", "StartWithWindows", "AutoCenterNewWindows",
                    "ShowNotifications", "AllowManualCenteringOfExcludedApps" })
                {
                    var toggle = Assert.IsType<System.Windows.Controls.Primitives.ToggleButton>(page.FindName(name + "Switch"));
                    Assert.False(string.IsNullOrWhiteSpace(Peer(toggle).GetName()));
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

    private static AutomationPeer Peer(FrameworkElement element) => FrameworkElementAutomationPeer.CreatePeerForElement(element)!;
    private static Window Host(FrameworkElement content) => new() { Content = content, Width = 640, Height = 500,
        ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow };
    private static void KeyDown(UIElement target, Key key) => target.RaiseEvent(new System.Windows.Input.KeyEventArgs(
        Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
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
