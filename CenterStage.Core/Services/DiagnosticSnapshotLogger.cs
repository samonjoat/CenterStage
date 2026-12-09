using System.Reflection;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Native;
using CenterStage.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Services;

/// <summary>
/// Writes a bounded, title-free runtime environment, settings, monitor, and visible-window
/// metadata snapshot when a diagnostic file-logging session is enabled.
/// </summary>
public static class DiagnosticSnapshotLogger
{
    private const int MaxVisibleWindowEntries = 60;

    public static void LogSessionSnapshot(IServiceProvider? services)
    {
        if (services == null) return;
        var logger = services.GetService<ILoggerFactory>()?.CreateLogger("CenterStage.Diagnostics.Snapshot");
        if (logger == null || !logger.IsEnabled(LogLevel.Information)) return;

        try
        {
            LogEnvironment(logger, services.GetService<IMonitorService>());
            LogSettings(logger, services.GetService<ISettingsService>());
            LogRuntimeStatus(logger, services.GetService<IWindowMonitor>(), services.GetService<ICenteringService>());
            LogVisibleWindows(logger, services.GetService<IWindowStateService>(),
                services.GetService<IWindowBoundsService>(), services.GetService<IWindowDetectionService>());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Diagnostic session snapshot stopped early");
        }
    }

    private static void LogEnvironment(ILogger logger, IMonitorService? monitorService)
    {
        var assembly = typeof(CenterStageApplication).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString() ?? "unknown";
        var virtualBounds = monitorService?.GetVirtualScreenBounds() ?? default;
        logger.LogInformation(
            "Diagnostic session snapshot: version={Version}, pid={Pid}, os={Os}, x64={Is64Bit}, virtualDesktop=({VX},{VY} {VW}x{VH})",
            version, Environment.ProcessId, Environment.OSVersion.VersionString, Environment.Is64BitProcess,
            virtualBounds.X, virtualBounds.Y, virtualBounds.Width, virtualBounds.Height);

        if (monitorService == null) return;
        var index = 0;
        foreach (var monitor in monitorService.GetAllMonitors())
        {
            index++;
            logger.LogInformation(
                "Display {Index}: primary={Primary}, device={Device}, bounds=({BX},{BY} {BW}x{BH}), workArea=({WX},{WY} {WW}x{WH}), dpiScale={Dpi:0.##}",
                index, monitor.IsPrimary, string.IsNullOrEmpty(monitor.DeviceName) ? "unknown" : monitor.DeviceName,
                monitor.Bounds.X, monitor.Bounds.Y, monitor.Bounds.Width, monitor.Bounds.Height,
                monitor.WorkArea.X, monitor.WorkArea.Y, monitor.WorkArea.Width, monitor.WorkArea.Height,
                monitor.DpiScaling);
        }
    }

    private static void LogSettings(ILogger logger, ISettingsService? settingsService)
    {
        if (settingsService == null) return;
        var settings = settingsService.LoadSettings();
        var exclusions = settings.ExcludedApplications.Count == 0
            ? "none"
            : string.Join(", ", settings.ExcludedApplications.Take(25));
        logger.LogInformation(
            "Active settings: enabled={Enabled}, autoCenter={AutoCenter}, sensitivity={Sensitivity}, shortcut={Key}x{Count} ({TimeoutMs}ms), " +
            "allowManualExcluded={ManualExcluded}, notifications={Notifications}, minimizeToTray={Tray}, startWithWindows={Startup}, consoleLog={ConsoleLog}, " +
            "watchMs={WatchMs}, pollMs={InitPoll}..{MaxPoll}, exclusions({ExCount})=[{Exclusions}]",
            settings.IsEnabled, settings.AutoCenterNewWindows, settings.AutoCenterSensitivity,
            settings.Hotkey, settings.HotkeyPressCount, (long)settings.HotkeyTimeout.TotalMilliseconds,
            settings.AllowManualCenteringOfExcludedApps, settings.ShowNotifications, settings.MinimizeToTray,
            settings.StartWithWindows, settings.LogLevel, settings.PatientDetectionMaxWatchMs,
            settings.PatientDetectionInitialPollMs, settings.PatientDetectionMaxPollMs,
            settings.ExcludedApplications.Count, exclusions);

        foreach (var rule in settings.PerAppRules.Take(25))
        {
            logger.LogDebug(
                "Per-app rule: process={Process}, enabled={Enabled}, minSize={MinW}x{MinH}, cooldownMs={Cooldown}, allowDialogs={AllowDialogs}",
                rule.ProcessName, rule.IsEnabled, rule.MinWidth, rule.MinHeight, rule.CooldownMsAfterCreate, rule.AllowDialogs);
        }
    }

    private static void LogRuntimeStatus(ILogger logger, IWindowMonitor? monitor, ICenteringService? centering)
    {
        if (monitor != null)
        {
            logger.LogInformation("Window monitor status: isMonitoring={IsMonitoring}, detectionError={Error}",
                monitor.IsMonitoring, monitor.DetectionError ?? "none");
        }
        if (centering != null)
        {
            var stats = centering.GetStats();
            logger.LogInformation(
                "Statistics summary: total={Total}, ok={Ok}, failed={Failed}, auto={Auto}, manual={Manual}, skippedExcluded={Excluded}, avgMs={AvgMs:0.#}, uptimeSec={UptimeSec:0}, persistenceError={Error}",
                stats.TotalCenteringAttempts, stats.SuccessfulCenterings, stats.FailedCenterings,
                stats.AutoCenteredWindows, stats.ManualCenteredWindows, stats.SkippedDueToExclusions,
                stats.AverageResponseTime.TotalMilliseconds, stats.Uptime.TotalSeconds,
                stats.PersistenceError ?? "none");
        }
    }

    private static void LogVisibleWindows(ILogger logger, IWindowStateService? stateService,
        IWindowBoundsService? boundsService, IWindowDetectionService? detectionService)
    {
        if (!logger.IsEnabled(LogLevel.Debug) || stateService == null || boundsService == null) return;

        var logged = 0;
        var totalVisible = 0;
        var ownPid = (uint)Environment.ProcessId;
        var detection = detectionService as WindowDetectionService;

        NativeMethods.EnumWindows((window, _) =>
        {
            if (!NativeMethods.IsWindowVisible(window)) return true;
            var tid = NativeMethods.GetWindowThreadProcessId(window, out var pid);
            if (pid == 0 || pid == ownPid) return true;

            var processName = NativeMethods.GetProcessName(window);
            if (string.IsNullOrEmpty(processName)) return true;

            var facts = detection?.ReadDiagnosticFacts(window, processName);
            if (facts != null && (facts.Cloaked == true || facts.Child)) return true;

            var frame = boundsService.GetWindowFrameBounds(window);
            if (frame == null || frame.Value.OuterBounds.Width <= 1 || frame.Value.OuterBounds.Height <= 1) return true;

            totalVisible++;
            if (logged >= MaxVisibleWindowEntries) return true;

            var state = stateService.GetWindowState(window);
            var autoEligibility = stateService.EvaluateWindow(window, isManual: false);
            var outer = frame.Value.OuterBounds;
            var visible = frame.Value.VisibleBounds;
            var factText = facts?.FormatDiagnosticSummary() ?? "facts=unavailable";
            logger.LogDebug(
                "Visible window: process={Process} hwnd=0x{Handle:X} pid={Pid} tid={Tid} state={State} autoEligibility={Eligibility} {Facts} outer=({OX},{OY} {OW}x{OH}) visible=({VX},{VY} {VW}x{VH})",
                processName.ToLowerInvariant(), window.ToInt64(), pid, tid, state, autoEligibility, factText,
                outer.X, outer.Y, outer.Width, outer.Height, visible.X, visible.Y, visible.Width, visible.Height);
            logged++;
            return true;
        }, IntPtr.Zero);

        logger.LogDebug("Visible top-level window snapshot complete: logged={Logged}, totalMatching={Total}", logged, totalVisible);
    }
}
