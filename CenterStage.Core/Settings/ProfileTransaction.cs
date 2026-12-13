using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace CenterStage.Core.Settings;

/// <summary>Serializes a read/change/replace transaction for one user across Windows sessions.</summary>
internal sealed class ProfileTransaction : IDisposable
{
    internal static NamedWaitHandleOptions UserAcrossSessions => new() { CurrentUserOnly = true, CurrentSessionOnly = false };
    internal static string PathMutexName(string prefix, string path) => prefix + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));

    private readonly Mutex _mutex;
    private ProfileTransaction(Mutex mutex) => _mutex = mutex;

    public static ProfileTransaction Acquire(string path, uint waitMilliseconds = 3000)
    {
        var mutex = new Mutex(false, PathMutexName("CenterStage.Storage.", path), UserAcrossSessions);
        try
        {
            if (!Native.NativeMethods.TryAcquireMutex(mutex, waitMilliseconds))
                throw new IOException("Another CenterStage session is saving. Try again.");
            return new ProfileTransaction(mutex);
        }
        catch { mutex.Dispose(); throw; }
    }

    public void Dispose()
    {
        try { _mutex.ReleaseMutex(); }
        finally { _mutex.Dispose(); }
    }
}
