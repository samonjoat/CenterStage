namespace CenterStage.Core.Services;

/// <summary>
/// Service for managing application exclusions from auto-centering.
/// </summary>
public interface IApplicationExclusionService
{
    /// <summary>
    /// Checks if the specified application is excluded.
    /// </summary>
    /// <param name="processName">Process name (e.g., "notepad.exe")</param>
    /// <returns>True if excluded, false otherwise</returns>
    bool IsExcluded(string processName);

    /// <summary>
    /// Checks if the window from the specified process should be excluded.
    /// </summary>
    /// <param name="windowHandle">Handle to the window</param>
    /// <returns>True if excluded, false otherwise</returns>
    bool IsWindowExcluded(IntPtr windowHandle);

    /// <summary>
    /// Sets the complete list of excluded applications.
    /// </summary>
    /// <param name="exclusions">List of process names to exclude</param>
    void SetExclusions(IEnumerable<string>? exclusions);

    /// <summary>
    /// Gets the current list of excluded applications.
    /// </summary>
    /// <returns>List of excluded process names</returns>
    IReadOnlyList<string> GetExclusions();

    /// <summary>
    /// Adds an application to the exclusion list.
    /// </summary>
    /// <param name="processName">Process name to exclude</param>
    void AddExclusion(string processName);

    /// <summary>
    /// Removes an application from the exclusion list.
    /// </summary>
    /// <param name="processName">Process name to remove</param>
    /// <returns>True if removed, false if not found</returns>
    bool RemoveExclusion(string processName);
}