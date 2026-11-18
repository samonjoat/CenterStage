using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

[Collection("Native window fixtures")]
public sealed class TransientWindowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RealWindowsFormsMenu_IsRejectedBeforePlacement_ForAutomaticAndManualCentering(bool manual)
    {
        OnSta(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
            try
            {
                using var settings = new SettingsService(Path.Combine(directory, "settings.json"));
                using var menu = new System.Windows.Forms.ContextMenuStrip
                { AutoSize = false, Size = new Size(400, 300) };
                menu.Items.Add("Owned test menu item");
                var handle = menu.Handle;
                // Show only this owned fixture, offscreen and without activation. Never open a user's menu.
                ShowOffscreen(handle, 400, 300);
                Assert.True(IsWindowVisible(handle));
                Assert.NotEqual(0, GetWindowLongW(handle, -16) & unchecked((int)0x80000000));
                Assert.Equal(0, GetWindowLongW(handle, -20) & (0x80 | 0x08000000));

                var detector = new WindowDetectionService();
                Assert.False(detector.IsEligibleWindow(handle, allowDialogs: true));
                var exclusions = new ApplicationExclusionService();
                var bounds = new WindowBoundsService();
                var monitors = new MonitorService();
                var state = new WindowStateService(detector, exclusions, settings, monitors);
                Assert.False(state.CanCenterWindow(handle, manual));
                var observation = new NativeWindowSnapshotSource(state, bounds, exclusions, ignoredProcess: 0,
                    onlyProcess: (uint)Environment.ProcessId).Observe(handle);
                Assert.NotNull(observation);
                Assert.False(observation.Eligible);

                var placement = new PlacementMustNotRun();
                using var centering = new CenteringService(bounds, monitors, state, new NotificationService(), settings,
                    placement: placement);
                Assert.Equal(CenteringStatus.Skipped,
                    centering.CenterWindowGuarded(handle, manual, () => true, () => true).Status);
                Assert.Equal(0, placement.Calls);
                Assert.Equal(0, centering.GetStats().TotalCenteringAttempts);
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        });
    }

    [Fact]
    public void RealBorderlessWindowsFormsApplication_RemainsEligible()
    {
        OnSta(() =>
        {
            using var form = new System.Windows.Forms.Form
            {
                FormBorderStyle = System.Windows.Forms.FormBorderStyle.None,
                ShowInTaskbar = true,
                Size = new Size(400, 300)
            };
            ShowOffscreen(form.Handle, 400, 300);
            Assert.True(IsWindowVisible(form.Handle));
            Assert.True(new WindowDetectionService().IsEligibleWindow(form.Handle));
        });
    }

    private sealed class PlacementMustNotRun : IWindowPlacementService
    {
        public int Calls { get; private set; }
        public CenteringOutcome Place(IntPtr window, WindowFrameBounds original, Point target,
            Func<bool> canMove, Func<bool> active)
        {
            Calls++;
            return new(CenteringStatus.Centered, true);
        }
    }

    private static void ShowOffscreen(IntPtr window, int width, int height)
    {
        if (!SetWindowPos(window, IntPtr.Zero, -20000, -20000, width, height, 0x54)) // SHOWWINDOW / NOACTIVATE / NOZORDER
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(10))) throw new TimeoutException("Owned menu fixture did not finish.");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr window, int index);
}
