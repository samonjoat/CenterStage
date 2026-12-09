using System.IO;
using CenterStage.Core.Services;

namespace CenterStage.Core.Tests;

public sealed class StartupManagerTests
{
    private const string CurrentPath = @"C:\Program Files\CenterStage\CenterStage.exe";

    [Theory]
    [InlineData("\"C:\\Program Files\\CenterStage\\CenterStage.exe\" --startup", true)]
    [InlineData("\"C:\\Program Files\\CenterStage\\CenterStage.exe\" --background", true)]
    [InlineData("\"C:\\Program Files\\CenterStage\\CenterStage.exe\" --unknown", false)]
    [InlineData(CurrentPath, false)]
    [InlineData("\"C:\\Old Installation\\CenterStage.exe\" --background", false)]
    public void OnlyCurrentBackgroundRegistrationIsActive(string command, bool active)
    {
        var backend = new Backend { Command = command };
        Assert.Equal(active, new StartupManager(backend, CurrentPath).IsStartupEnabled());
    }

    [Fact]
    public void UnquotedSpaceFreePathKeepsItsArgumentsAndOwnership()
    {
        const string path = @"C:\Tools\CenterStage.exe";
        var backend = new Backend { Command = path + " --startup" };
        var manager = new StartupManager(backend, path);
        Assert.True(manager.IsStartupEnabled());
        Assert.Null(manager.GetRepair());
        Assert.True(manager.SetStartupEnabled(false));
        Assert.Null(backend.Command);
        backend.Command = path + "\t--unknown";
        Assert.False(manager.IsStartupEnabled());
        manager.ApplyChange(true, Assert.IsType<StartupRepair>(manager.GetRepair()));
        Assert.Equal("\"" + path + "\" --startup", backend.Command);
    }

    [Fact]
    public void LegacyEntriesRequireExplicitReviewBeforeRemoval()
    {
        var backend = new Backend { Command = CurrentPath, ShortcutTarget = @"C:\Old\CenterStage.exe" };
        var manager = new StartupManager(backend, CurrentPath);
        Assert.False(manager.IsStartupEnabled());
        Assert.False(manager.SetStartupEnabled(false));
        manager.ApplyChange(false, Assert.IsType<StartupRepair>(manager.GetRepair()));
        Assert.Null(backend.Command);
        Assert.Null(backend.ShortcutTarget);
        Assert.False(manager.IsStartupEnabled());
    }

    [Fact]
    public void Enabling_MigratesLegacyShortcut_ToOneQuotedRunEntry()
    {
        var backend = new Backend { ShortcutTarget = @"C:\Old\CenterStage.exe" };
        var manager = new StartupManager(backend, CurrentPath);
        Assert.False(manager.IsStartupEnabled());
        Assert.False(manager.SetStartupEnabled(true));
        manager.ApplyChange(true, Assert.IsType<StartupRepair>(manager.GetRepair()));
        Assert.Equal("\"" + CurrentPath + "\" --startup", backend.Command);
        Assert.Null(backend.ShortcutTarget);
        Assert.True(manager.IsStartupEnabled());
    }

    [Fact]
    public void FailedShortcutMigration_RestoresPreviousRegistryCommand()
    {
        var backend = new Backend
        {
            Command = CurrentPath,
            ShortcutTarget = CurrentPath,
            FailRemoval = true
        };
        var manager = new StartupManager(backend, CurrentPath);
        Assert.Throws<IOException>(() => manager.ApplyChange(false, manager.GetRepair()));
        Assert.Equal(CurrentPath, backend.Command);
        Assert.Equal(CurrentPath, backend.ShortcutTarget);
        Assert.NotNull(manager.GetRepair());
    }

    [Fact]
    public void FailedRegistryWrite_DoesNotRemoveTheShortcut()
    {
        var backend = new Backend { ShortcutTarget = CurrentPath, FailWrite = true };
        var manager = new StartupManager(backend, CurrentPath);
        Assert.Throws<UnauthorizedAccessException>(() => manager.ApplyChange(false, manager.GetRepair()));
        Assert.Equal(CurrentPath, backend.ShortcutTarget);
        Assert.Equal(0, backend.Removals);
    }

    [Fact]
    public void UnrelatedShortcut_IsNeverDeleted()
    {
        var backend = new Backend { ShortcutTarget = @"C:\Other\Unrelated.exe" };
        var manager = new StartupManager(backend, CurrentPath);
        Assert.False(manager.IsStartupEnabled());
        Assert.True(manager.SetStartupEnabled(true));
        Assert.Equal(@"C:\Other\Unrelated.exe", backend.ShortcutTarget);
        Assert.Equal(0, backend.Removals);
    }

    [Fact]
    public void UnrelatedRegistryValue_IsNotOverwrittenOrDeleted()
    {
        var backend = new Backend { Command = @"C:\Other\Unrelated.exe" };
        var manager = new StartupManager(backend, CurrentPath);
        Assert.False(manager.SetStartupEnabled(false));
        Assert.False(manager.SetStartupEnabled(true));
        Assert.Equal(@"C:\Other\Unrelated.exe", backend.Command);
    }

    [Fact]
    public void RepairRejectsAChangedEntryAndRollbackRestoresExactPriorRoutes()
    {
        var backend = new Backend { Command = "\"C:\\Old\\CenterStage.exe\" --odd", ShortcutTarget = @"C:\Old\CenterStage.exe" };
        var manager = new StartupManager(backend, CurrentPath);
        var first = manager.GetRepair();
        backend.Command = "\"C:\\Different\\CenterStage.exe\" --background";
        Assert.Throws<InvalidOperationException>(() => manager.ApplyChange(true, first));
        var previous = backend.Command;
        var restore = manager.ApplyChange(true, manager.GetRepair());
        Assert.True(manager.IsStartupEnabled());
        Assert.Null(backend.ShortcutTarget);
        restore();
        Assert.Equal(previous, backend.Command);
        Assert.Equal(@"C:\Old\CenterStage.exe", backend.ShortcutTarget);
    }

    [Fact]
    public void FailedSettingsCommitRestoresExactSignInEntries()
    {
        var root = Directory.CreateTempSubdirectory("CenterStage.Tests.SignIn.");
        try
        {
            var path = Path.Combine(root.FullName, "settings.json");
            var backend = new Backend { Command = CurrentPath, ShortcutTarget = CurrentPath };
            var manager = new StartupManager(backend, CurrentPath);
            using var service = new CenterStage.Core.Settings.SettingsService(path, startupManager: manager);
            service.UpdateSettings(s => s.ShowNotifications = true);
            Directory.CreateDirectory(path + ".bak"); // Deny the backup replacement after registration succeeds.
            Assert.ThrowsAny<Exception>(() => service.RepairStartup(Assert.IsType<StartupRepair>(manager.GetRepair())));
            Assert.Equal(CurrentPath, backend.Command);
            Assert.Equal(CurrentPath, backend.ShortcutTarget);
            Assert.Equal(1, backend.Removals);
            Assert.False(service.LoadSettings().StartWithWindows);
        }
        finally { root.Delete(true); }
    }

    private sealed class Backend : IStartupRegistrationBackend
    {
        public string? Command { get; set; }
        public string? ShortcutTarget { get; set; }
        public bool FailRemoval { get; set; }
        public bool FailWrite { get; set; }
        public int Removals { get; private set; }
        public string? ReadRunCommand() => Command;
        public string? ReadLegacyShortcutTarget() => ShortcutTarget;
        public void WriteRunCommand(string? command)
        {
            if (FailWrite) throw new UnauthorizedAccessException("simulated access denial");
            Command = command;
        }
        public Action CaptureShortcutRestore(string expectedTarget) => () => ShortcutTarget = expectedTarget;
        public void RemoveLegacyShortcut(string expectedTarget)
        {
            if (FailRemoval) throw new IOException("simulated shortcut lock");
            Assert.Equal(expectedTarget, ShortcutTarget);
            ShortcutTarget = null;
            Removals++;
        }
    }
}
