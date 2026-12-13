using System.Drawing;
using System.IO;
using CenterStage.Core.DependencyInjection;
using CenterStage.Core.Hooks;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace CenterStage.Core.Tests;

public sealed class TestingCompositionTests
{
    [Fact]
    public void TestingComposition_ResolvesExclusions_AndUsesOnlyExplicitSideEffectBoundaries()
    {
        using var dir = new TempDir();
        using var settings = new SettingsService(dir.File("settings.json"));
        var boundaries = new Boundaries();
        var services = new ServiceCollection().AddCenterStageServicesForTesting(settings, boundaries, boundaries);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        Assert.Same(settings, provider.GetRequiredService<ISettingsService>());
        Assert.Same(boundaries, provider.GetRequiredService<IWindowPlacementService>());
        Assert.Same(boundaries, provider.GetRequiredService<INotificationService>());
        var exclusions = provider.GetRequiredService<ApplicationExclusionService>();
        exclusions.AddExclusion("Fixture.exe"); Assert.True(exclusions.IsExcluded("fixture"));
        Assert.Same(exclusions, provider.GetRequiredService<ApplicationExclusionService>());
        Assert.NotNull(provider.GetRequiredService<ICenteringService>().GetStats());
        Assert.Null(provider.GetService<IKeyboardHook>());
        Assert.Null(provider.GetService<IWindowMonitor>());
        Assert.Null(provider.GetService<IStartupManager>());
        Assert.Null(provider.GetService<StatisticsStore>());
        Assert.False(Directory.Exists(dir.FullPath)); // Resolution never writes to user or test storage.
    }

    private sealed class Boundaries : IWindowPlacementService, INotificationService
    {
        public CenteringOutcome Place(IntPtr window, WindowFrameBounds original, Point origin, Func<bool> move, Func<bool> active) =>
            throw new InvalidOperationException("Composition must not move a window");
        public void ShowCenteringSucceededNotification(string processName, bool isManual) => throw new InvalidOperationException();
        public void ShowCenteringFailedNotification(string processName, string reason) => throw new InvalidOperationException();
    }
}