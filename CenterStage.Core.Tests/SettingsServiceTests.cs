using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_directory, "settings.json");
    private SettingsService Create(IStartupManager? startup = null) => new(SettingsPath, startupManager: startup);

    [Theory]
    [InlineData(1048576, false)]
    [InlineData(1048577, false)]
    [InlineData(1048577, true)]
    public void SettingsSizeBoundary_RecoversOrDisablesWithoutChangingFiles(int size, bool oversizedBackup)
    {
        Directory.CreateDirectory(_directory);
        var primary = "{\"hotkey\":\"Shift\"}".PadRight(size);
        var backup = oversizedBackup ? primary : "{\"hotkey\":\"Control\",\"excludedApplications\":[\"fixture.exe\"]}";
        File.WriteAllText(SettingsPath, primary);
        File.WriteAllText(SettingsPath + ".bak", backup);
        using var service = Create();
        var settings = service.LoadSettings();
        Assert.Equal(!oversizedBackup, settings.IsEnabled);
        if (size > 1048576 && !oversizedBackup)
        {
            Assert.Equal("Control", settings.Hotkey);
            Assert.Contains("fixture.exe", settings.ExcludedApplications);
        }
        Assert.Equal(size > 1048576, service.LastError != null);
        Assert.Equal(primary, File.ReadAllText(SettingsPath));
        Assert.Equal(backup, File.ReadAllText(SettingsPath + ".bak"));
    }

    [Fact]
    public void IndependentWriters_PreserveDisjointEdits()
    {
        using var first = Create();
        using var second = Create();
        first.LoadSettings();
        second.LoadSettings();
        first.UpdateSettings(s => s.ExcludedApplications.Add("fixture.exe"));
        second.UpdateSettings(s => s.ShowNotifications = true);
        using var reopened = Create();
        Assert.Contains("fixture.exe", reopened.LoadSettings().ExcludedApplications);
        Assert.True(reopened.LoadSettings().ShowNotifications);
    }

    [Fact]
    public async Task OpenPeer_PublishesAnotherSessionsCommittedSettings()
    {
        using var first = Create();
        using var peer = Create();
        peer.LoadSettings();
        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        peer.OnSettingsChanged += settings => { if (!settings.IsEnabled) observed.TrySetResult(); };
        peer.ObserveSharedSettings();
        first.UpdateSettings(s => s.IsEnabled = false);
        await observed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(peer.LoadSettings().IsEnabled);
    }

    [Fact]
    public void OlderPreferencesLockedAtStartup_AreRecoveredBeforeAFieldEdit()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, "{\"hotkey\":\"Control\",\"excludedApplications\":[\"owned.exe\"]}");
        using var service = Create();
        using (File.Open(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.False(service.LoadSettings().IsEnabled);
        service.UpdateSettings(value => value.ShowNotifications = true);
        using var reopened = Create();
        Assert.Equal("Control", reopened.LoadSettings().Hotkey);
        Assert.Contains("owned.exe", reopened.LoadSettings().ExcludedApplications);
        Assert.True(reopened.LoadSettings().ShowNotifications);
    }

    [Fact]
    public void ExplicitSave_PersistsDefaultsEvenWhenNoFieldsChanged()
    {
        using var service = Create();
        service.SaveSettings(service.GetDefaultSettings());
        Assert.True(File.Exists(SettingsPath));
        using var restarted = Create();
        Assert.Empty(restarted.LoadSettings().Validate());
    }

    [Fact]
    public void FieldUpdates_PreserveOtherWriters_AndSnapshotsAreIsolated()
    {
        using var service = Create();
        var stale = service.LoadSettings();
        service.UpdateSettings(settings => settings.IsEnabled = false);
        service.UpdateSettings(settings => settings.ShowNotifications = true);
        service.UpdateSettings(settings => settings.IsSidebarCollapsed = true);
        stale.Hotkey = "invalid-external-mutation";
        var snapshot = service.LoadSettings();
        Assert.False(snapshot.IsEnabled);
        Assert.True(snapshot.ShowNotifications);
        Assert.True(snapshot.IsSidebarCollapsed);
        Assert.Equal("Shift", snapshot.Hotkey);
        snapshot.PerAppRules[0].IsEnabled = false;
        Assert.True(service.LoadSettings().PerAppRules[0].IsEnabled);
        using var restarted = Create();
        Assert.False(restarted.LoadSettings().IsEnabled);
        Assert.True(restarted.LoadSettings().ShowNotifications);
    }

    [Fact]
    public void ConcurrentUpdates_AreSerialized_AndNotificationsFollowCommitOrder()
    {
        using var service = Create();
        var observed = new ConcurrentQueue<int>();
        service.OnSettingsChanged += settings => observed.Enqueue(settings.PlacementTolerancePixels);
        Parallel.For(0, 40, _ => service.UpdateSettings(settings => settings.PlacementTolerancePixels++));

        Assert.Equal(52, service.LoadSettings().PlacementTolerancePixels);
        Assert.Equal(Enumerable.Range(13, 40), observed);
        using var restarted = Create();
        Assert.Equal(52, restarted.LoadSettings().PlacementTolerancePixels);
    }

    [Fact]
    public void Observers_AreIsolated_CanReenter_AndCannotFailTheCommit()
    {
        using var service = Create();
        var observed = new List<bool>();
        service.OnSettingsChanged += settings => settings.IsEnabled = true;
        service.OnSettingsChanged += _ => throw new InvalidOperationException("broken observer");
        service.OnSettingsChanged += settings =>
        {
            observed.Add(settings.IsEnabled);
            if (!settings.ShowNotifications) service.UpdateSettings(current => current.ShowNotifications = true);
        };
        service.UpdateSettings(settings => settings.IsEnabled = false);

        Assert.Equal(new[] { false, false }, observed);
        Assert.False(service.LoadSettings().IsEnabled);
        Assert.True(service.LoadSettings().ShowNotifications);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{ broken json")]
    [InlineData("{\"hotkey\":\"Unsupported\"}")]
    [InlineData("{\"perAppRules\":null}")]
    [InlineData("{\"perAppRules\":[null]}")]
    [InlineData("{\"excludedApplications\":null}")]
    [InlineData("{\"theme\":999}")]
    [InlineData("{\"schemaVersion\":2}")]
    [InlineData("{\"hotkeyTimeout\":1e100}")]
    public void InvalidFile_UsesDisabledDefaults_AndPreservesOriginal(string json)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, json);
        using var service = Create();
        var settings = service.LoadSettings();
        Assert.False(settings.IsEnabled);
        Assert.False(settings.AutoCenterNewWindows);
        Assert.NotNull(service.LastError);
        Assert.Equal(json, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void CorruptPrimary_RecoversBackup_AndKeepsItOnNextSave()
    {
        using (var service = Create())
        {
            service.UpdateSettings(settings => settings.IsEnabled = false);
            service.UpdateSettings(settings => settings.ShowNotifications = true);
        }
        var backup = File.ReadAllText(SettingsPath + ".bak");
        File.WriteAllText(SettingsPath, "incomplete");
        using var recovered = Create();
        Assert.False(recovered.LoadSettings().IsEnabled);
        Assert.False(recovered.LoadSettings().ShowNotifications);
        Assert.NotNull(recovered.LastError);
        recovered.UpdateSettings(settings => settings.OpenWindowOnStartup = true);
        Assert.Equal(backup, File.ReadAllText(SettingsPath + ".bak"));
        Assert.Null(recovered.LastError);
        using var restarted = Create();
        Assert.True(restarted.LoadSettings().OpenWindowOnStartup);
        Assert.False(restarted.LoadSettings().IsEnabled);
    }

    [Fact]
    public void FailedReplacement_KeepsCachedAndPersistedSettings_AndRemovesTemporaryFile()
    {
        using var service = Create();
        service.UpdateSettings(settings => settings.IsEnabled = false);
        var before = File.ReadAllText(SettingsPath);
        using (var blocker = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => service.UpdateSettings(settings => settings.ShowNotifications = true));
            Assert.False(service.LoadSettings().ShowNotifications);
            Assert.False(service.LoadSettings().IsEnabled);
            Assert.NotNull(service.LastError);
        }
        Assert.Equal(before, File.ReadAllText(SettingsPath));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Theory]
    [InlineData("partial")]
    [InlineData("null")]
    [InlineData("oversized")]
    [InlineData("invalid same revision")]
    [InlineData("invalid without revision")]
    public void DamageAfterLoad_NextSaveKeepsRecoverableBackup(string damage)
    {
        using var service = Create();
        service.UpdateSettings(s => s.ExcludedApplications.Add("fixture.exe"));
        var current = service.UpdateSettings(s => s.ShowNotifications = true);
        var backup = File.ReadAllText(SettingsPath + ".bak");
        File.WriteAllText(SettingsPath, damage switch
        {
            "partial" => "{",
            "null" => "null",
            "oversized" => "{}".PadRight(1048577),
            "invalid same revision" => JsonSerializer.Serialize(new { revision = current.Revision, hotkey = "invalid" }),
            "invalid without revision" => "{\"hotkey\":\"invalid\"}",
            _ => throw new ArgumentOutOfRangeException(nameof(damage))
        });

        service.UpdateSettings(s => s.IsEnabled = false);
        Assert.Equal(backup, File.ReadAllText(SettingsPath + ".bak"));
        using var reopened = Create();
        Assert.False(reopened.LoadSettings().IsEnabled);
        Assert.True(reopened.LoadSettings().ShowNotifications);
        File.WriteAllText(SettingsPath, "{");
        using var recovered = Create();
        Assert.Contains("fixture.exe", recovered.LoadSettings().ExcludedApplications);
    }

    [Fact]
    public void CorruptingFileAfterLoad_DoesNotReplaceKnownGoodMemoryWithEnabledDefaults()
    {
        using var service = Create();
        service.UpdateSettings(settings => settings.IsEnabled = false);
        File.WriteAllText(SettingsPath, "partial external write");
        Assert.False(service.LoadSettings().IsEnabled);
    }

    [Theory]
    [InlineData("1000")]
    [InlineData("\"1000\"")]
    [InlineData("\"00:00:01\"")]
    public void LegacyDurationForms_AreReadAsOneSecond(string duration)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, "{\"hotkeyTimeout\":" + duration + "}");
        using var service = Create();
        Assert.Equal(TimeSpan.FromSeconds(1), service.LoadSettings().HotkeyTimeout);
        Assert.Null(service.LastError);
    }

    [Fact]
    public void StartupFailure_DoesNotCommit_UnrelatedEditsDoNotChangeStartup()
    {
        var startup = new StartupStub();
        using var service = Create(startup);
        Assert.False(service.LoadSettings().StartWithWindows);
        Assert.Throws<InvalidOperationException>(() => service.UpdateSettings(settings => settings.StartWithWindows = true));
        Assert.False(File.Exists(SettingsPath));
        Assert.False(service.LoadSettings().StartWithWindows);
        startup.State = true; // External change must not be undone by editing a different field.
        startup.Calls = 0;
        service.UpdateSettings(settings => settings.ShowNotifications = true);
        Assert.Equal(0, startup.Calls);
        Assert.True(startup.State);
    }

    [Fact]
    public void InvalidUpdate_IsRejectedBeforeMutatingCommittedState()
    {
        using var service = Create();
        service.UpdateSettings(settings => settings.IsEnabled = false);
        Assert.Throws<ArgumentException>(() => service.UpdateSettings(settings => settings.Hotkey = "Wrong"));
        Assert.Equal("Shift", service.LoadSettings().Hotkey);
        Assert.False(service.LoadSettings().IsEnabled);
    }

    [Fact]
    public void DefaultSettings_UseSystemTheme_AndSupportShiftControlAltWithTwoOrThreeTaps()
    {
        using var service = Create();
        var defaults = service.LoadSettings();
        Assert.Equal(ThemeMode.System, defaults.Theme);
        Assert.Equal("Shift", defaults.Hotkey);
        Assert.Equal(3, defaults.HotkeyPressCount);

        service.UpdateSettings(s => { s.Hotkey = "Alt"; s.HotkeyPressCount = 2; });
        var updated = service.LoadSettings();
        Assert.Equal("Alt", updated.Hotkey);
        Assert.Equal(2, updated.HotkeyPressCount);

        Assert.Throws<ArgumentException>(() => service.UpdateSettings(s => s.HotkeyPressCount = 4));
        Assert.Throws<ArgumentException>(() => service.UpdateSettings(s => s.HotkeyPressCount = 5));
        Assert.Equal(2, service.LoadSettings().HotkeyPressCount);
        service.UpdateSettings(s => s.Theme = ThemeMode.Dark);
        service.ResetToDefaults();
        Assert.Equal(ThemeMode.System, service.LoadSettings().Theme);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void LegacyFourOrFivePressCount_IsNormalizedToThreeOnLoadWithoutDisabling(int legacyCount)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, "{\"hotkey\":\"Alt\",\"hotkeyPressCount\":" + legacyCount + ",\"isEnabled\":true}");
        using var service = Create();
        var loaded = service.LoadSettings();
        Assert.Null(service.LastError);
        Assert.True(loaded.IsEnabled);
        Assert.Equal("Alt", loaded.Hotkey);
        Assert.Equal(3, loaded.HotkeyPressCount);
        service.UpdateSettings(s => s.ShowNotifications = true);
        using var persisted = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        Assert.Equal(3, persisted.RootElement.GetProperty("hotkeyPressCount").GetInt32());
        using var reopened = Create();
        Assert.Equal(3, reopened.LoadSettings().HotkeyPressCount);
        Assert.Equal("Alt", reopened.LoadSettings().Hotkey);
    }

    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 5)]
    public void EditPreservesLegacyPreferencesFromBackupOrPeer(bool backup, int taps)
    {
        Directory.CreateDirectory(_directory);
        using var service = Create();
        var legacy = JsonSerializer.Serialize(new { revision = Guid.NewGuid(), hotkey = "Control",
            hotkeyPressCount = taps, autoCenterNewWindows = false, excludedApplications = new[] { "editor.exe" } });
        if (backup)
        {
            File.WriteAllText(SettingsPath, "{broken");
            File.WriteAllText(SettingsPath + ".bak", legacy);
        }
        else
        {
            service.UpdateSettings(s => s.Hotkey = "Alt");
            File.WriteAllText(SettingsPath, legacy);
        }
        service.UpdateSettings(s => s.ShowNotifications = true);
        using var json = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        var saved = json.RootElement;
        Assert.Equal("Control", saved.GetProperty("hotkey").GetString());
        Assert.Equal(3, saved.GetProperty("hotkeyPressCount").GetInt32());
        Assert.True(saved.GetProperty("showNotifications").GetBoolean());
        Assert.False(saved.GetProperty("autoCenterNewWindows").GetBoolean());
        Assert.Equal("editor.exe", saved.GetProperty("excludedApplications")[0].GetString());
        Assert.Equal(legacy, File.ReadAllText(SettingsPath + ".bak"));
    }

    private sealed class StartupStub : IStartupManager
    {
        public bool State { get; set; }
        public int Calls { get; set; }
        public bool IsStartupEnabled() => State;
        public bool SetStartupEnabled(bool enabled) { Calls++; return false; }
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
