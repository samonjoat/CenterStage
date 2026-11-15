using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.Core.Utilities;
using Xunit;
using MediaColor = System.Windows.Media.Color;

namespace CenterStage.Core.Tests;

public sealed class ThemeServiceTests
{
    [Fact]
    public void ApplyTheme_PersistsSettingAndRaisesEvent()
    {
        var settings = new AppSettings();
        var stub = new StubSettingsService(settings);
        var probeCalled = false;

        using var service = new ThemeService(
            stub,
            systemThemeProbe: () =>
            {
                probeCalled = true;
                return false;
            },
            subscribeToSystemEvents: false);

        probeCalled = false;

        ThemeMode? observedMode = null;
        var eventCount = 0;
        service.ThemeChanged += (_, _) =>
        {
            observedMode = service.CurrentMode;
            eventCount++;
        };

        service.ApplyTheme(ThemeMode.Dark);

        Assert.Equal(ThemeMode.Dark, stub.LoadSettings().Theme);
        Assert.Equal(ThemeMode.Dark, service.CurrentMode);
        Assert.True(service.IsDarkMode);
        Assert.Equal(1, eventCount);
        Assert.Equal(ThemeMode.Dark, observedMode);
        Assert.False(probeCalled);
    }

    [Fact]
    public void UpdateFromSystemTheme_ReactsWhenSystemChanges()
    {
        var settings = new AppSettings { Theme = ThemeMode.System };
        var stub = new StubSettingsService(settings);
        var systemIsDark = false;

        using var service = new ThemeService(
            stub,
            systemThemeProbe: () => systemIsDark,
            subscribeToSystemEvents: false);

        Assert.False(service.IsDarkMode);

        systemIsDark = true;
        var raised = false;
        service.ThemeChanged += (_, _) => raised = true;

        service.UpdateFromSystemTheme();

        Assert.True(raised);
        Assert.True(service.IsDarkMode);
        Assert.Equal(ThemeMode.System, service.CurrentMode);
    }

    [Fact]
    public void ColorMath_AdjustColorWithCachingMaintainsDeltaE()
    {
        var baseColor = MediaColor.FromRgb(100, 120, 140);
        var lighter = ColorMath.AdjustColorByDeltaE(baseColor, 5.0, lighten: true);
        var darker = ColorMath.AdjustColorByDeltaE(baseColor, 5.0, lighten: false);

        Assert.True(ColorMath.CalculateDeltaE(baseColor, lighter) >= 4.5);
        Assert.True(ColorMath.CalculateDeltaE(baseColor, darker) >= 4.5);

        // Second call should hit cache and return consistent result.
        var lighterAgain = ColorMath.AdjustColorByDeltaE(baseColor, 5.0, lighten: true);
        Assert.Equal(lighter, lighterAgain);
    }

    private sealed class StubSettingsService : ISettingsService
    {
        private AppSettings _settings;

        public StubSettingsService(AppSettings settings)
        {
            _settings = settings.Clone();
        }

        public event Action<AppSettings>? OnSettingsChanged;

        public string SettingsPath => "stub.json";
        public string? LastError => null;

        public AppSettings UpdateSettings(Action<AppSettings> update)
        {
            var settings = _settings.Clone();
            update(settings);
            SaveSettings(settings);
            return _settings.Clone();
        }

        public AppSettings LoadSettings() => _settings.Clone();

        public void SaveSettings(AppSettings settings)
        {
            _settings = settings.Clone();
            OnSettingsChanged?.Invoke(_settings);
        }

        public AppSettings GetDefaultSettings() => new();

        public void ResetToDefaults() => _settings = new AppSettings();

        public void Dispose()
        {
        }
    }
}
