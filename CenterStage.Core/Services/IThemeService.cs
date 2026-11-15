using CenterStage.Core.Settings;

namespace CenterStage.Core.Services;

/// <summary>
/// Manages application theme state and synchronizes with Windows theme preferences.
/// </summary>
public interface IThemeService
{
    /// <summary>
    /// Gets the committed theme preference (Light, Dark, or System).
    /// </summary>
    ThemeMode CurrentMode { get; }

    /// <summary>
    /// Gets whether the effective theme is dark.
    /// </summary>
    bool IsDarkMode { get; }

    /// <summary>
    /// Raised when the committed preference or effective appearance changes. Handlers read the latest state.
    /// </summary>
    event EventHandler? ThemeChanged;

    /// <summary>
    /// Applies a theme preference and persists it to settings.
    /// </summary>
    /// <param name="mode">Theme mode to apply.</param>
    void ApplyTheme(ThemeMode mode);

    /// <summary>
    /// Forces a refresh of system theme state (used when Windows theme changes).
    /// </summary>
    void UpdateFromSystemTheme();
}
