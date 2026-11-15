using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using CenterStage.Core.Native;

namespace CenterStage.Core.Services;

public interface IWindowPlacementService
{
    CenteringOutcome Place(IntPtr window, WindowFrameBounds original, Point outerOrigin, Func<bool> canMove, Func<bool> isActive);
}

/// <summary>Checks responsiveness, posts cross-input-queue movement, and confirms actual outer geometry.</summary>
public sealed class NativeWindowPlacement : IWindowPlacementService
{
    private readonly uint _probeMilliseconds;
    private readonly TimeSpan _confirmation;
    public NativeWindowPlacement(int probeMilliseconds = 100, int confirmationMilliseconds = 500)
    {
        if (probeMilliseconds is < 1 or > 1000 || confirmationMilliseconds is < 1 or > 2000)
            throw new ArgumentOutOfRangeException(nameof(probeMilliseconds));
        _probeMilliseconds = (uint)probeMilliseconds;
        _confirmation = TimeSpan.FromMilliseconds(confirmationMilliseconds);
    }

    public CenteringOutcome Place(IntPtr window, WindowFrameBounds original, Point outerOrigin, Func<bool> canMove, Func<bool> isActive)
    {
        if (!isActive() || !canMove()) return new(CenteringStatus.Canceled, false);
        var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
        if (thread == 0 || process == 0) return new(CenteringStatus.Failed, true, 1400);
        if (original.OuterBounds.Location == outerOrigin) return new(CenteringStatus.Centered, false);

        // WM_NULL carries no borrowed data. Never post a move to a target already known to be stalled.
        var responsive = SendMessageTimeoutW(window, 0, IntPtr.Zero, IntPtr.Zero, 0x23, _probeMilliseconds, out _);
        var probeError = responsive == IntPtr.Zero ? Marshal.GetLastPInvokeError() : 0;
        if (!isActive()) return new(CenteringStatus.Canceled, false);
        if (responsive == IntPtr.Zero)
            return new(probeError is 0 or 1460 ? CenteringStatus.Unresponsive : CenteringStatus.Failed, true, probeError);
        if (!canMove() || !SameIdentity(window, process, thread)) return new(CenteringStatus.Canceled, false);

        // SWP_ASYNCWINDOWPOS | NOSIZE | NOZORDER | NOACTIVATE. True only means accepted; verify geometry below.
        var accepted = SetWindowPos(window, IntPtr.Zero, outerOrigin.X, outerOrigin.Y, 0, 0, 0x4015);
        var error = accepted ? 0 : Marshal.GetLastPInvokeError();
        if (!accepted) return new(CenteringStatus.Failed, true, error);
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            if (!isActive()) return new(CenteringStatus.Canceled, true);
            if (!SameIdentity(window, process, thread)) return new(CenteringStatus.Failed, true, 1400);
            if (!GetWindowRect(window, out var rect)) return new(CenteringStatus.Failed, true, Marshal.GetLastPInvokeError());
            if (rect.Right - rect.Left == original.OuterBounds.Width &&
                rect.Bottom - rect.Top == original.OuterBounds.Height &&
                Math.Abs((long)rect.Left - outerOrigin.X) <= 1 && Math.Abs((long)rect.Top - outerOrigin.Y) <= 1)
                return new(CenteringStatus.Centered, true);
            if (Stopwatch.GetElapsedTime(started) >= _confirmation) return new(CenteringStatus.TimedOut, true, 1460);
            Thread.Sleep(10); // Only placement workers wait; no per-poll logging or new background native tasks.
        }
    }

    private static bool SameIdentity(IntPtr window, uint process, uint thread) =>
        NativeMethods.GetWindowThreadProcessId(window, out var current) == thread && current == process;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out UIntPtr result);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr window, out Rect rectangle);
}
