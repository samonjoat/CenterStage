using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

[Collection("Native window fixtures")]
public sealed class NativeEligibilityTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
    private SettingsService Settings() => new(Path.Combine(_directory, "settings.json"));
    private static WindowStateService State(ISettingsService settings) =>
        new(new WindowDetectionService(), new ApplicationExclusionService(), settings);
    private static string ProcessName => Process.GetCurrentProcess().ProcessName + ".exe";

    [Fact]
    public void RealOwnedWindow_UsesDialogPolicy_AndManualStillHasIndependentIntent()
    {
        using var settings = Settings();
        settings.UpdateSettings(value => value.PerAppRules = new()
        { new AppRule { ProcessName = ProcessName, AllowDialogs = false } });
        using var owner = new Fixture();
        using var dialog = new Fixture(owner.Handle);
        var state = State(settings);
        Assert.True(state.CanCenterWindow(owner.Handle));
        Assert.False(state.CanCenterWindow(dialog.Handle));
        Assert.True(state.CanCenterWindow(dialog.Handle, isManual: true));
        settings.UpdateSettings(value => value.FindRule(ProcessName)!.AllowDialogs = true);
        Assert.True(state.CanCenterWindow(dialog.Handle));
    }

    [Fact]
    public void RealWindow_EnforcesSizeDisabledRuleAndManualOverride_AndRejectsMinimizedTargets()
    {
        using var settings = Settings();
        settings.UpdateSettings(value =>
        {
            value.PerAppRules = new() { new AppRule { ProcessName = ProcessName, MinWidth = 1000 } };
            value.AllowManualCenteringOfExcludedApps = false;
        });
        using var window = new Fixture();
        var state = State(settings);
        Assert.False(state.CanCenterWindow(window.Handle));
        Assert.True(state.CanCenterWindow(window.Handle, isManual: true));
        settings.UpdateSettings(value => value.FindRule(ProcessName)!.IsEnabled = false);
        Assert.False(state.CanCenterWindow(window.Handle, isManual: true));
        settings.UpdateSettings(value => value.AllowManualCenteringOfExcludedApps = true);
        Assert.True(state.CanCenterWindow(window.Handle, isManual: true));
        ShowWindow(window.Handle, 7); // SW_SHOWMINNOACTIVE; never activate or move a user's window.
        Assert.Equal(WindowState.Minimized, state.GetWindowState(window.Handle));
        Assert.False(state.CanCenterWindow(window.Handle));
        Assert.False(state.CanCenterWindow(window.Handle, isManual: true));
    }

    private sealed class Fixture : IDisposable
    {
        public IntPtr Handle { get; }
        public Fixture(IntPtr owner = default)
        {
            Handle = CreateWindowExW(0x00040000, "STATIC", "CenterStage policy fixture",
                owner == IntPtr.Zero ? 0x00CF0000u : 0x80C80000u, 100, 100, 500, 400,
                owner, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (Handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            ShowWindow(Handle, 4);
        }
        public void Dispose() => DestroyWindow(Handle);
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint extendedStyle, string className, string title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
}
