using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace CenterStage.Core.Settings;

/// <summary>Serializes a read/change/replace transaction for one user across Windows sessions.</summary>
internal sealed class ProfileTransaction : IDisposable
{
    private readonly Mutex _mutex;
    private ProfileTransaction(Mutex mutex) => _mutex = mutex;

    public static ProfileTransaction Acquire(string path, uint waitMilliseconds = 3000)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));
        var mutex = new Mutex(false, "CenterStage.Storage." + key,
            new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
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
