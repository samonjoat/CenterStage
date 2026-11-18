using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

[Collection("Native window fixtures")]
public sealed class VirtualDesktopFullscreenTests
{
    // Synthetic monitor geometry in physical pixels, entirely away from the user's desktop.
    // The second screen is taller and starts higher; do not multiply these bounds by its DPI scale.
    private static readonly Rectangle LeftScreen = new(-12000, -9000, 1920, 1080);
    private static readonly Rectangle RightScreen = new(-10080, -9300, 2560, 1440);
    private static readonly Rectangle WholeDesktop = new(-12000, -9300, 4480, 1440);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RealWindowCoveringTheCombinedDesktop_IsSkippedBeforePlacement(bool manual)
    {
        WithState((state, settings, bounds, monitors, exclusions) =>
        {
            using var fixture = new Fixture(WholeDesktop);
            Assert.Equal(WindowState.Fullscreen, state.GetWindowState(fixture.Handle));
            Assert.False(state.CanCenterWindow(fixture.Handle, manual));
            var observation = new NativeWindowSnapshotSource(state, bounds, exclusions, ignoredProcess: 0,
                onlyProcess: (uint)Environment.ProcessId).Observe(fixture.Handle);
            Assert.NotNull(observation);
            Assert.False(observation.Eligible);

            var placement = new PlacementMustNotRun();
            using var centering = new CenteringService(bounds, monitors, state, new NotificationService(), settings,
                placement: placement);
            Assert.Equal(CenteringStatus.Skipped,
                centering.CenterWindowGuarded(fixture.Handle, manual, () => true, () => true).Status);
            Assert.Equal(0, placement.Calls);
            Assert.Equal(0, centering.GetStats().TotalCenteringAttempts);
        });
    }

    [Fact]
    public void ExistingSingleMonitorFullscreen_IsStillRejected()
    {
        WithState((state, _, _, _, _) =>
        {
            using var fixture = new Fixture(LeftScreen);
            Assert.True(state.IsFullscreen(fixture.Handle));
            Assert.False(state.CanCenterWindow(fixture.Handle, isManual: true));
        });
    }

    [Fact]
    public void NativeVirtualScreenMetrics_MatchTheIndependentlyEnumeratedDisplayEdges()
    {
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (previous == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var service = new MonitorService();
            var displays = service.GetAllMonitors().Select(monitor => monitor.Bounds).ToArray();
            Assert.NotEmpty(displays);
            var expected = Rectangle.FromLTRB(displays.Min(bounds => bounds.Left), displays.Min(bounds => bounds.Top),
                displays.Max(bounds => bounds.Right), displays.Max(bounds => bounds.Bottom));
            Assert.Equal(expected, service.GetVirtualScreenBounds());
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }

    [Theory]
    [InlineData(-10, true)]
    [InlineData(10, true)]
    [InlineData(-11, false)]
    [InlineData(11, false)]
    public void CombinedDesktop_UsesTheExistingTenPixelEdgeTolerance(int offset, bool fullscreen)
    {
        WithState((state, _, _, _, _) =>
        {
            using var fixture = new Fixture(WholeDesktop with { X = WholeDesktop.X + offset });
            Assert.Equal(fullscreen, state.IsFullscreen(fixture.Handle));
        });
    }

    [Theory]
    [InlineData(-12000, -9300, 4472, 1432, true)] // Within the existing ten-pixel rounding allowance.
    [InlineData(-12000, -9300, 4469, 1440, false)] // Eleven missing pixels must not be treated as fullscreen.
    [InlineData(-11980, -9300, 4480, 1440, false)] // A large ordinary window is offset from the desktop.
    [InlineData(-12000, -9300, 4700, 1600, false)] // Oversized does not mean fullscreen.
    [InlineData(-11800, -9100, 3000, 1000, false)] // Spanning a monitor boundary does not mean fullscreen.
    public void CombinedDesktopGuard_PreservesRoundingAndOrdinaryLargeWindows(
        int x, int y, int width, int height, bool fullscreen)
    {
        WithState((state, _, _, _, _) =>
        {
            using var fixture = new Fixture(new Rectangle(x, y, width, height));
            Assert.Equal(fullscreen, state.IsFullscreen(fixture.Handle));
            Assert.Equal(!fullscreen, state.CanCenterWindow(fixture.Handle));
            Assert.Equal(!fullscreen, state.CanCenterWindow(fixture.Handle, isManual: true));
        });
    }

    private static void WithState(Action<WindowStateService, SettingsService, WindowBoundsService,
        IMonitorService, ApplicationExclusionService> body)
    {
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (previous == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        var directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var settings = new SettingsService(Path.Combine(directory, "settings.json"));
            var bounds = new WindowBoundsService();
            var monitors = new TwoMonitors();
            var exclusions = new ApplicationExclusionService();
            var state = new WindowStateService(new WindowDetectionService(), exclusions, settings, monitors,
                boundsService: bounds);
            body(state, settings, bounds, monitors, exclusions);
        }
        finally
        {
            SetThreadDpiAwarenessContext(previous);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private sealed class TwoMonitors : IMonitorService
    {
        private static readonly MonitorInfo First = new()
        { Bounds = LeftScreen, WorkArea = LeftScreen, IsPrimary = true, DpiScaling = 1 };
        private static readonly MonitorInfo Second = new()
        { Bounds = RightScreen, WorkArea = RightScreen, DpiScaling = 1.5f };
        public MonitorInfo GetMonitorFromWindow(IntPtr window) => First;
        public IEnumerable<MonitorInfo> GetAllMonitors() => [First, Second];
        public MonitorInfo GetPrimaryMonitor() => First;
    }

    private sealed class Fixture : IDisposable
    {
        public IntPtr Handle { get; }
        public Fixture(Rectangle rectangle)
        {
            Handle = CreateWindowExW(0x00040000, "STATIC", "CenterStage owned capture-overlay fixture", 0x80000000,
                rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (Handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            ShowWindow(Handle, 4); // Offscreen, without activation; no application hooks or live capture.
            Assert.True(GetWindowRect(Handle, out var actual));
            Assert.Equal(rectangle, Rectangle.FromLTRB(actual.Left, actual.Top, actual.Right, actual.Bottom));
        }
        public void Dispose() => DestroyWindow(Handle);
    }

    private sealed class PlacementMustNotRun : IWindowPlacementService
    {
        public int Calls { get; private set; }
        public CenteringOutcome Place(IntPtr window, WindowFrameBounds original, Point target,
            Func<bool> canMove, Func<bool> active)
        { Calls++; return new(CenteringStatus.Centered, true); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint extendedStyle, string name, string title, uint style,
        int x, int y, int width, int height, IntPtr owner, IntPtr menu, IntPtr module, IntPtr data);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rectangle);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}
