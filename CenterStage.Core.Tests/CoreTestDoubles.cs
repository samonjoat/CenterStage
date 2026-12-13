using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Reflection;
using CenterStage.Core.Hooks;
using CenterStage.Core.Hotkeys;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Native;
using CenterStage.Core.Services;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Tests;

internal sealed class TempDir : IDisposable
{
    public string FullPath { get; } = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
    public TempDir(bool create = false) { if (create) Directory.CreateDirectory(FullPath); }
    public string File(string name) => Path.Combine(FullPath, name);
    public void EnsureCreated() => Directory.CreateDirectory(FullPath);
    public void Dispose() { if (Directory.Exists(FullPath)) Directory.Delete(FullPath, true); }
}

internal static class CoreTestHost
{
    public static string NativeHostPath => typeof(CoreTestHost).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "CenterStageNativeHostPath").Value!;
}

internal sealed class CapturingLogger<T> : ILogger<T>
{
    public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();
    public IEnumerable<string> Messages => Entries.Select(e => e.Message);
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Enqueue((logLevel, formatter(state, exception)));
}

internal sealed class StubKeyboardHook : IKeyboardHook
{
    public bool IsHookInstalled { get; private set; }
    public bool InstallHook() => IsHookInstalled = true;
    public bool UninstallHook() { IsHookInstalled = false; return true; }
    public event Action<int, IntPtr, IntPtr> KeyboardEvent { add { } remove { } }
    public void Dispose() { }
}

internal sealed class StubHotkeyDetector : IHotkeyDetector
{
    public TimeSpan Timeout => TimeSpan.FromSeconds(1);
    public void SetTimeout(TimeSpan timeout) { }
    public void SetHotkey(string key) { }
    public void SetPressCount(int count) { }
    public void ProcessKeyEvent(int key, IntPtr message, IntPtr data) { }
    public event Action HotkeyDetected { add { } remove { } }
    public void Dispose() { }
}

internal sealed class StubWindowMonitor(bool startActive = false, bool reserve = false) : IWindowMonitor
{
    public int Reservations { get; private set; }
    public bool IsMonitoring { get; private set; } = startActive;
    public string? DetectionError => null;
    public event Action? DetectionStateChanged { add { } remove { } }
    public event EventHandler<List<IntPtr>>? NewWindowsDetected;
    public void Emit(params IntPtr[] windows) => NewWindowsDetected?.Invoke(this, windows.ToList());
    public void StartMonitoring() => IsMonitoring = true;
    public void StopMonitoring() => IsMonitoring = false;
    public void WaitForIdle() { }
    public CenteringReservation? TryReserve(IntPtr window)
    {
        if (!reserve) return null;
        Reservations++;
        var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
        return new(1, 1, new(window, process, thread));
    }
    public bool IsReservationCurrent(CenteringReservation reservation) => reserve && IsMonitoring;
    public bool IsReservationActive(CenteringReservation reservation) => reserve && IsMonitoring;
    public void SuppressAutomatic(WindowIdentity identity) { }
    public void Complete(CenteringReservation reservation, bool success, bool attempted) { }
    public void Dispose() { }
}

internal sealed class FixedMonitorService(MonitorInfo primary, params MonitorInfo[] additional) : IMonitorService
{
    public FixedMonitorService() : this(new MonitorInfo { Bounds = new(0, 0, 1920, 1080), WorkArea = new(0, 0, 1920, 1080) }) { }
    public MonitorInfo? GetMonitorFromWindow(IntPtr window) => primary;
    public IEnumerable<MonitorInfo> GetAllMonitors() => additional.Prepend(primary);
}

internal sealed class AllowedWindowState : IWindowStateService
{
    public WindowState GetWindowState(IntPtr window) => WindowState.Normal;
    public bool CanCenterWindow(IntPtr window, bool isManual = false) => true;
    public bool IsFullscreen(IntPtr window) => false;
}

internal sealed class RecordingNotifications : INotificationService
{
    public List<string> SucceededApps { get; } = new();
    public List<string> FailedReasons { get; } = new();
    public void ShowCenteringSucceededNotification(string processName, bool isManual) => SucceededApps.Add(processName);
    public void ShowCenteringFailedNotification(string processName, string reason) => FailedReasons.Add(reason);
}

internal sealed class StubBoundsService(Rectangle outer, Rectangle visible) : IWindowBoundsService
{
    public StubBoundsService() : this(new Rectangle(100, 100, 600, 400), new Rectangle(100, 100, 600, 400)) { }
    public Rectangle GetWindowBounds(IntPtr window) => visible;
    public WindowFrameBounds? GetWindowFrameBounds(IntPtr window) => new(outer, visible);
}

internal sealed class DelegatePlacementService(Func<IntPtr, CenteringOutcome> place) : IWindowPlacementService
{
    public int Calls { get; private set; }
    public CenteringOutcome Place(IntPtr window, WindowFrameBounds original, Point outerOrigin, Func<bool> canMove, Func<bool> isActive)
    {
        Calls++;
        return place(window);
    }
    public static DelegatePlacementService Fixed(CenteringOutcome outcome) => new(_ => outcome);
    public static DelegatePlacementService CountingCentered() => new(_ => new(CenteringStatus.Centered, true));
}

internal sealed class ThrowingNativeServices(string message, CenteringEligibility? rejectReason = null)
    : IWindowBoundsService, IMonitorService, IWindowStateService, INotificationService
{
    private Exception Unexpected() => new InvalidOperationException(message);
    public bool CanCenterWindow(IntPtr window, bool isManual = false) => rejectReason.HasValue ? false : throw Unexpected();
    public CenteringEligibility EvaluateWindow(IntPtr window, bool isManual = false) => rejectReason ?? throw Unexpected();
    public WindowState GetWindowState(IntPtr window) => throw Unexpected();
    public bool IsFullscreen(IntPtr window) => throw Unexpected();
    public Rectangle GetWindowBounds(IntPtr window) => throw Unexpected();
    public WindowFrameBounds? GetWindowFrameBounds(IntPtr window) => throw Unexpected();
    public MonitorInfo? GetMonitorFromWindow(IntPtr window) => throw Unexpected();
    public IEnumerable<MonitorInfo> GetAllMonitors() => throw Unexpected();
    public void ShowCenteringSucceededNotification(string process, bool manual) => throw Unexpected();
    public void ShowCenteringFailedNotification(string process, string reason) => throw Unexpected();
}
