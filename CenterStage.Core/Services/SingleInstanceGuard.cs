using System.Security.Principal;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CenterStage.Core.Services;

/// <summary>Own on the application entry thread and dispose on that same thread.</summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private readonly int _ownerThread;
    private bool _disposed;
    public bool IsOwner { get; }

    public static string DefaultName
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return @"Local\CenterStage." + identity.User!.Value;
        }
    }

    public SingleInstanceGuard(string name)
    {
        _mutex = new Mutex(initiallyOwned: false, name);
        try
        {
            // Mutex.WaitOne(0) is alertable: a queued APC can become a timeout without
            // observing an available mutex. Startup needs one nonalertable native probe.
            var result = WaitForSingleObject(_mutex.SafeWaitHandle, 0);
            IsOwner = result switch
            {
                0 or 0x80 => true, // WAIT_OBJECT_0 / WAIT_ABANDONED both grant ownership.
                0x102 => false,    // WAIT_TIMEOUT: another thread still owns it.
                uint.MaxValue => throw new Win32Exception(Marshal.GetLastWin32Error()),
                _ => throw new InvalidOperationException($"Unexpected mutex wait result: 0x{result:X}")
            };
            _ownerThread = Environment.CurrentManagedThreadId;
        }
        catch { _mutex.Dispose(); throw; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (IsOwner && _ownerThread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Instance ownership must be released on its acquiring thread.");
        _disposed = true;
        try { if (IsOwner) _mutex.ReleaseMutex(); }
        finally { _mutex.Dispose(); }
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);
}
