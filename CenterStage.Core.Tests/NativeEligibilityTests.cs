using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using CenterStage.Core.Monitoring;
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OnlyIndependentWindowsCanMove_WithEitherAppDialogSetting(bool manual, bool allowDialogs)
    {
        using var pixels = new PumpedPlacementWindow.PhysicalPixels();
        using var settings = Settings();
        settings.UpdateSettings(value => value.PerAppRules = new()
        { new AppRule { ProcessName = ProcessName, AllowDialogs = allowDialogs } });
        using var owner = new Fixture();
        using var secondDocument = new Fixture();
        using var dialog = new Fixture(owner.Handle);
        using var child = new Fixture(owner.Handle, style: 0x40000000); // WS_CHILD
        var exclusions = new ApplicationExclusionService();
        var bounds = new WindowBoundsService();
        var monitor = new TestMonitor(TestMonitor.Screen);
        var state = new WindowStateService(new WindowDetectionService(), exclusions, settings, monitor);
        using var service = new CenteringService(bounds, monitor, state, new NotificationService(), settings);
        var source = new NativeWindowSnapshotSource(state, bounds, exclusions, 0, (uint)Environment.ProcessId);
        Assert.True(source.Observe(secondDocument.Handle)!.Eligible);
        var ownerBounds = bounds.GetWindowBounds(owner.Handle);
        foreach (var window in new[] { child.Handle, dialog.Handle })
        {
            var before = bounds.GetWindowBounds(window);
            var result = service.CenterWindowGuarded(window, manual, () => true, () => true);
            Assert.Equal(CenteringStatus.Skipped, result.Status);
            Assert.False(result.Attempted);
            Assert.False(source.Observe(window)!.Eligible);
            Assert.Equal(before, bounds.GetWindowBounds(window));
        }
        Assert.Equal(0, service.GetStats().TotalCenteringAttempts);
        Assert.True(service.CenterWindow(secondDocument.Handle, manual));
        Assert.Equal(ownerBounds, bounds.GetWindowBounds(owner.Handle));
        Assert.Equal(1, service.GetStats().SuccessfulCenterings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MaximizedWindowIsSkippedBeforePlacement(bool manual)
    {
        using var pixels = new PumpedPlacementWindow.PhysicalPixels();
        using var settings = Settings();
        using var window = new Fixture(style: 0x01CF0000); // WS_MAXIMIZE | WS_OVERLAPPEDWINDOW
        var bounds = new WindowBoundsService();
        var monitor = new TestMonitor(TestMonitor.Screen);
        var state = new WindowStateService(new WindowDetectionService(), new ApplicationExclusionService(), settings, monitor);
        using var service = new CenteringService(bounds, monitor, state, new NotificationService(), settings);
        Assert.Equal(WindowState.Maximized, state.GetWindowState(window.Handle));
        var original = bounds.GetWindowBounds(window.Handle);
        var result = service.CenterWindowGuarded(window.Handle, manual, () => true, () => true);
        Assert.Equal(CenteringStatus.Skipped, result.Status);
        Assert.False(result.Attempted);
        Assert.Equal(original, bounds.GetWindowBounds(window.Handle));
        Assert.Equal(0, service.GetStats().TotalCenteringAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WindowThatAcquiresAnOwnerDuringTheNativeProbe_StaysInPlace(bool manual)
    {
        using var pixels = new PumpedPlacementWindow.PhysicalPixels();
        using var settings = Settings();
        using var owner = new Fixture();
        using var window = new Fixture();
        var bounds = new WindowBoundsService();
        var monitor = new TestMonitor(TestMonitor.Screen);
        var state = new WindowStateService(new WindowDetectionService(), new ApplicationExclusionService(), settings, monitor);
        using var service = new CenteringService(bounds, monitor, state, new NotificationService(), settings);
        using var change = new AdoptOwnerDuringProbe(window.Handle, owner.Handle);
        var original = bounds.GetWindowBounds(window.Handle);
        var result = service.CenterWindowGuarded(window.Handle, manual, () => true, () => true);
        Assert.Equal(owner.Handle, GetWindow(window.Handle, 4)); // GW_OWNER
        Assert.Equal(CenteringStatus.Canceled, result.Status);
        Assert.False(result.Attempted);
        Assert.Equal(original, bounds.GetWindowBounds(window.Handle));
        Assert.Equal(0, service.GetStats().TotalCenteringAttempts);
    }

    [Theory]
    [InlineData(60, 0, 0, 0, -7620, -4750)] // left
    [InlineData(0, 60, 0, 0, -7650, -4720)] // top
    [InlineData(0, 0, 60, 0, -7680, -4750)] // right
    [InlineData(0, 0, 0, 60, -7650, -4780)] // bottom
    public void IndependentWindowCentersInTheWorkAreaForEachTaskbarEdge(
        int left, int top, int right, int bottom, int expectedX, int expectedY)
    {
        using var pixels = new PumpedPlacementWindow.PhysicalPixels();
        using var settings = Settings();
        var screen = TestMonitor.Screen;
        var monitor = new TestMonitor(Rectangle.FromLTRB(screen.Left + left, screen.Top + top,
            screen.Right - right, screen.Bottom - bottom));
        var bounds = new WindowBoundsService();
        var state = new WindowStateService(new WindowDetectionService(), new ApplicationExclusionService(), settings, monitor);
        using var service = new CenteringService(bounds, monitor, state, new NotificationService(), settings);
        foreach (var manual in new[] { false, true })
        {
            using var window = new Fixture(style: 0x80000000); // Borderless, 500 x 400 physical pixels.
            Assert.True(service.CenterWindow(window.Handle, manual));
            Assert.Equal(new Rectangle(expectedX, expectedY, 500, 400), bounds.GetWindowBounds(window.Handle));
        }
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

    private sealed class TestMonitor(Rectangle workArea) : IMonitorService
    {
        public static readonly Rectangle Screen = new(-8000, -5000, 1200, 900);
        public MonitorInfo GetPrimaryMonitor() => new() { Bounds = Screen, WorkArea = workArea, IsPrimary = true };
        public MonitorInfo GetMonitorFromWindow(IntPtr window) => GetPrimaryMonitor();
        public IEnumerable<MonitorInfo> GetAllMonitors() => [GetPrimaryMonitor()];
    }

    private sealed class AdoptOwnerDuringProbe : System.Windows.Forms.NativeWindow, IDisposable
    {
        private readonly IntPtr _owner;
        public AdoptOwnerDuringProbe(IntPtr window, IntPtr owner)
        {
            _owner = owner;
            AssignHandle(window);
        }
        protected override void WndProc(ref System.Windows.Forms.Message message)
        {
            if (message.Msg == 0) // WM_NULL, sent by the real placement service just before it posts a move.
                SetWindowLongPtrW(Handle, -8, _owner);
            base.WndProc(ref message);
        }
        public void Dispose() => ReleaseHandle();
    }

    private sealed class Fixture : IDisposable
    {
        public IntPtr Handle { get; }
        public Fixture(IntPtr owner = default, uint? style = null)
        {
            var windowStyle = style ?? (owner == IntPtr.Zero ? 0x00CF0000u : 0x80C80000u);
            var isChild = (windowStyle & 0x40000000) != 0;
            var x = isChild ? 0 : -9000;
            var y = isChild ? 0 : -6000;
            Handle = CreateWindowExW(0x00040000, "STATIC", "CenterStage policy fixture", windowStyle, x, y, 500, 400,
                owner, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (Handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            // Show offscreen without activation or changing the initial maximized state.
            if (!SetWindowPos(Handle, IntPtr.Zero, x, y, 500, 400, 0x54))
            {
                var error = Marshal.GetLastWin32Error();
                DestroyWindow(Handle);
                throw new Win32Exception(error);
            }
        }
        public void Dispose() => DestroyWindow(Handle);
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint extendedStyle, string className, string title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr window, IntPtr after,
        int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
}
