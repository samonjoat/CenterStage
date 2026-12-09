using System.Drawing;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

public sealed class AutomaticPolicyTests
{
    private static WindowScan Scan(WindowObservation window) => new(true, new[] { window });

    [Fact]
    public void PerAppSizeAndCooldown_AreAppliedUsingNormalizedExecutableNames()
    {
        var settings = new AppSettings { PerAppRules = new()
        { new AppRule { ProcessName = " FiXtUrE ", MinWidth = 400, MinHeight = 300, CooldownMsAfterCreate = 800 } } };
        var tracker = new WindowCandidateTracker(name => WindowWatchOptions.FromSettings(settings, name));
        tracker.Initialize(new(true, Array.Empty<WindowObservation>()), 0, new HashSet<IntPtr>());
        var window = WindowTestSource.Window(bounds: new Rectangle(0, 0, 399, 299));
        Assert.Empty(tracker.Observe(Scan(window), 0));
        Assert.Empty(tracker.Observe(Scan(window), 1000));
        window = window with { Bounds = new Rectangle(0, 0, 400, 300) };
        Assert.Empty(tracker.Observe(Scan(window), 1100));
        Assert.Single(tracker.Observe(Scan(window), 1200));

        var second = WindowTestSource.Window(2);
        tracker.Observe(Scan(second), 2000);
        Assert.Empty(tracker.Observe(Scan(second), 2799));
        Assert.Single(tracker.Observe(Scan(second), 2800));
    }

    [Theory]
    [InlineData(SensitivityLevel.Aggressive, 150, 120, 80)]
    [InlineData(SensitivityLevel.Normal, 300, 200, 150)]
    [InlineData(SensitivityLevel.Permissive, 500, 200, 150)]
    public void Sensitivity_ChangesObservableDefaultTimingAndSize(SensitivityLevel level, int readyAt, int width, int height)
    {
        var settings = new AppSettings { AutoCenterSensitivity = level };
        var tracker = new WindowCandidateTracker(name => WindowWatchOptions.FromSettings(settings, name));
        tracker.Initialize(new(true, Array.Empty<WindowObservation>()), 0, new HashSet<IntPtr>());
        var window = WindowTestSource.Window(bounds: new Rectangle(0, 0, width, height));
        tracker.Observe(Scan(window), 0);
        Assert.Empty(tracker.Observe(Scan(window), readyAt - 1));
        Assert.Single(tracker.Observe(Scan(window), readyAt));
    }

    [Fact]
    public void RuleChanges_InvalidateAReadyReservation_AndDisabledBirthDoesNotMoveAfterReenable()
    {
        var settings = new AppSettings { PerAppRules = new() { new AppRule { ProcessName = "fixture.exe" } } };
        var tracker = new WindowCandidateTracker(name => WindowWatchOptions.FromSettings(settings, name));
        tracker.Initialize(new(true, Array.Empty<WindowObservation>()), 0, new HashSet<IntPtr>());
        var window = WindowTestSource.Window();
        tracker.Observe(Scan(window), 0);
        tracker.Observe(Scan(window), 300);
        var reservation = Assert.IsType<CenteringReservation>(tracker.Reserve(window, 1, 300));
        settings.PerAppRules[0].MinWidth = 1000;
        Assert.False(tracker.IsCurrent(reservation, window, 301));
        settings.PerAppRules[0].MinWidth = 200;
        settings.PerAppRules[0].IsEnabled = false;
        var second = WindowTestSource.Window(2);
        Assert.Empty(tracker.Observe(Scan(second), 500));
        settings.PerAppRules[0].IsEnabled = true;
        Assert.Empty(tracker.Observe(Scan(second), 1500));
    }

    [Fact]
    public void ConflictingRules_AreRejectedInsteadOfDependingOnListOrder()
    {
        var settings = new AppSettings { PerAppRules = new()
        { new AppRule { ProcessName = "Chrome.exe" }, new AppRule { ProcessName = " chrome " } } };
        Assert.Contains(settings.Validate(), error => error.Contains("unique executable names"));
    }

    [Fact]
    public void SimpleAndDisabledRuleExclusions_CombineWithoutDuplicateOrSuffixMismatch()
    {
        var settings = new AppSettings { ExcludedApplications = new() { " Chrome " },
            PerAppRules = new() { new AppRule { ProcessName = "chrome.exe", IsEnabled = false } } };
        Assert.Equal("chrome.exe", Assert.Single(settings.GetExcludedApplications()));
        var service = new ApplicationExclusionService();
        service.SetExclusions(settings.GetExcludedApplications());
        Assert.True(service.IsExcluded("CHROME"));
        Assert.True(service.RemoveExclusion(" Chrome.EXE "));
        Assert.False(service.IsExcluded("chrome.exe"));
        Assert.False(service.IsExcluded("explorer.exe"));
    }

    [Theory]
    [InlineData("chrome.exe")]
    [InlineData("msedge.exe")]
    [InlineData("firefox.exe")]
    public void DefaultBrowserRules_SkipNarrowExtensionPopups_AndAllowNormalBrowserWindows(string processName)
    {
        var settings = new AppSettings();
        var tracker = new WindowCandidateTracker(name => WindowWatchOptions.FromSettings(settings, name));
        tracker.Initialize(new(true, Array.Empty<WindowObservation>()), 0, new HashSet<IntPtr>());

        var popup = WindowTestSource.Window(handle: 1, bounds: new Rectangle(0, 0, 585, 780)) with { ProcessName = processName };
        Assert.Empty(tracker.Observe(Scan(popup), 0));
        Assert.Empty(tracker.Observe(Scan(popup), 1000));

        var normal = WindowTestSource.Window(handle: 2, bounds: new Rectangle(0, 0, 1200, 800)) with { ProcessName = processName };
        Assert.Empty(tracker.Observe(Scan(normal), 1000));
        Assert.Single(tracker.Observe(Scan(normal), 1500));
    }
}
