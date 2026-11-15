using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Monitoring;

/// <summary>Owns its message pump and WinEvent hooks on one dedicated thread; callbacks only publish metadata.</summary>
public sealed class NativeWindowLifecycleSignals : IWindowLifecycleSignals
{
    private readonly object _gate = new();
    private readonly ILogger<NativeWindowLifecycleSignals>? _logger;
    private readonly uint _processId;
    private readonly bool _skipOwnProcess;
    private Session? _session;
    private bool _disposed;

    public NativeWindowLifecycleSignals(ILogger<NativeWindowLifecycleSignals>? logger = null)
        : this(0, true, logger) { }

    internal NativeWindowLifecycleSignals(uint processId, bool skipOwnProcess,
        ILogger<NativeWindowLifecycleSignals>? logger = null)
    { _processId = processId; _skipOwnProcess = skipOwnProcess; _logger = logger; }

    public event Action<WindowSignal>? Received;
    public bool IsActive => Volatile.Read(ref _session) is { } session &&
        !Volatile.Read(ref session.Stopped) && session.Thread!.IsAlive;

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_session != null && IsActive) return;
            var session = new Session();
            session.Thread = new Thread(() => Run(session)) { IsBackground = true, Name = "CenterStage window events" };
            session.Thread.SetApartmentState(ApartmentState.STA);
            _session = session;
            session.Thread.Start();
            try { session.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult(); }
            catch
            {
                _session = null;
                Volatile.Write(ref session.Stopped, true);
                if (session.ThreadId != 0) PostThreadMessageW(session.ThreadId, 0x12, IntPtr.Zero, IntPtr.Zero);
                session.Thread.Join(TimeSpan.FromSeconds(5));
                throw;
            }
        }
    }

    public void Stop()
    {
        Session? session;
        lock (_gate) { session = _session; _session = null; }
        if (session == null) return;
        Volatile.Write(ref session.Stopped, true);
        if (session.ThreadId != 0) PostThreadMessageW(session.ThreadId, 0x12, IntPtr.Zero, IntPtr.Zero);
        if (Thread.CurrentThread != session.Thread && !session.Thread!.Join(TimeSpan.FromSeconds(5)))
            throw new TimeoutException("The window-event thread did not stop.");
    }

    private void Run(Session session)
    {
        IntPtr objects = IntPtr.Zero, movement = IntPtr.Zero;
        WinEventDelegate callback = (hook, type, window, objectId, childId, thread, time) =>
            Callback(session, type, window, objectId, childId, thread);
        var root = GCHandle.Alloc(callback);
        try
        {
            session.ThreadId = GetCurrentThreadId();
            PeekMessageW(out _, IntPtr.Zero, 0, 0, 0); // Create the thread message queue before reporting readiness.
            var flags = _skipOwnProcess ? 2u : 0u; // WINEVENT_OUTOFCONTEXT | optional SKIPOWNPROCESS
            objects = SetWinEventHook(0x8000, 0x8003, IntPtr.Zero, callback, _processId, 0, flags);
            if (objects == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            movement = SetWinEventHook(0x000A, 0x000B, IntPtr.Zero, callback, _processId, 0, flags);
            if (movement == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            session.Ready.TrySetResult();
            int result;
            while ((result = GetMessageW(out var message, IntPtr.Zero, 0, 0)) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessageW(ref message);
            }
            if (result < 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch (Exception ex)
        {
            Volatile.Write(ref session.Stopped, true);
            session.Ready.TrySetException(ex);
            _logger?.LogError(ex, "Window-event thread failed");
        }
        finally
        {
            Volatile.Write(ref session.Stopped, true);
            if (movement != IntPtr.Zero) UnhookWinEvent(movement);
            if (objects != IntPtr.Zero) UnhookWinEvent(objects);
            root.Free();
        }
    }

    private void Callback(Session session, uint type, IntPtr window, int objectId, int childId, uint thread)
    {
        if (Volatile.Read(ref session.Stopped)) return;
        if (window == IntPtr.Zero || objectId != 0 || childId != 0) return;
        WindowSignalKind? kind = type switch
        {
            0x8000 => WindowSignalKind.Created,
            0x8001 => WindowSignalKind.Destroyed,
            0x8002 => WindowSignalKind.Shown,
            0x8003 => WindowSignalKind.Hidden,
            0x000A => WindowSignalKind.MoveStarted,
            0x000B => WindowSignalKind.MoveEnded,
            _ => null
        };
        if (kind == null) return;
        var handlers = Received;
        if (handlers == null) return;
        foreach (Action<WindowSignal> handler in handlers.GetInvocationList())
        {
            if (Volatile.Read(ref session.Stopped)) break;
            try { handler(new(window, kind.Value, thread)); }
            catch (Exception ex) { _logger?.LogError(ex, "Window-event observer failed"); }
        }
    }

    public void Dispose()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; }
        Stop();
    }

    private sealed class Session
    {
        public Thread? Thread;
        public uint ThreadId;
        public bool Stopped;
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private delegate void WinEventDelegate(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time);
    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam, LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWinEventHook(uint minimum, uint maximum, IntPtr module,
        WinEventDelegate callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetMessageW(out Message message, IntPtr window, uint minimum, uint maximum);
    [DllImport("user32.dll")]
    private static extern bool PeekMessageW(out Message message, IntPtr window, uint minimum, uint maximum, uint flags);
    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref Message message);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessageW(uint thread, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
