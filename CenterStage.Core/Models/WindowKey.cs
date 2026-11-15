namespace CenterStage.Core.Models;

/// <summary>
/// Composite key for identifying window placements by process and class.
/// More stable than HWND alone (survives handle reuse).
/// </summary>
public readonly struct WindowKey : IEquatable<WindowKey>
{
    /// <summary>
    /// Process ID owning the window.
    /// </summary>
    public uint Pid { get; init; }

    /// <summary>
    /// Window class name (e.g., "Chrome_WidgetWin_1", "ApplicationFrameWindow").
    /// </summary>
    public string ClassName { get; init; }

    public WindowKey(uint pid, string className)
    {
        Pid = pid;
        ClassName = className ?? string.Empty;
    }

    public bool Equals(WindowKey other)
    {
        return Pid == other.Pid &&
               string.Equals(ClassName, other.ClassName, StringComparison.OrdinalIgnoreCase);
    }

    public override bool Equals(object? obj)
    {
        return obj is WindowKey key && Equals(key);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Pid, ClassName.ToLowerInvariant());
    }

    public override string ToString()
    {
        return $"PID={Pid} Class={ClassName}";
    }

    public static bool operator ==(WindowKey left, WindowKey right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(WindowKey left, WindowKey right)
    {
        return !left.Equals(right);
    }
}
