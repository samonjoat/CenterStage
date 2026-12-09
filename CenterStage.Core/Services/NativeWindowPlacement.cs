using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using CenterStage.Core.Native;
using Microsoft.Extensions.Logging;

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
    private readonly ILogger<NativeWindowPlacement>? _logger;

    public NativeWindowPlacement(ILogger<NativeWindowPlacement>? logger = null)
        : this(100, 500, logger) { }

    public NativeWindowPlacement(int probeMilliseconds, int confirmationMilliseconds = 500, ILogger<NativeWindowPlacement>? logger = null)
    {
        if (probeMilliseconds is < 1 or > 1000 || confirmationMilliseconds is < 1 or > 2000)
            throw new ArgumentOutOfRangeException(nameof(probeMilliseconds));
        _probeMilliseconds = (uint)probeMilliseconds;
        _confirmation = TimeSpan.FromMilliseconds(confirmationMilliseconds);
        _logger = logger;
    }

    public CenteringOutcome Place(IntPtr window, WindowFrameBounds original, Point outerOrigin, Func<bool> canMove, Func<bool> isActive)
    {
        if (!isActive() || !canMove())
        {
            _logger?.LogDebug("Placement canceled before native work for 0x{Handle:X}", window.ToInt64());
            return new(CenteringStatus.Canceled, false);
        }
        var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
        if (thread == 0 || process == 0)
        {
            _logger?.LogDebug("Placement failed for 0x{Handle:X}: invalid window identity (pid={Pid}, tid={Tid})",
                window.ToInt64(), process, thread);
            return new(CenteringStatus.Failed, true, 1400);
        }
        if (original.OuterBounds.Location == outerOrigin)
        {
            _logger?.LogDebug("Placement skipped for 0x{Handle:X}: already at target outer origin ({X},{Y})",
                window.ToInt64(), outerOrigin.X, outerOrigin.Y);
            return new(CenteringStatus.Centered, false);
        }

        // WM_NULL carries no borrowed data. Never post a move to a target already known to be stalled.
        var probeStarted = Stopwatch.GetTimestamp();
        var responsive = SendMessageTimeoutW(window, 0, IntPtr.Zero, IntPtr.Zero, 0x23, _probeMilliseconds, out _);
        var probeError = responsive == IntPtr.Zero ? Marshal.GetLastPInvokeError() : 0;
        var probeMs = (long)Stopwatch.GetElapsedTime(probeStarted).TotalMilliseconds;
        if (!isActive())
        {
            _logger?.LogDebug("Placement canceled after responsiveness probe for 0x{Handle:X} ({ElapsedMs}ms)",
                window.ToInt64(), probeMs);
            return new(CenteringStatus.Canceled, false);
        }
        if (responsive == IntPtr.Zero)
        {
            var status = probeError is 0 or 1460 ? CenteringStatus.Unresponsive : CenteringStatus.Failed;
            _logger?.LogDebug("Responsiveness probe failed for 0x{Handle:X}: status={Status}, nativeError={Error}, elapsedMs={ElapsedMs}",
                window.ToInt64(), status, probeError, probeMs);
            return new(status, true, probeError);
        }
        if (!canMove() || !SameIdentity(window, process, thread))
        {
            _logger?.LogDebug("Placement canceled by post-probe guard or identity change for 0x{Handle:X} ({ElapsedMs}ms)",
                window.ToInt64(), probeMs);
            return new(CenteringStatus.Canceled, false);
        }

        // SWP_ASYNCWINDOWPOS | NOSIZE | NOZORDER | NOACTIVATE. True only means accepted; verify geometry below.
        var accepted = SetWindowPos(window, IntPtr.Zero, outerOrigin.X, outerOrigin.Y, 0, 0, 0x4015);
        var error = accepted ? 0 : Marshal.GetLastPInvokeError();
        if (!accepted)
        {
            _logger?.LogDebug("SetWindowPos rejected for 0x{Handle:X} target=({X},{Y}): nativeError={Error}",
                window.ToInt64(), outerOrigin.X, outerOrigin.Y, error);
            return new(CenteringStatus.Failed, true, error);
        }
        var started = Stopwatch.GetTimestamp();
        Rect lastRect = default;
        var hasRect = false;
        while (true)
        {
            if (!isActive())
            {
                _logger?.LogDebug("Placement confirmation canceled for 0x{Handle:X} after {ElapsedMs}ms",
                    window.ToInt64(), (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                return new(CenteringStatus.Canceled, true);
            }
            if (!SameIdentity(window, process, thread))
            {
                _logger?.LogDebug("Placement confirmation lost window identity for 0x{Handle:X} after {ElapsedMs}ms",
                    window.ToInt64(), (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                return new(CenteringStatus.Failed, true, 1400);
            }
            if (!GetWindowRect(window, out var rect))
            {
                var rectError = Marshal.GetLastPInvokeError();
                _logger?.LogDebug("Placement confirmation GetWindowRect failed for 0x{Handle:X}: nativeError={Error}",
                    window.ToInt64(), rectError);
                return new(CenteringStatus.Failed, true, rectError);
            }
            lastRect = rect;
            hasRect = true;
            if ((rect.Left != original.OuterBounds.Left || rect.Top != original.OuterBounds.Top) &&
                rect.Right - rect.Left == original.OuterBounds.Width &&
                rect.Bottom - rect.Top == original.OuterBounds.Height &&
                Math.Abs((long)rect.Left - outerOrigin.X) <= 1 && Math.Abs((long)rect.Top - outerOrigin.Y) <= 1)
            {
                _logger?.LogDebug("Placement confirmed for 0x{Handle:X}: outer ({OrigX},{OrigY} {W}x{H}) -> ({ObsX},{ObsY}) in {ElapsedMs}ms (probe={ProbeMs}ms)",
                    window.ToInt64(), original.OuterBounds.Left, original.OuterBounds.Top,
                    original.OuterBounds.Width, original.OuterBounds.Height,
                    rect.Left, rect.Top, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, probeMs);
                return new(CenteringStatus.Centered, true);
            }
            if (Stopwatch.GetElapsedTime(started) >= _confirmation)
            {
                _logger?.LogDebug(
                    "Placement confirmation timed out for 0x{Handle:X} after {ElapsedMs}ms: original=({OrigX},{OrigY} {OrigW}x{OrigH}), target=({TgtX},{TgtY}), observed={Observed}",
                    window.ToInt64(), (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    original.OuterBounds.Left, original.OuterBounds.Top, original.OuterBounds.Width, original.OuterBounds.Height,
                    outerOrigin.X, outerOrigin.Y,
                    hasRect ? $"({lastRect.Left},{lastRect.Top} {lastRect.Right - lastRect.Left}x{lastRect.Bottom - lastRect.Top})" : "none");
                return new(CenteringStatus.TimedOut, true, 1460);
            }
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
