using System.IO;
using CenterStage.Core.Services;

namespace CenterStage.Core.Tests;

public sealed class StartupManagerTests
{
    private const string CurrentPath = @"C:\Program Files\CenterStage\CenterStage.exe";

    [Theory]
    [InlineData(CurrentPath)]
    [InlineData("\"C:\\Program Files\\CenterStage\\CenterStage.exe\"")]
    [InlineData("\"C:\\Old Installation\\CenterStage.exe\" --background")]
    [InlineData(@"C:\Old Installation\CenterStage.exe")]
    public void ExistingAndLegacyRunCommands_AreRecognized(string command)
    {
        var backend = new Backend { Command = command };
        Assert.True(new StartupManager(backend, CurrentPath).IsStartupEnabled());
    }

    [Fact]
    public void LegacyShortcut_IsRecognized_AndDisableRemovesBothRoutes()
    {
        var backend = new Backend { Command = CurrentPath, ShortcutTarget = @"C:\Old\CenterStage.exe" };
        var manager = new StartupManager(backend, CurrentPath);
        Assert.True(manager.IsStartupEnabled());
        Assert.True(manager.SetStartupEnabled(false));
        Assert.Null(backend.Command);
        Assert.Null(backend.ShortcutTarget);
        Assert.False(manager.IsStartupEnabled());
    }

    [Fact]
    public void Enabling_MigratesLegacyShortcut_ToOneQuotedRunEntry()
    {
        var backend = new Backend { ShortcutTarget = @"C:\Old\CenterStage.exe" };
        var manager = new StartupManager(backend, CurrentPath);
        Assert.True(manager.IsStartupEnabled());
        Assert.True(manager.SetStartupEnabled(true));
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
        Assert.False(manager.SetStartupEnabled(false));
        Assert.Equal(CurrentPath, backend.Command);
        Assert.Equal(CurrentPath, backend.ShortcutTarget);
        Assert.True(manager.IsStartupEnabled());
    }

    [Fact]
    public void FailedRegistryWrite_DoesNotRemoveTheShortcut()
    {
        var backend = new Backend { ShortcutTarget = CurrentPath, FailWrite = true };
        var manager = new StartupManager(backend, CurrentPath);
        Assert.False(manager.SetStartupEnabled(false));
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
        public void RemoveLegacyShortcut(string expectedTarget)
        {
            if (FailRemoval) throw new IOException("simulated shortcut lock");
            Assert.Equal(expectedTarget, ShortcutTarget);
            ShortcutTarget = null;
            Removals++;
        }
    }
}
