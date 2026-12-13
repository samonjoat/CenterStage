using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using CenterStage.Core.Settings;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Native;

namespace CenterStage.Core.Services;

/// <summary>
/// Provides window state detection and filtering for centering operations.
/// </summary>
public class WindowStateService : IWindowStateService
{
    private readonly ILogger<WindowStateService>? _logger;
    private readonly IMonitorService _monitorService;
    private readonly WindowDetectionService _windowDetectionService;
    private readonly ApplicationExclusionService _applicationExclusionService;
    private readonly ISettingsService _settingsService;
    private readonly IWindowBoundsService _boundsService;

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    public WindowStateService(
        WindowDetectionService windowDetectionService,
        ApplicationExclusionService applicationExclusionService,
        ISettingsService settingsService,
        IMonitorService? monitorService = null,
        ILogger<WindowStateService>? logger = null,
        IWindowBoundsService? boundsService = null)
    {
        _windowDetectionService = windowDetectionService ?? throw new ArgumentNullException(nameof(windowDetectionService));
        _applicationExclusionService = applicationExclusionService ?? throw new ArgumentNullException(nameof(applicationExclusionService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _monitorService = monitorService ?? new MonitorService(null);
        _logger = logger;
        _boundsService = boundsService ?? new WindowBoundsService();
    }

    public WindowState GetWindowState(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero || !NativeMethods.IsWindow(windowHandle))
        {
            _logger?.LogDebug("Invalid window handle: {Handle}", windowHandle);
            return WindowState.Invalid;
        }

        try
        {
            if (IsIconic(windowHandle)) return WindowState.Minimized;
            if (IsZoomed(windowHandle)) return WindowState.Maximized;
            return IsFullscreen(windowHandle) ? WindowState.Fullscreen : WindowState.Normal;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error getting window state for {Handle}", windowHandle);
            return WindowState.Invalid;
        }
    }

    public bool CanCenterWindow(IntPtr windowHandle, bool isManual = false)
        => EvaluateWindow(windowHandle, isManual) == CenteringEligibility.Allowed;

    public CenteringEligibility EvaluateWindow(IntPtr windowHandle, bool isManual = false)
    {
        if (GetWindowState(windowHandle) != WindowState.Normal) return CenteringEligibility.Ineligible;

        return EvaluateNormalWindow(windowHandle, isManual, NativeMethods.GetProcessName(windowHandle), null);
    }

    internal CenteringEligibility EvaluateNormalWindow(IntPtr windowHandle, bool isManual, string processName, Rectangle? observedBounds)
    {
        if (string.IsNullOrEmpty(processName)) return CenteringEligibility.Ineligible;
        var settings = _settingsService.LoadSettings();
        var rule = settings.FindRule(processName);
        var allowDialogs = isManual || rule?.AllowDialogs != false;
        if (!_windowDetectionService.IsEligibleWindow(windowHandle, allowDialogs, processName))
            return CenteringEligibility.Ineligible;

        var options = WindowWatchOptions.FromSettings(settings, processName);
        var excluded = !options.Enabled || _applicationExclusionService.IsExcluded(processName);
        if (excluded && !(isManual && settings.AllowManualCenteringOfExcludedApps)) return CenteringEligibility.Excluded;
        if (isManual) return CenteringEligibility.Allowed;
        var bounds = observedBounds ?? _boundsService.GetWindowBounds(windowHandle);
        return bounds.Width >= options.MinWidth && bounds.Height >= options.MinHeight
            ? CenteringEligibility.Allowed : CenteringEligibility.Ineligible;
    }

    internal string DescribeDiagnosticMetadata(IntPtr windowHandle, bool isManual, string? observedProcess = null)
    {
        var state = GetWindowState(windowHandle);
        var processName = string.IsNullOrEmpty(observedProcess) ? NativeMethods.GetProcessName(windowHandle) : observedProcess;
        var settings = _settingsService.LoadSettings();
        var rule = settings.FindRule(processName);
        var allowDialogs = isManual || rule?.AllowDialogs != false;
        var facts = _windowDetectionService.ReadDiagnosticFacts(windowHandle, processName);
        var detectionReason = facts != null
            ? WindowDetectionService.ClassifyEligibility(facts, allowDialogs)
            : "Unknown";
        var options = WindowWatchOptions.FromSettings(settings, processName);
        var excluded = !options.Enabled || _applicationExclusionService.IsExcluded(processName);
        var bounds = _boundsService.GetWindowBounds(windowHandle);
        var reason = state != WindowState.Normal
            ? $"State={state}"
            : string.IsNullOrEmpty(processName)
                ? "EmptyProcessName"
                : detectionReason != "Eligible"
                    ? detectionReason
                    : excluded && !(isManual && settings.AllowManualCenteringOfExcludedApps)
                        ? "Excluded"
                        : !isManual && (bounds.Width < options.MinWidth || bounds.Height < options.MinHeight)
                            ? $"BelowMinSize({bounds.Width}x{bounds.Height}<{options.MinWidth}x{options.MinHeight})"
                            : "Allowed";
        var factText = facts?.FormatDiagnosticSummary() ?? "facts=unavailable";
        return $"state={state} reason={reason} {factText} visibleSize={bounds.Width}x{bounds.Height}";
    }

    public bool IsFullscreen(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero || !NativeMethods.IsWindow(windowHandle)) return false;

        try
        {
            var windowBounds = NativeMethods.GetOuterBounds(windowHandle);
            var monitor = windowBounds.HasValue ? _monitorService.GetMonitorFromWindow(windowHandle) : null;
            if (monitor == null) return false;
            if (MatchesFullscreenBounds(windowBounds!.Value, monitor.Bounds)) return true;

            // Capture overlays can span the combined desktop rather than any single monitor.
            // Require matching edges, not mere intersection/coverage: ordinary oversized
            // windows must keep their existing centering behavior.
            var desktop = _monitorService.GetVirtualScreenBounds();
            return desktop.Width > 0 && desktop.Height > 0 && MatchesFullscreenBounds(windowBounds.Value, desktop);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error checking fullscreen state for {Handle}", windowHandle);
            return false;
        }
    }

    private static bool MatchesFullscreenBounds(Rectangle window, Rectangle screen)
    {
        const int tolerance = 10; // Preserve the existing physical-pixel rounding allowance.
        return Math.Abs((long)window.Left - screen.Left) <= tolerance &&
               Math.Abs((long)window.Top - screen.Top) <= tolerance &&
               Math.Abs((long)window.Right - screen.Right) <= tolerance &&
               Math.Abs((long)window.Bottom - screen.Bottom) <= tolerance;
    }
}
