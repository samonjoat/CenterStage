using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using CenterStage.Core.Services;
using CenterStage.Core.Hooks;
using CenterStage.Core.Hotkeys;
using CenterStage.Core.Settings;
using CenterStage.Core.Monitoring;

namespace CenterStage.Core.DependencyInjection;

/// <summary>
/// Extension methods for configuring CenterStage services in dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds all CenterStage core services to the service collection.
    /// </summary>
    public static IServiceCollection AddCenterStageServices(this IServiceCollection services)
    {
        // Shared conservative eligibility policy.
        services.AddSingleton<IWindowDetectionService, WindowDetectionService>();

        // Core geometry and window services
        services.AddSingleton<IWindowBoundsService, WindowBoundsService>();
        services.AddSingleton<IWindowPlacementService, NativeWindowPlacement>();
        services.AddSingleton<IMonitorService, MonitorService>();
        services.AddSingleton<IWindowStateService, WindowStateService>();

        // Hook and hotkey services
        services.AddSingleton<IKeyboardHook, KeyboardHook>();
        services.AddSingleton<IHotkeyDetector, HotkeyDetector>();

        // Statistics persistence store
        services.AddSingleton<Settings.StatisticsStore>();

        // Main window centering service (depends on StatisticsStore)
        services.AddSingleton<ICenteringService, CenteringService>();

        // Application exclusion service
        services.AddSingleton<IApplicationExclusionService, ApplicationExclusionService>();

        // Settings and startup services
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IStartupManager, StartupManager>();
        services.AddSingleton<IThemeService, ThemeService>();

        // Notification service
        services.AddSingleton<INotificationService, NotificationService>();

        // Debug file logging service
        services.AddSingleton<IDebugFileLogger, DebugFileLogger>();

        // Window lifetime observations and metadata-only native signals.
        services.AddSingleton<IWindowSnapshotSource, NativeWindowSnapshotSource>();
        services.AddSingleton<IWindowLifecycleSignals, NativeWindowLifecycleSignals>();
        services.AddSingleton<IWindowMonitor, WindowMonitor>();

        return services;
    }

    /// <summary>
    /// Adds CenterStage services with custom logging configuration.
    /// </summary>
    public static IServiceCollection AddCenterStageServices(
        this IServiceCollection services, 
        Action<ILoggingBuilder> configureLogging)
    {
        services.AddLogging(configureLogging);
        return services.AddCenterStageServices();
    }

    /// <summary>
    /// Adds minimal services with caller-owned isolated settings, placement, and notifications.
    /// Native geometry services only query windows; no hooks, monitors, stats files or startup actions are installed.
    /// </summary>
    public static IServiceCollection AddCenterStageServicesForTesting(this IServiceCollection services,
        ISettingsService settings, IWindowPlacementService placement, INotificationService notifications)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(notifications);
        services.AddSingleton(settings);
        services.AddSingleton(placement);
        services.AddSingleton(notifications);
        services.TryAddSingleton<IWindowDetectionService, WindowDetectionService>();
        services.TryAddSingleton<IWindowBoundsService, WindowBoundsService>();
        services.TryAddSingleton<IMonitorService, MonitorService>();
        services.TryAddSingleton<IWindowStateService, WindowStateService>();
        services.TryAddSingleton<IApplicationExclusionService, ApplicationExclusionService>();
        services.TryAddSingleton<ICenteringService, CenteringService>();

        return services;
    }
}
