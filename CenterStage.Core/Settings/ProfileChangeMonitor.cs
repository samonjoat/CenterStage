using System.IO;

namespace CenterStage.Core.Settings;

/// <summary>Reads file metadata off the UI thread. A periodic reread also covers equal file timestamps.</summary>
internal sealed class ProfileChangeMonitor : IDisposable
{
    private readonly string _path;
    private readonly Action _refresh;
    private readonly System.Threading.Timer _timer;
    private readonly string? _companion;
    private readonly Func<bool>? _needsRetry;
    private (long Primary, long Companion) _stamp;
    private int _busy, _ticks, _disposed;

    public ProfileChangeMonitor(string path, Action refresh, string? companion = null, Func<bool>? needsRetry = null)
    {
        _path = path;
        _companion = companion;
        _needsRetry = needsRetry;
        _refresh = refresh;
        _timer = new System.Threading.Timer(_ => Poll(), null, 1000, 1000);
    }

    private void Poll()
    {
        if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _busy, 1) != 0) return;
        try
        {
            var stamp = (Timestamp(_path), _companion == null ? 0 : Timestamp(_companion));
            if (stamp == _stamp && ++_ticks < 30 && _needsRetry?.Invoke() != true) return;
            _refresh();
            _stamp = stamp;
            _ticks = 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        { /* Retry at the next tick. The storage owner exposes persistent read/write errors. */ }
        finally { Volatile.Write(ref _busy, 0); }
    }

    private static long Timestamp(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? file.LastWriteTimeUtc.Ticks : 0;
    }

    public void Dispose() { Volatile.Write(ref _disposed, 1); _timer.Dispose(); }
}
