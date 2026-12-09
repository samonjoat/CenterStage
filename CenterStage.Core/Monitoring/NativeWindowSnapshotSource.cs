using System.Drawing;
using System.Runtime.InteropServices;
using CenterStage.Core.Native;
using CenterStage.Core.Services;

namespace CenterStage.Core.Monitoring;

public sealed class NativeWindowSnapshotSource : IWindowSnapshotSource
{
    private readonly IWindowStateService _state;
    private readonly IWindowBoundsService _bounds;
    private readonly IApplicationExclusionService _exclusions;
    private readonly uint _ignoredProcess;
    private readonly uint _onlyProcess;

    public NativeWindowSnapshotSource(IWindowStateService state, IWindowBoundsService bounds,
        IApplicationExclusionService exclusions) : this(state, bounds, exclusions, (uint)Environment.ProcessId, 0) { }

    internal NativeWindowSnapshotSource(IWindowStateService state, IWindowBoundsService bounds,
        IApplicationExclusionService exclusions, uint ignoredProcess, uint onlyProcess)
    { _state = state; _bounds = bounds; _exclusions = exclusions; _ignoredProcess = ignoredProcess; _onlyProcess = onlyProcess; }

    public WindowScan Capture()
    {
        var windows = new List<WindowObservation>();
        var success = NativeMethods.EnumWindows((window, _) =>
        {
            var observation = Observe(window);
            if (observation != null) windows.Add(observation);
            return true;
        }, IntPtr.Zero);
        return new WindowScan(success, windows);
    }

    public WindowObservation? Observe(IntPtr window)
    {
        if (!NativeMethods.IsWindow(window)) return null;
        var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
        if (_onlyProcess != 0 && process != _onlyProcess) return null;
        var identity = new WindowIdentity(window, process, thread);
        // Track existence without asking our UI thread for text or placement.
        if (_ignoredProcess != 0 && process == _ignoredProcess)
            return new(identity, Rectangle.Empty, false, true, false, string.Empty);
        // Hidden HWNDs still establish existence; defer expensive metadata until they are shown.
        if (!NativeMethods.IsWindowVisible(window))
            return new(identity, Rectangle.Empty, false, false, false, string.Empty);
        var name = NativeMethods.GetProcessName(window);
        var windowState = _state.GetWindowState(window);
        var suppressed = windowState is WindowState.Minimized or WindowState.Maximized or WindowState.Fullscreen ||
            _exclusions.IsExcluded(name);
        var rectangle = _bounds.GetWindowBounds(window);
        var eligible = !suppressed && !string.IsNullOrWhiteSpace(name) &&
            (_state is WindowStateService native
                ? windowState == WindowState.Normal && native.EvaluateNormalWindow(window, false, name, rectangle) == CenteringEligibility.Allowed
                : _state.CanCenterWindow(window));
        return new(identity, rectangle, eligible, suppressed, IsMoving(window, thread), name);
    }

    private static bool IsMoving(IntPtr window, uint thread)
    {
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return thread != 0 && GetGUIThreadInfo(thread, ref info) && (info.Flags & 2) != 0 && info.MoveSize == window;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
}
