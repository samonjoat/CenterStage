using System.Drawing;

namespace CenterStage.Core.Monitoring;

public readonly record struct WindowIdentity(IntPtr Handle, uint ProcessId, uint ThreadId);
public sealed record WindowObservation(WindowIdentity Identity, Rectangle Bounds, bool Eligible,
    bool SuppressAutomatic, bool IsMoving, string ProcessName);
public sealed record WindowScan(bool Success, IReadOnlyList<WindowObservation> Windows);
public enum WindowSignalKind { Created, Destroyed, Shown, Hidden, MoveStarted, MoveEnded }
public readonly record struct WindowSignal(IntPtr Handle, WindowSignalKind Kind, uint ThreadId = 0);
public readonly record struct CenteringReservation(long Session, long Epoch, WindowIdentity Identity);

public interface IWindowSnapshotSource
{
    WindowScan Capture();
    WindowObservation? Observe(IntPtr window);
}

public interface IWindowLifecycleSignals : IDisposable
{
    bool IsActive { get; }
    event Action<WindowSignal>? Received;
    void Start();
    void Stop();
}
