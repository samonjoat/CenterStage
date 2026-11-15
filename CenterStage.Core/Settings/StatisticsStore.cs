using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Settings;

/// <summary>Persists owned snapshots without mutating callers, with replacement and backup recovery.</summary>
public sealed class StatisticsStore
{
    private readonly object _gate = new();
    private readonly ILogger<StatisticsStore>? _logger;
    private readonly string _statsPath;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        MaxDepth = 32
    };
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

    public CenteringStatistics LoadStats()
    {
        lock (_gate)
        {
            foreach (var path in new[] { _statsPath, _statsPath + ".bak" })
            {
                if (!File.Exists(path)) continue;
                try
                {
                    if (new FileInfo(path).Length > 32 * 1024 * 1024)
                        throw new JsonException("Statistics file exceeds 32 MiB.");
                    var stats = JsonSerializer.Deserialize<CenteringStatistics>(File.ReadAllText(path), _jsonOptions)
                        ?? throw new JsonException("Statistics cannot be null.");
                    Validate(stats);
                    stats.PruneOldEvents();
                    _preserveBackup = path != _statsPath;
                    return stats;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
                {
                    _lastError = ex.Message;
                    _logger?.LogWarning(ex, "Could not read statistics at {Path}", path);
                }
            }
            return new CenteringStatistics();
        }
    }

    public void SaveStats(CenteringStatistics stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        lock (_gate)
        {
            try
            {
                Validate(stats);
                var snapshot = stats.Clone();
                snapshot.PruneOldEvents();
                AtomicJsonFile.Write(_statsPath, JsonSerializer.Serialize(snapshot, _jsonOptions), _preserveBackup);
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
    }

    private static void Validate(CenteringStatistics stats)
    {
        if (stats.TotalCenteringAttempts < 0 || stats.SuccessfulCenterings < 0 || stats.FailedCenterings < 0 ||
            stats.AutoCenteredWindows < 0 || stats.ManualCenteredWindows < 0 || stats.SkippedDueToExclusions < 0 ||
            stats.AverageResponseTime < TimeSpan.Zero || stats.ApplicationCounts == null ||
            stats.ApplicationCounts.Any(item => item.Value < 0) || stats.CenteringEvents == null ||
            stats.CenteringEvents.Any(item => item == null))
            throw new JsonException("Statistics contain invalid counters or collections.");
    }
}
