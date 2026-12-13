using System.Runtime.InteropServices;
using System.Windows;
using CenterStage.Core;
using CenterStage.Core.DependencyInjection;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Helpers;
using CenterStage.WPF.Views;
using CenterStage.WPF.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace CenterStage.WPF;
    public partial class App : System.Windows.Application
    {
        [DllImport("kernel32.dll")]
        private static extern bool AllocConsole();

        private CenterStageApplication? _application;
        private SystemTrayManager? _systemTrayManager;
        private IThemeService? _themeService;
        private ThemeResourceCoordinator? _themeCoordinator;
        public IServiceProvider? ServiceProvider { get; protected set; }
        internal StatisticsResetCommand StatisticsReset { get; } = new();
        internal InstanceActivation? Activation { get; set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            try
            {
                // Load settings first to get logging level
                var tempSettingsService = new SettingsService();
                var settings = tempSettingsService.LoadSettings();

                // Allocate console window only if logging is enabled
                if (settings.LogLevel != ConsoleLogLevel.Off) AllocConsole();

                var logLevel = settings.LogLevel switch
                {
                    ConsoleLogLevel.Off => LogLevel.None,
                    ConsoleLogLevel.Standard => LogLevel.Information,
                    ConsoleLogLevel.Detailed => LogLevel.Debug,
                    ConsoleLogLevel.Verbose => LogLevel.Trace,
                    _ => LogLevel.Information
                };

                var services = new ServiceCollection();
                services.AddLogging(builder => builder
                    .AddConsole()
                    .AddFilter("Microsoft", LogLevel.Warning)
                    .AddFilter<ConsoleLoggerProvider>(null, logLevel)
                    .SetMinimumLevel(LogLevel.Trace));
                services.AddCenterStageServices();
                services.AddSingleton(sp => new DesktopNotifications(Dispatcher, sp.GetRequiredService<ISettingsService>()));
                services.AddSingleton<Action<CenteringNotice>>(sp => sp.GetRequiredService<DesktopNotifications>().Post);
                services.AddSingleton<ThemeResourceCoordinator>(sp =>
                {
                    var dispatcher = Current?.Dispatcher
                        ?? throw new InvalidOperationException("Application dispatcher unavailable during startup.");
                    return new ThemeResourceCoordinator(sp.GetRequiredService<IThemeService>(), dispatcher,
                        sp.GetRequiredService<ILogger<ThemeResourceCoordinator>>());
                });

                // Register CenterStageApplication in DI container
                services.AddSingleton<CenterStageApplication>();

                ServiceProvider = services.BuildServiceProvider();

                // Get CenterStageApplication from DI (not new)
                _application = ServiceProvider.GetRequiredService<CenterStageApplication>();

                _themeService = ServiceProvider.GetRequiredService<IThemeService>();
                _themeCoordinator = ServiceProvider.GetRequiredService<ThemeResourceCoordinator>();
                _themeCoordinator.Initialize(this);
                
                if (!_application.Start())
                {
                    AppDialog.Error(null, "CenterStage could not start",
                        "Window centering could not start. Close any other copy of CenterStage and try again.");
                    Shutdown(1);
                    return;
                }

                var settingsService = ServiceProvider.GetRequiredService<ISettingsService>();
                (ServiceProvider.GetService<ICenteringService>() as CenteringService)?.ObserveSharedStatistics();
                (settingsService as SettingsService)?.ObserveSharedSettings();
                _systemTrayManager = new SystemTrayManager(settingsService, ServiceProvider, _themeService);
                _systemTrayManager.Initialize();
                _systemTrayManager.TrackForeground(_application);

                Activation?.Listen(Dispatcher, () => _systemTrayManager.ShowSettingsWindow(navigateToGeneral: true));
                if (!Program.IsBackgroundLaunch(e.Args))
                {
                    _systemTrayManager.ShowSettingsWindow(navigateToGeneral: true);
                }

            }
            catch (Exception ex)
            {
                AppDialog.Error(null, "CenterStage could not start",
                    "Reopen CenterStage to try again. If this keeps happening, check the installation.", ex.GetBaseException().Message);
                Shutdown(1);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (StatisticsReset.Drain() is string resetError)
                AppDialog.Error(null, "Statistics could not be reset", "Reopen CenterStage and try again.", resetError);
            Activation?.Dispose();
            try { _application?.Stop(); }
            finally
            {
                try { _systemTrayManager?.Dispose(); }
                finally
                {
                    try
                    {
                        try { ApplicationIcon.Shutdown(); }
                        finally { (ServiceProvider as IDisposable)?.Dispose(); }
                    }
                    finally
                    {
                        ServiceProvider = null;
                        _application = null;
                        _themeCoordinator = null;
                        _themeService = null;
                        base.OnExit(e);
                    }
                }
            }
        }
    }
