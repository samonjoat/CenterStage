using System.Drawing;
using System.IO;
using CenterStage.Core.Monitoring;

namespace CenterStage.Core.Tests;

internal sealed class WindowTestSource : IWindowSnapshotSource
{
    public WindowScan Current = new(true, Array.Empty<WindowObservation>());
    public Func<WindowScan>? OnCapture { get; set; }
    public WindowScan Capture() => OnCapture?.Invoke() ?? Volatile.Read(ref Current);
    public WindowObservation? Observe(IntPtr window) => Volatile.Read(ref Current).Windows
        .FirstOrDefault(item => item.Identity.Handle == window);
    public void Set(params WindowObservation[] windows) => Volatile.Write(ref Current, new(true, windows));

    public static WindowObservation Window(int handle = 1, bool eligible = true, uint process = 10, uint thread = 20,
        bool suppressed = false, bool moving = false, Rectangle? bounds = null) => new(
            new(new IntPtr(handle), process, thread), bounds ?? new Rectangle(100, 100, 800, 600),
            eligible, suppressed, moving, "fixture.exe");
}

internal sealed class WindowTestSignals : IWindowLifecycleSignals
{
    public bool IsActive { get; private set; }
    public bool FailStart { get; set; }
    public event Action<WindowSignal>? Received;
    public void Start()
    {
        if (FailStart) throw new IOException("simulated native-signal failure");
        IsActive = true;
    }
    public void Stop() => IsActive = false;
    public void Emit(WindowSignal signal) => Received?.Invoke(signal);
    public void Dispose() => Stop();
}

internal sealed class ManualWindowClock : TimeProvider
{
    private long _milliseconds;
    public override long TimestampFrequency => 1000;
    public override long GetTimestamp() => Interlocked.Read(ref _milliseconds);
    public void Advance(long milliseconds) => Interlocked.Add(ref _milliseconds, milliseconds);
}
