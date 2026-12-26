using System.IO;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Services;

public sealed class DebugLogOptions
{
    public string DirectoryPath { get; init; } = ApplicationDataPaths.DirectoryPath;
    public int QueueCapacity { get; init; } = 1024;
    public int FileSizeLimitBytes { get; init; } = 1024 * 1024;
    public int RetainedFileCount { get; init; } = 5;
}

/// <summary>
/// One switchable provider with a bounded queue. Only its worker writes log files.
/// Disable drains the current session before returning, so stopped logs cannot grow.
/// </summary>
public sealed class DebugFileLogger : IDebugFileLogger, ILoggerProvider
{
    private readonly object _gate = new();
    private readonly object _lifecycleGate = new();
    private readonly DebugLogOptions _options;
    private Session? _session;
    private bool _disposed;
    private long _droppedMessageCount;
    private string? _lastError;

    public DebugFileLogger(ILoggerFactory loggerFactory, DebugLogOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        _options = options ?? new DebugLogOptions();
        if (string.IsNullOrWhiteSpace(_options.DirectoryPath) || _options.QueueCapacity < 1 ||
            _options.FileSizeLimitBytes < 128 || _options.RetainedFileCount < 1)
            throw new ArgumentException("Log directory, queue capacity, file size, and retention must be valid.", nameof(options));

        // Register once: cached ILogger instances consult this provider's current session.
        loggerFactory.AddProvider(this);
    }

    public bool IsEnabled { get { lock (_gate) return _session != null; } }
    public long DroppedMessageCount => Interlocked.Read(ref _droppedMessageCount);
    public string? LastError => Volatile.Read(ref _lastError);
    public string? GetCurrentLogFilePath() { lock (_gate) return _session?.Path; }

    public string? EnableDebugLogging()
    {
        lock (_lifecycleGate)
        lock (_gate)
        {
            if (_disposed) return null;
            if (_session != null) return _session.Path;
            try
            {
                Directory.CreateDirectory(_options.DirectoryPath);
                var path = Path.Combine(_options.DirectoryPath,
                    string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"debug_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{Guid.NewGuid():N}.log"));
                // Existence of this kernel object protects the session across close/reopen during rotation.
                var lease = new Mutex(false, LeaseName(path), Settings.ProfileTransaction.UserAcrossSessions);
                StreamWriter writer;
                try { writer = OpenWriter(path, FileMode.CreateNew); }
                catch { lease.Dispose(); throw; }
                Volatile.Write(ref _lastError, null);
                _session = new Session(path, writer, lease, _options.QueueCapacity);
                var session = _session;
                session.Worker = Task.Run(() => WriteSessionAsync(session));
                return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Volatile.Write(ref _lastError, ex.Message);
                return null;
            }
        }
    }

    public void DisableDebugLogging()
    {
        lock (_lifecycleGate)
        {
            Session? session;
            lock (_gate) { session = _session; _session = null; }
            Drain(session);
        }
    }

    public DebugLogTarget? CurrentTarget { get { lock (_gate) return _session?.Target; } }

    public DebugLogClearResult ClearLogFile(DebugLogTarget? expected = null)
    {
        lock (_lifecycleGate) return ClearCurrentSession(expected);
    }

    private DebugLogClearResult ClearCurrentSession(DebugLogTarget? expected)
    {
        Session? session;
        lock (_gate) session = _session;
        if (session == null) return new(DebugLogClearStatus.Inactive);
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            // A control operation waits for queue space; hook-originated logs never wait.
            session.Queue.Writer.WriteAsync(new LogEntry(null, completion, expected)).AsTask().GetAwaiter().GetResult();
            if (!completion.Task.GetAwaiter().GetResult()) return new(DebugLogClearStatus.Changed);
            return new(DebugLogClearStatus.Cleared, session.Path);
        }
        catch (Exception ex) when (ex is ChannelClosedException or IOException or UnauthorizedAccessException)
        {
            Volatile.Write(ref _lastError, ex.Message);
            return new(DebugLogClearStatus.Failed, session.Path, ex.Message);
        }
    }

    public ILogger CreateLogger(string categoryName) => new SessionLogger(this, categoryName);

    private void Enqueue(Session session, long clearVersion, LogLevel level, string category, string message, Exception? exception)
    {
        var entry = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] [{category}] {message}");
        if (exception != null) entry += Environment.NewLine + exception;
        // Reserve '[' at the start of a line for real record headers, before applying the byte limit.
        entry = entry.Replace("\n[", "\n [").Replace("\r[", "\r [");
        if (!session.Queue.Writer.TryWrite(new LogEntry(LimitEntry(entry), null, ClearVersion: clearVersion)))
            Interlocked.Increment(ref _droppedMessageCount);
    }

    private async Task WriteSessionAsync(Session session)
    {
        var writer = session.Writer;
        long length = 0;
        var part = 0;
        var writingMessage = false;
        try
        {
            PruneFiles(session.Path);
            while (await session.Queue.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (session.Queue.Reader.TryRead(out var entry))
                {
                    if (entry.ClearCompletion != null)
                    {
                        // Check in queue order, after any earlier write that rotated the same path.
                        if (entry.Expected != null && entry.Expected != session.Target)
                        {
                            entry.ClearCompletion.TrySetResult(false);
                            continue;
                        }
                        try
                        {
                            writer.Dispose();
                            writer = OpenWriter(session.Path, FileMode.Create);
                            length = 0;
                            lock (_gate)
                            {
                                session.AdvanceTarget();
                                session.ClearVersion++;
                            }
                            entry.ClearCompletion.TrySetResult(true);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            entry.ClearCompletion.TrySetException(ex);
                            throw;
                        }
                        continue;
                    }

                    // A clear can overtake formatting or sit ahead of this message in the queue.
                    // Rotation alone must not discard queued messages.
                    if (entry.ClearVersion != session.ClearVersion) continue;
                    writingMessage = true;
                    var line = entry.Text!;
                    var bytes = Encoding.UTF8.GetByteCount(line) + Encoding.UTF8.GetByteCount(Environment.NewLine);
                    if (length + bytes > _options.FileSizeLimitBytes)
                    {
                        writer.Dispose();
                        File.Move(session.Path, Path.ChangeExtension(session.Path, $"{++part}.log"));
                        writer = OpenWriter(session.Path, FileMode.CreateNew);
                        lock (_gate) session.AdvanceTarget();
                        length = 0;
                        PruneFiles(session.Path);
                    }
                    writer.WriteLine(line);
                    writingMessage = false;
                    length += bytes;
                }
                writer.Flush();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Volatile.Write(ref _lastError, ex.Message);
            lock (_gate) { if (ReferenceEquals(_session, session)) _session = null; }
            session.Queue.Writer.TryComplete();
            // The message that triggered rotation or failed during WriteLine already left the queue.
            if (writingMessage) Interlocked.Increment(ref _droppedMessageCount);
            while (session.Queue.Reader.TryRead(out var pending))
            {
                if (pending.ClearCompletion is { } clear) clear.TrySetException(ex);
                else Interlocked.Increment(ref _droppedMessageCount);
            }
        }
        finally
        {
            try { writer.Dispose(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Volatile.Write(ref _lastError, ex.Message); }
            finally { session.Lease.Dispose(); }
        }
    }

    private string LimitEntry(string text)
    {
        var budget = Math.Min(16 * 1024,
            _options.FileSizeLimitBytes - Encoding.UTF8.GetByteCount(Environment.NewLine));
        if (Encoding.UTF8.GetByteCount(text) <= budget) return text;
        const string marker = " [truncated]";
        var buffer = new byte[budget - Encoding.UTF8.GetByteCount(marker)];
        Encoding.UTF8.GetEncoder().Convert(text.AsSpan(), buffer, true,
            out _, out var usedBytes, out _);
        return Encoding.UTF8.GetString(buffer, 0, usedBytes) + marker;
    }

    private static string LeaseName(string path) => Settings.ProfileTransaction.PathMutexName("CenterStage.Log.", path);

    private static bool HasLiveWriter(string path)
    {
        if (!Mutex.TryOpenExisting(LeaseName(path), Settings.ProfileTransaction.UserAcrossSessions, out var lease)) return false;
        lease.Dispose();
        return true;
    }

    private void PruneFiles(string activePath)
    {
        foreach (var file in new DirectoryInfo(_options.DirectoryPath).GetFiles("debug_*.log")
            // Only session names and numbered rotations produced by this logger are eligible.
            .Where(file => System.Text.RegularExpressions.Regex.IsMatch(file.Name,
                @"\Adebug_[0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2}_[0-9a-f]{32}(?:\.[1-9][0-9]*)?\.log\z"))
            .Where(file => DateTime.TryParseExact(file.Name.AsSpan("debug_".Length, "yyyy-MM-dd_HH-mm-ss".Length),
                "yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _))
            .Where(file => !string.Equals(file.FullName, activePath, StringComparison.OrdinalIgnoreCase))
            .Where(file => !HasLiveWriter(file.FullName))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenByDescending(file => file.Name[..file.Name.IndexOf('.')], StringComparer.Ordinal)
            // Within a tied session the unnumbered file is last written. Rotations have
            // no leading zeros, so compare digit counts before comparing digits.
            .ThenByDescending(file => file.Name.IndexOf('.') == file.Name.LastIndexOf('.'))
            .ThenByDescending(file => file.Name.Length)
            .ThenByDescending(file => file.Name, StringComparer.Ordinal)
            .Skip(_options.RetainedFileCount - 1))
        {
            try { file.Delete(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Volatile.Write(ref _lastError, ex.Message); }
        }
    }

    private static StreamWriter OpenWriter(string path, FileMode mode) => new(
        new FileStream(path, mode, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false));

    private static void Drain(Session? session)
    {
        if (session == null) return;
        session.Queue.Writer.TryComplete();
        session.Worker.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        lock (_lifecycleGate)
        {
            Session? session;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                session = _session;
                _session = null;
            }
            Drain(session);
        }
    }

    private sealed class Session(string path, StreamWriter writer, Mutex lease, int capacity)
    {
        public DebugLogTarget Target { get; private set; } = new(path, 0);
        public long ClearVersion { get; set; }
        public void AdvanceTarget() => Target = Target with { Generation = Target.Generation + 1 };
        public string Path { get; } = path;
        public StreamWriter Writer { get; } = writer;
        public Mutex Lease { get; } = lease;
        public Channel<LogEntry> Queue { get; } = Channel.CreateBounded<LogEntry>(
            new BoundedChannelOptions(capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
        public Task Worker { get; set; } = Task.CompletedTask;
    }

    private sealed record LogEntry(string? Text, TaskCompletionSource<bool>? ClearCompletion,
        DebugLogTarget? Expected = null, long ClearVersion = 0);

    private sealed class SessionLogger(DebugFileLogger owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level is >= LogLevel.Trace and < LogLevel.None && owner.IsEnabled;
        public void Log<TState>(LogLevel level, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (level is < LogLevel.Trace or >= LogLevel.None) return;
            // Formatting can outlive a session. Never redirect its output to a replacement queue.
            Session? session;
            long clearVersion;
            lock (owner._gate)
            {
                session = owner._session;
                if (session == null) return;
                clearVersion = session.ClearVersion;
            }
            owner.Enqueue(session, clearVersion, level, category, formatter(state, exception), exception);
        }
    }
}
