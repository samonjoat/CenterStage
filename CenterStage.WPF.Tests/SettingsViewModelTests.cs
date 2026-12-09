using System.IO;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.Core.Monitoring;
using CenterStage.WPF.ViewModels;

namespace CenterStage.WPF.Tests;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_directory, "settings.json");

    [Fact]
    public void InvalidExecutablePath_ShowsSaveErrorAndDoesNotPersistAnExclusion()
    {
        using var service = new SettingsService(SettingsPath);
        using var theme = new ThemeService(service, () => false, false);
        using var model = new SettingsViewModel(service.LoadSettings(), service, theme);
        model.AddExclusion(@"\\untrusted.invalid\share\app.exe");
        Assert.Empty(model.ExcludedApplications);
        Assert.Contains("executable names", model.SaveError);
        Assert.Empty(service.LoadSettings().GetExcludedApplications());
        model.AddExclusion("fixture");
        Assert.Equal("fixture.exe", Assert.Single(model.ExcludedApplications));
        Assert.Null(model.SaveError);
    }

    [Fact]
    public void DisabledPerAppRule_IsVisibleAndCanBeReenabledWithoutLosingItsSizePolicy()
    {
        using var service = new SettingsService(SettingsPath);
        service.UpdateSettings(value =>
        {
            var rule = value.FindRule("Chrome")!;
            rule.IsEnabled = false;
            rule.MinWidth = 800;
            value.ExcludedApplications.Add("CHROME");
        });
        using var theme = new ThemeService(service, () => false, false);
        using var model = new SettingsViewModel(service.LoadSettings(), service, theme);
        Assert.Equal("chrome.exe", Assert.Single(model.ExcludedApplications));
        model.RemoveExclusion(" Chrome ");
        Assert.Empty(model.ExcludedApplications);
        Assert.True(service.LoadSettings().FindRule("Chrome")!.IsEnabled);
        Assert.Equal(800, service.LoadSettings().FindRule("Chrome")!.MinWidth);
    }

    [Fact]
    public void DetectionFailure_IsVisible_AndAutoPauseHidesTheInapplicableStatus()
    {
        using var service = new SettingsService(SettingsPath);
        using var theme = new ThemeService(service, () => false, false);
        using var monitor = new DetectionMonitor();
        using var model = new SettingsViewModel(service.LoadSettings(), service, theme, monitor);
        Assert.Null(model.AutomaticCenteringStatus);
        monitor.Fail();
        Assert.Contains("manual shortcut", model.AutomaticCenteringStatus);
        model.AutoCenterNewWindows = false;
        Assert.Null(model.AutomaticCenteringStatus);
    }

    internal sealed class DetectionMonitor : IWindowMonitor
    {
        public bool IsMonitoring => true;
        public string? DetectionError { get; private set; }
        public event Action? DetectionStateChanged;
        public event EventHandler<List<IntPtr>>? NewWindowsDetected { add { } remove { } }
        public void Fail() { DetectionError = "simulated unavailable signals"; DetectionStateChanged?.Invoke(); }
        public void StartMonitoring() { }
        public void StopMonitoring() { }
        public void WaitForIdle() { }
        public CenteringReservation? TryReserve(IntPtr window) => null;
        public bool IsReservationCurrent(CenteringReservation reservation) => false;
        public bool IsReservationActive(CenteringReservation reservation) => false;
        public void SuppressAutomatic(WindowIdentity identity) { }
        public void Complete(CenteringReservation reservation, bool success, bool attempted) { }
        public void Dispose() { }
    }

    [Fact]
    public void OldSettingsWindow_CannotUndoTrayDisableOrSidebarChange()
    {
        using var service = new SettingsService(SettingsPath);
        using var theme = new ThemeService(service, () => false, false);
        using var model = new SettingsViewModel(service.LoadSettings(), service, theme);
        service.UpdateSettings(settings => settings.IsEnabled = false);
        service.UpdateSettings(settings => settings.IsSidebarCollapsed = false);
        model.ShowNotifications = true;
        model.Hotkey = "Control";
        theme.ApplyTheme(ThemeMode.Dark);
        model.HotkeyPressCount = 4;

        var saved = service.LoadSettings();
        Assert.False(saved.IsEnabled);
        Assert.False(saved.IsSidebarCollapsed);
        Assert.True(saved.ShowNotifications);
        Assert.Equal("Control", saved.Hotkey);
        Assert.Equal(ThemeMode.Dark, saved.Theme);
        Assert.Equal(4, saved.HotkeyPressCount);
    }

    [Fact]
    public void MultipleSettingsWindows_UpdateEachOther_AndExclusionsAreNormalized()
    {
        using var service = new SettingsService(SettingsPath);
        using var theme = new ThemeService(service, () => false, false);
        using var first = new SettingsViewModel(service.LoadSettings(), service, theme);
        using var second = new SettingsViewModel(service.LoadSettings(), service, theme);
        first.AddExclusion(" chrome ");
        second.AddExclusion("CHROME.exe");
        second.ShowNotifications = true;
        Assert.Single(first.ExcludedApplications);
        Assert.Single(second.ExcludedApplications);
        Assert.Equal("chrome.exe", second.ExcludedApplications[0]);
        Assert.True(first.ShowNotifications);
        first.RemoveExclusion("CHROME.EXE");
        Assert.Empty(second.ExcludedApplications);
    }

    [Fact]
    public void FailedSave_IsVisible_AndControlsKeepCommittedValues()
    {
        using var service = new SettingsService(SettingsPath);
        service.UpdateSettings(settings => settings.IsEnabled = false);
        using var theme = new ThemeService(service, () => false, false);
        using var model = new SettingsViewModel(service.LoadSettings(), service, theme);
        using (var blocker = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            model.ShowNotifications = true;
            Assert.False(model.ShowNotifications);
            Assert.NotNull(model.SaveError);
        }
        model.ShowNotifications = true;
        Assert.True(model.ShowNotifications);
        Assert.Null(model.SaveError);
        model.Hotkey = "Unsupported";
        Assert.Equal("Shift", model.Hotkey);
        Assert.NotNull(model.SaveError);
    }

    [Fact]
    public void DisposedViewModel_ReceivesNoMoreServiceNotifications()
    {
        using var service = new SettingsService(SettingsPath);
        using var theme = new ThemeService(service, () => false, false);
        var model = new SettingsViewModel(service.LoadSettings(), service, theme);
        var notifications = 0;
        model.PropertyChanged += (_, _) => notifications++;
        model.Dispose();
        service.UpdateSettings(settings => settings.ShowNotifications = true);
        theme.ApplyTheme(ThemeMode.Dark);
        Assert.Equal(0, notifications);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
