using System.ComponentModel;
using System.Runtime.InteropServices;
using static CenterStage.Core.Tests.CoreNativeTestMethods;

namespace CenterStage.Core.Tests;

/// <summary>A callback on this test's current native thread; never targets an external process.</summary>
internal sealed class PendingApc : IDisposable
{
    private readonly ApcCallback _callback;
    private readonly uint _thread = GetCurrentThreadId();
    private bool _disposed;
    private int _calls;
    public int Calls => Volatile.Read(ref _calls);

    public PendingApc()
    {
        _callback = _ => Interlocked.Increment(ref _calls);
        if (QueueUserAPC(_callback, GetCurrentThread(), UIntPtr.Zero) == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (_thread != GetCurrentThreadId()) throw new InvalidOperationException("Drain the APC on its queuing thread.");
        SleepEx(0, true); // An explicit zero-time alertable drain, not a delay or an acquisition retry.
        GC.KeepAlive(_callback);
        _disposed = true;
    }
}
