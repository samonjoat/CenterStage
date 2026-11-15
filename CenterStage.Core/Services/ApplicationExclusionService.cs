using CenterStage.Core.Native;
using CenterStage.Core.Settings;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Services;

/// <summary>User exclusions only. Immutable shell eligibility belongs to WindowDetectionService.</summary>
public sealed class ApplicationExclusionService : IApplicationExclusionService
{
    private readonly object _gate = new();
    private readonly HashSet<string> _exclusions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<ApplicationExclusionService>? _logger;
    public ApplicationExclusionService(ILogger<ApplicationExclusionService>? logger = null) => _logger = logger;

    public bool IsExcluded(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        lock (_gate) return _exclusions.Contains(ApplicationName.Normalize(processName));
    }

    public bool IsWindowExcluded(IntPtr windowHandle) => IsExcluded(NativeMethods.GetProcessName(windowHandle));

    public void SetExclusions(IEnumerable<string>? exclusions)
    {
        var names = (exclusions ?? Array.Empty<string>()).Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(ApplicationName.Normalize).ToArray();
        int count;
        lock (_gate) { _exclusions.Clear(); _exclusions.UnionWith(names); count = _exclusions.Count; }
        _logger?.LogDebug("Exclusions updated: {Count} applications", count);
    }

    public IReadOnlyList<string> GetExclusions() { lock (_gate) return _exclusions.ToArray(); }
    public void AddExclusion(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return;
        lock (_gate) _exclusions.Add(ApplicationName.Normalize(processName));
    }
    public bool RemoveExclusion(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        lock (_gate) return _exclusions.Remove(ApplicationName.Normalize(processName));
    }
}
