using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using CenterStage.Core;
using CenterStage.Core.Native;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.WPF.Tests;

public sealed class NativeCenteringTests
{
    [Fact]
    public void NotificationFailure_DoesNotReclassifyOrDuplicateASuccessfulNativeMove()
    {
        var directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var window = new NativeWindowFixture();
            using var settings = new SettingsService(Path.Combine(directory, "settings.json"));
            settings.UpdateSettings(value => value.ShowNotifications = true);
            var notifications = new ThrowingNotifications();
            using var service = new CenteringService(new WindowBoundsService(), new MonitorService(),
                new AllowedFixtureState(), notifications, settings);
            Assert.True(service.CenterWindow(window.Handle, isManual: true));
            Assert.Equal(1, notifications.Calls);
            var stats = service.GetStats();
            Assert.Equal(1, stats.TotalCenteringAttempts);
            Assert.Equal(1, stats.SuccessfulCenterings);
            Assert.Equal(1, stats.ManualCenteredWindows);
            Assert.Equal(0, stats.FailedCenterings);
            Assert.True(Assert.Single(stats.CenteringEvents).WasSuccessful);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private sealed class ThrowingNotifications : INotificationService
    {
        public int Calls { get; private set; }
        public bool NotificationsEnabled { get; set; }
        public void ShowCenteringSucceededNotification(string process, bool manual)
        { Calls++; throw new InvalidOperationException("simulated notification failure"); }
        public void ShowCenteringFailedNotification(string process, string reason) => throw new InvalidOperationException();
        public void ShowApplicationStateNotification(bool starting) => throw new InvalidOperationException();
    }

    [Fact]
    public void FinalGateCancellation_DoesNotMoveTheFixtureOrRecordAFailedNativeAttempt()
    {
        using var window = new NativeWindowFixture();
        var bounds = new WindowBoundsService();
        var before = Assert.IsType<WindowFrameBounds>(bounds.GetWindowFrameBounds(window.Handle));
        using var settings = new SettingsService(Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"), "settings.json"));
        using var service = new CenteringService(bounds, new MonitorService(), new AllowedFixtureState(), new NotificationService(), settings);
        var checks = 0;
        Assert.False(service.CenterWindowWhenValid(window.Handle, () => { checks++; return false; }));
        Assert.Equal(1, checks);
        var after = Assert.IsType<WindowFrameBounds>(bounds.GetWindowFrameBounds(window.Handle));
        Assert.Equal(before.OuterBounds, after.OuterBounds);
        Assert.Equal(0, service.GetStats().TotalCenteringAttempts);
    }

    [Fact]
    public void AutomaticPolling_ExcludesOwnRegularWindow()
    {
        using var window = new NativeWindowFixture(regularWindow: true);
        var source = new NativeWindowSnapshotSource(new AllowedFixtureState(), new WindowBoundsService(), new ApplicationExclusionService());
        var observed = Assert.IsType<WindowObservation>(source.Observe(window.Handle));
        Assert.False(observed.Eligible);
        Assert.True(observed.SuppressAutomatic);
    }
    [Fact]
    public void BuiltApplication_RejectsDuplicateInstance_WithoutStartingServices()
    {
        var executable = typeof(NativeCenteringTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "CenterStageHostPath").Value!;
        var name = @"Local\CenterStage.Tests." + Guid.NewGuid().ToString("N");
        using var owner = new SingleInstanceGuard(name);
        Assert.True(owner.IsOwner);
        using var process = Process.Start(new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "--check-instance", name }
        })!;
        try
        {
            Assert.True(process.WaitForExit(10000));
            Assert.Equal(2, process.ExitCode);
        }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
    }

    [Fact]
    public async Task BuiltApplication_SetsPerMonitorV2_BeforeStartingServices()
    {
        var executable = typeof(NativeCenteringTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "CenterStageHostPath").Value!;
        Assert.True(File.Exists(executable));
        Assert.NotNull(typeof(CenterStage.WPF.ViewModels.SettingsViewModel).Assembly.GetType("CenterStage.WPF.Program"));
        using var process = Process.Start(new ProcessStartInfo(executable, "--check-dpi")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        try
        {
            await process.WaitForExitAsync(TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public void CenteringOwnedNativeWindow_CentersItsVisibleFrameWithoutResizing()
    {
        // Only this synthetic, nonactivating tool window is moved; no global hooks are installed.
        using var window = new NativeWindowFixture();
        var bounds = new WindowBoundsService();
        var monitors = new MonitorService();
        var before = Assert.IsType<WindowFrameBounds>(bounds.GetWindowFrameBounds(window.Handle));
        var monitor = Assert.IsType<MonitorInfo>(monitors.GetMonitorFromWindow(window.Handle));
        var expected = WindowGeometry.CalculateCenter(before.VisibleBounds.Size, monitor.WorkArea);
        var settingsPath = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"), "settings.json");
        using var settings = new SettingsService(settingsPath);
        using var service = new CenteringService(bounds, monitors, new AllowedFixtureState(), new NotificationService(), settings);

        Assert.True(service.CenterWindow(window.Handle, isManual: true));
        DwmFlush();
        var after = Assert.IsType<WindowFrameBounds>(bounds.GetWindowFrameBounds(window.Handle));
        Assert.Equal(before.OuterBounds.Size, after.OuterBounds.Size);
        Assert.InRange(Math.Abs(after.VisibleBounds.X - expected.X), 0, 1);
        Assert.InRange(Math.Abs(after.VisibleBounds.Y - expected.Y), 0, 1);
        Assert.Equal(1, service.GetStats().SuccessfulCenterings);
        var alreadyCentered = service.CenterWindowGuarded(window.Handle, true, () => true, () => true);
        Assert.True(alreadyCentered.Success);
        Assert.False(alreadyCentered.Attempted);
        Assert.Equal(1, service.GetStats().SuccessfulCenterings);
        Assert.Single(service.GetStats().CenteringEvents);
        // This service has no stats store, so the synthetic settings path is never created.
        Assert.False(File.Exists(settingsPath));
    }

    private sealed class AllowedFixtureState : IWindowStateService
    {
        public WindowState GetWindowState(IntPtr handle) => WindowState.Normal;
        public bool CanCenterWindow(IntPtr handle, bool isManual = false) => true;
        public bool IsFullscreen(IntPtr handle) => false;
    }

    private sealed class NativeWindowFixture : IDisposable
    {
        private readonly IntPtr _previousDpiContext;
        public IntPtr Handle { get; }

        public NativeWindowFixture(bool regularWindow = false)
        {
            _previousDpiContext = SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (_previousDpiContext == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                const uint noActivateToolWindow = 0x08000080;
                const uint overlappedWindow = 0x00CF0000;
                Handle = CreateWindowExW(regularWindow ? 0 : noActivateToolWindow, "STATIC", "CenterStage controlled test window",
                    overlappedWindow, 100, 100, 600, 400, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (Handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                ShowWindow(Handle, 4); // SW_SHOWNOACTIVATE
                DwmFlush();
            }
            catch
            {
                if (Handle != IntPtr.Zero) DestroyWindow(Handle);
                SetThreadDpiAwarenessContext(_previousDpiContext);
                throw;
            }
        }

        public void Dispose()
        {
            DestroyWindow(Handle);
            SetThreadDpiAwarenessContext(_previousDpiContext);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint extendedStyle, string className, string title,
        uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
