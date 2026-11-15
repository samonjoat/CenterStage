namespace CenterStage.Core.Models;

/// <summary>
/// LRU (Least Recently Used) collection for placement entries.
/// Maintains a fixed-size list with automatic eviction and tolerance-based matching.
/// </summary>
public class PlacementLru
{
    private readonly List<PlacementEntry> _entries;
    private readonly int _maxSize;
    private readonly object _lock = new();

    public PlacementLru(int maxSize = 5)
    {
        _maxSize = maxSize > 0 ? maxSize : 5;
        _entries = new List<PlacementEntry>(_maxSize);
    }

    /// <summary>
    /// Adds a placement entry, merging with existing if overlap is significant.
    /// </summary>
    public void Add(PlacementEntry entry)
    {
        lock (_lock)
        {
            // Check if this placement is very similar to an existing one (80% overlap)
            var similar = _entries.FirstOrDefault(e =>
                e.MonitorId == entry.MonitorId &&
                CalculateOverlap(e.Rect, entry.Rect) > 0.8);

            if (similar != null)
            {
                // Update timestamp instead of adding duplicate
                similar.Timestamp = entry.Timestamp;
                similar.Hwnd = entry.Hwnd;
                return;
            }

            // Add new entry
            _entries.Add(entry);

            // Evict oldest if we exceeded max size
            if (_entries.Count > _maxSize)
            {
                var oldest = _entries.OrderBy(e => e.Timestamp).First();
                _entries.Remove(oldest);
            }
        }
    }

    /// <summary>
    /// Checks if a candidate rect matches any stored placement within tolerance.
    /// </summary>
    public bool Contains(NormalizedRect candidate, int tolerancePx, double tolerancePct, int monitorWidth, int monitorHeight)
    {
        lock (_lock)
        {
            return _entries.Any(e => Matches(e.Rect, candidate, tolerancePx, tolerancePct, monitorWidth, monitorHeight));
        }
    }

    /// <summary>
    /// Checks if a candidate rect matches any stored placement (with monitor ID).
    /// </summary>
    public bool Contains(string monitorId, NormalizedRect candidate, int tolerancePx, double tolerancePct, int monitorWidth, int monitorHeight)
    {
        lock (_lock)
        {
            return _entries.Any(e =>
                e.MonitorId == monitorId &&
                Matches(e.Rect, candidate, tolerancePx, tolerancePct, monitorWidth, monitorHeight));
        }
    }

    /// <summary>
    /// Gets all stored placements.
    /// </summary>
    public PlacementEntry[] GetAll()
    {
        lock (_lock)
        {
            return _entries.ToArray();
        }
    }

    /// <summary>
    /// Removes placements older than the specified age.
    /// </summary>
    public int RemoveOlderThan(TimeSpan maxAge)
    {
        lock (_lock)
        {
            var cutoff = DateTime.UtcNow - maxAge;
            var removed = _entries.RemoveAll(e => e.Timestamp < cutoff);
            return removed;
        }
    }

    /// <summary>
    /// Calculates overlap percentage between two normalized rectangles.
    /// </summary>
    private static double CalculateOverlap(NormalizedRect a, NormalizedRect b)
    {
        double left = Math.Max(a.Left, b.Left);
        double top = Math.Max(a.Top, b.Top);
        double right = Math.Min(a.Left + a.Width, b.Left + b.Width);
        double bottom = Math.Min(a.Top + a.Height, b.Top + b.Height);

        if (right <= left || bottom <= top)
            return 0.0; // No overlap

        double overlapArea = (right - left) * (bottom - top);
        double areaA = a.Width * a.Height;
        double areaB = b.Width * b.Height;
        double smallerArea = Math.Min(areaA, areaB);

        return smallerArea > 0 ? overlapArea / smallerArea : 0.0;
    }

    /// <summary>
    /// Checks if two normalized rects match within tolerance.
    /// </summary>
    private static bool Matches(NormalizedRect stored, NormalizedRect candidate, int tolerancePx, double tolerancePct, int monitorWidth, int monitorHeight)
    {
        // Convert tolerance pixels to percentages
        double toleranceWidthPct = (double)tolerancePx / monitorWidth;
        double toleranceHeightPct = (double)tolerancePx / monitorHeight;

        // Check position tolerance
        if (Math.Abs(stored.Left - candidate.Left) > toleranceWidthPct) return false;
        if (Math.Abs(stored.Top - candidate.Top) > toleranceHeightPct) return false;

        // Check size tolerance (allow percentage drift)
        double widthDiff = Math.Abs(stored.Width - candidate.Width);
        double heightDiff = Math.Abs(stored.Height - candidate.Height);

        if (widthDiff > tolerancePct) return false;
        if (heightDiff > tolerancePct) return false;

        return true;
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }
}
