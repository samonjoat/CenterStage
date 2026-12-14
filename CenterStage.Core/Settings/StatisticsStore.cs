using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Settings;

/// <summary>Persists owned snapshots without mutating callers, with replacement and backup recovery.</summary>
public sealed class StatisticsStore
{
    private readonly ILogger<StatisticsStore>? _logger;
    private readonly string _statsPath;
    private readonly JsonSerializerOptions _jsonOptions = SettingsService.CreateJsonOptions();
    internal int MaximumBytes { get; init; } = 32 * 1024 * 1024;
    private bool _preserveBackup;
    private string? _lastError;

    public StatisticsStore(ILogger<StatisticsStore>? logger = null, string? statsPath = null)
        : this(logger, statsPath, statsPath == null
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) : string.Empty) { }

    internal StatisticsStore(ILogger<StatisticsStore>? logger, string? statsPath,
        string applicationDataRoot)
    {
        _logger = logger;
        _statsPath = Path.GetFullPath(statsPath ?? ApplicationDataPaths.GetStatisticsPath(applicationDataRoot));
    }

    public string? LastError => Volatile.Read(ref _lastError);

    public CenteringStatistics LoadStats() => ReadHistory() ?? new CenteringStatistics();
    internal string StoragePath => _statsPath;
    internal string ResetPath => _statsPath + ".reset";

    internal Guid? CurrentResetId()
    {
        try { var id = ReadResetMarker().Id; return id == Guid.Empty ? null : id; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Volatile.Write(ref _lastError, ex.Message);
            return null;
        }
    }

    private (Guid Id, bool Pending) ReadResetMarker()
    {
        try
        {
            using var stream = new FileStream(ResetPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 64) throw new IOException("Invalid statistics reset record.");
            using var reader = new StreamReader(stream);
            var token = reader.ReadToEnd();
            var pending = token.StartsWith("pending ", StringComparison.Ordinal);
            if (!Guid.TryParseExact(pending ? token[8..] : token, "N", out var id) || id == Guid.Empty)
                throw new IOException("Invalid statistics reset record.");
            return (id, pending);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return (Guid.Empty, false); }
    }

    // Null means existing history could not be read. An absent profile is a valid empty history.
    internal CenteringStatistics? ReadHistory()
    {
        try
        {
            using var transaction = ProfileTransaction.Acquire(_statsPath);
            return ReadHistoryUnderTransaction();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Volatile.Write(ref _lastError, ex.Message);
            return null;
        }
    }

    private CenteringStatistics? ReadHistoryUnderTransaction()
    {
        _preserveBackup = false;
        _lastError = null;
        Guid resetId;
        try
        {
            var marker = ReadResetMarker();
            resetId = marker.Id;
            if (marker.Pending) FinishReset(resetId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _lastError = ex.Message;
            return null;
        }
        foreach (var path in new[] { _statsPath, _statsPath + ".bak" })
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length > MaximumBytes)
                    throw new JsonException("Statistics file exceeds 32 MiB.");
                var stats = JsonSerializer.Deserialize<CenteringStatistics>(stream, _jsonOptions)
                    ?? throw new JsonException("Statistics cannot be null.");
                if (stats.ResetId != resetId)
                {
                    if (resetId == Guid.Empty)
                        throw new IOException("The statistics reset record is missing. Restore it with the matching history or explicitly reset Statistics.");
                    continue;
                }
                if (resetId == Guid.Empty && path == _statsPath && BackupRequiresMarker())
                    throw new IOException("The statistics backup requires a missing reset record. The existing files have been preserved.");
                Validate(stats);
                stats.PruneOldEvents();
                _preserveBackup = path != _statsPath;
                return stats;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                _lastError = ex.Message;
                _logger?.LogWarning(ex, "Could not read statistics at {Path}", path);
                // A locked primary may be newer than its backup. Retry it before replacing either copy.
                if (ex is IOException or UnauthorizedAccessException) return null;
            }
        }
        // No validated primary: a restored file from before the reset must not become a backup.
        _preserveBackup = true;
        return _lastError == null ? new CenteringStatistics { ResetId = resetId } : null;
    }

    // A snapshot can identify which generation new activity belongs to without authorizing
    // a write or exposing the stored history while its authoritative reset marker is unavailable.
    internal Guid? InitialActivityGeneration()
    {
        if (CurrentResetId() is Guid marker) return marker;
        return TryReadHint(_statsPath) ?? TryReadHint(_statsPath + ".bak");
    }

    private Guid? TryReadHint(string path)
    {
        try { return SnapshotGenerationAt(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private bool BackupRequiresMarker()
    {
        try { return SnapshotGenerationAt(_statsPath + ".bak") is Guid id && id != Guid.Empty; }
        catch (JsonException) { return false; }
    }

    private Guid? SnapshotGenerationAt(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length > MaximumBytes) throw new JsonException("Statistics exceed the storage limit.");
            Span<byte> header = stackalloc byte[160];
            int count = file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            // Match the stream deserializer when a restored snapshot includes a UTF-8 BOM.
            var preamble = System.Text.Encoding.UTF8.Preamble;
            var offset = header[..count].StartsWith(preamble) ? preamble.Length : 0;
            var reader = new Utf8JsonReader(header[offset..count], count == file.Length, default);
            if (reader.Read() && reader.TokenType == JsonTokenType.StartObject && reader.Read() &&
                reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("resetId") &&
                reader.Read() && reader.TokenType == JsonTokenType.String && reader.TryGetGuid(out var id))
                return id;
            file.Position = 0;
            return JsonSerializer.Deserialize<SnapshotGeneration>(file, _jsonOptions)?.ResetId;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private sealed record SnapshotGeneration(Guid ResetId);

    internal Guid ResetHistory()
    {
        using var transaction = ProfileTransaction.Acquire(_statsPath);
        var id = Guid.NewGuid();
        try
        {
            // A locked existing file fails before commitment. Once the marker exists, old generations
            // can never be recovered; interrupted cleanup is retried before reading or writing activity.
            foreach (var path in new[] { _statsPath, _statsPath + ".bak" })
            {
                if (!File.Exists(path)) continue;
                using var check = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete);
            }
            AtomicJsonFile.Write(ResetPath, "pending " + id.ToString("N"), preserveBackup: true);
            try { FinishReset(id); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new StatisticsResetPendingException(id, ex);
            }
            _lastError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _lastError = ex.Message;
            throw;
        }
        return id;
    }

    private void FinishReset(Guid id)
    {
        var prefix = Path.GetFileName(_statsPath) + ".";
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(_statsPath)!, prefix + "*.tmp"))
        {
            var name = Path.GetFileName(file);
            if (name.Length == prefix.Length + 32 + 4 &&
                name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParseExact(name.AsSpan(prefix.Length, 32), "N", out _)) File.Delete(file);
        }
        File.Delete(_statsPath + ".bak");
        var empty = new CenteringStatistics { ResetId = id, Revision = Guid.NewGuid() };
        AtomicJsonFile.Write(_statsPath, JsonSerializer.Serialize(empty, _jsonOptions), preserveBackup: true);
        AtomicJsonFile.Write(ResetPath, id.ToString("N"), preserveBackup: true);
        _preserveBackup = false;
    }

    internal CenteringStatistics ApplyChanges(CenteringStatistics delta, out Guid previousRevision)
    {
        using var transaction = ProfileTransaction.Acquire(_statsPath);
        var latest = ReadHistoryUnderTransaction() ?? throw new IOException("Statistics are pending: " + LastError);
        previousRevision = latest.Revision;
        if (latest.ResetId != delta.ResetId || (delta.TotalCenteringAttempts == 0 && delta.SkippedDueToExclusions == 0))
            return latest;
        var merged = CenteringStatistics.Combine(latest, delta);
        merged.Revision = Guid.NewGuid();
        WriteStats(merged);
        return merged;
    }

    public void SaveStats(CenteringStatistics stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        using var transaction = ProfileTransaction.Acquire(_statsPath);
        var latest = ReadHistoryUnderTransaction();
        if (latest == null)
            throw new IOException("Cannot replace unresolved statistics: " + LastError);
        if (stats.ResetId != latest.ResetId)
            throw new InvalidOperationException("Statistics were reset. Reload the current history before saving.");
        Validate(stats);
        var snapshot = stats.Clone();
        snapshot.ResetId = latest.ResetId;
        snapshot.Revision = Guid.NewGuid();
        WriteStats(snapshot);
    }

    private void WriteStats(CenteringStatistics stats)
    {
        try
        {
            Validate(stats);
            stats.PruneOldEvents();
            var json = JsonSerializer.Serialize(stats, _jsonOptions);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaximumBytes)
                throw new JsonException("Statistics exceed the storage limit.");
            AtomicJsonFile.Write(_statsPath, json, _preserveBackup);
            _preserveBackup = false;
            _lastError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            _lastError = ex.Message;
            _logger?.LogError(ex, "Statistics were not saved");
            throw;
        }
    }

    private static void Validate(CenteringStatistics stats)
    {
        if (stats.TotalCenteringAttempts < 0 || stats.SuccessfulCenterings < 0 || stats.FailedCenterings < 0 ||
            stats.AutoCenteredWindows < 0 || stats.ManualCenteredWindows < 0 || stats.SkippedDueToExclusions < 0 ||
            (long)stats.SuccessfulCenterings + stats.FailedCenterings > stats.TotalCenteringAttempts ||
            (long)stats.ManualCenteredWindows + stats.AutoCenteredWindows > stats.SuccessfulCenterings ||
            stats.AverageResponseTime < TimeSpan.Zero || stats.ApplicationCounts == null ||
            stats.ApplicationCounts.Any(item => item.Value < 0) || stats.CenteringEvents == null ||
            stats.CenteringEvents.Any(item => item == null))
            throw new JsonException("Statistics contain invalid counters or collections.");
    }
}

internal sealed class StatisticsResetPendingException(Guid resetId, Exception cause) :
    IOException("Reset was committed. CenterStage will finish removing old history when the files are available.", cause)
{
    public Guid ResetId { get; } = resetId;
}
