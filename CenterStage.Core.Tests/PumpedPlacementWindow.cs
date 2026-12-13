using System.ComponentModel;
using System.Runtime.InteropServices;
using static CenterStage.Core.Tests.CoreNativeTestMethods;

namespace CenterStage.Core.Tests;

/// <summary>A nonactivating owned HWND with a controllable owner thread, never a user's application.</summary>
internal sealed class PumpedPlacementWindow : IDisposable
{
    private readonly Thread _thread;
    private readonly WndProc _procedure;
    private readonly ManualResetEventSlim _release = new(true);
    private readonly TaskCompletionSource<IntPtr> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private uint _threadId;
    private int _blockProbe, _blockMove, _rejectMove, _track;
    private int _moves;
    public IntPtr Handle { get; }
    public int MoveMessages => Volatile.Read(ref _moves);
    public TaskCompletionSource ProbeEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource MoveEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public PumpedPlacementWindow()
    {
        _procedure = Procedure;
        _thread = new Thread(Run) { IsBackground = true };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        Handle = _ready.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
    }
    public void BlockProbe() { _release.Reset(); Volatile.Write(ref _track, 1); Volatile.Write(ref _blockProbe, 1); }
    public void BlockMove() { _release.Reset(); Volatile.Write(ref _track, 1); Volatile.Write(ref _blockMove, 1); }
    public void RejectMove() { Volatile.Write(ref _track, 1); Volatile.Write(ref _rejectMove, 1); }
    public void Release() => _release.Set();
    private IntPtr Procedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == 0 && Volatile.Read(ref _blockProbe) != 0)
        { ProbeEntered.TrySetResult(); _release.Wait(TimeSpan.FromSeconds(5)); }
        if (message == 0x46)
        {
            if (Volatile.Read(ref _track) != 0) Interlocked.Increment(ref _moves);
            if (Volatile.Read(ref _blockMove) != 0)
            { MoveEntered.TrySetResult(); _release.Wait(TimeSpan.FromSeconds(5)); }
            if (Volatile.Read(ref _rejectMove) != 0)
            {
                var position = Marshal.PtrToStructure<WindowPosition>(lParam);
                position.Flags |= 2; // SWP_NOMOVE: prove queue acceptance is not placement success.
                Marshal.StructureToPtr(position, lParam, false);
            }
        }
        return DefWindowProcW(window, message, wParam, lParam);
    }
    private void Run()
    {
        var name = "CenterStage.Tests." + Guid.NewGuid().ToString("N");
        var module = GetModuleHandleW(null);
        IntPtr window = IntPtr.Zero;
        ushort atom = 0;
        try
        {
            using var pixels = new PhysicalPixels();
            _threadId = GetCurrentThreadId();
            var type = new WindowClass { Size = (uint)Marshal.SizeOf<WindowClass>(), Procedure = Marshal.GetFunctionPointerForDelegate(_procedure),
                Instance = module, Name = name };
            atom = RegisterClassExW(ref type);
            if (atom == 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            window = CreateWindowExW(0x08000080, name, "CenterStage controlled placement fixture", 0x00CF0000,
                100, 100, 500, 400, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
            if (window == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastPInvokeError());
            ShowWindow(window, 4);
            _ready.TrySetResult(window);
            while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
            { TranslateMessage(ref message); DispatchMessageW(ref message); }
        }
        catch (Exception ex) { _ready.TrySetException(ex); }
        finally
        {
            if (window != IntPtr.Zero) DestroyWindow(window);
            if (atom != 0) UnregisterClassW(name, module);
            GC.KeepAlive(_procedure);
        }
    }
    public void Dispose()
    {
        Release();
        PostThreadMessageW(_threadId, 0x12, IntPtr.Zero, IntPtr.Zero);
        if (!_thread.Join(TimeSpan.FromSeconds(5))) throw new TimeoutException("Owned placement fixture did not stop.");
        _release.Dispose();
    }
}
