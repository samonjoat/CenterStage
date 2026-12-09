using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using CenterStage.Core;
using CenterStage.Core.DependencyInjection;
using CenterStage.Core.Settings;
using CenterStage.Core.Services;
using CenterStage.WPF.Services;
using CenterStage.WPF.Helpers;
using Microsoft.Extensions.Logging;
using System;
using System.Runtime.InteropServices;

namespace CenterStage.WPF
{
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
                if (settings.LogLevel != CenterStage.Core.Settings.ConsoleLogLevel.Off)
                {
                    AllocConsole();
                }

                // Map ConsoleLogLevel to Microsoft.Extensions.Logging.LogLevel
                var logLevel = settings.LogLevel switch
                {
                    CenterStage.Core.Settings.ConsoleLogLevel.Off => Microsoft.Extensions.Logging.LogLevel.None,
                    CenterStage.Core.Settings.ConsoleLogLevel.Standard => Microsoft.Extensions.Logging.LogLevel.Information,
                    CenterStage.Core.Settings.ConsoleLogLevel.Detailed => Microsoft.Extensions.Logging.LogLevel.Debug,
                    CenterStage.Core.Settings.ConsoleLogLevel.Verbose => Microsoft.Extensions.Logging.LogLevel.Trace,
                    _ => Microsoft.Extensions.Logging.LogLevel.Information
                };

                var services = new ServiceCollection();
                services.AddLogging(builder =>
                {
                    builder.AddConsole()
                           .AddFilter("Microsoft", Microsoft.Extensions.Logging.LogLevel.Warning)  // Suppress noisy Microsoft logs
                           .AddFilter<Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider>(null, logLevel)  // Console respects user setting
                           .SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Trace);  // Global minimum allows Trace for file logger
                });
                services.AddCenterStageServices();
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
                    System.Windows.MessageBox.Show("Failed to start CenterStage. The application will exit.",
                        "CenterStage Error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                    Shutdown(1);
                    return;
                }

                var settingsService = ServiceProvider.GetRequiredService<ISettingsService>();
                (ServiceProvider.GetService<ICenteringService>() as CenteringService)?.ObserveSharedStatistics();
                (settingsService as SettingsService)?.ObserveSharedSettings();
                _systemTrayManager = new SystemTrayManager(settingsService, ServiceProvider, _themeService);
                _systemTrayManager.Initialize();

                Activation?.Listen(Dispatcher, () => _systemTrayManager.ShowSettingsWindow(navigateToGeneral: true));
                if (!Program.IsBackgroundLaunch(e.Args))
                {
                    _systemTrayManager.ShowSettingsWindow(navigateToGeneral: true);
                }

            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Critical error starting CenterStage: {ex.Message}",
                    "CenterStage Fatal Error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (StatisticsReset.Drain() is string resetError)
                System.Windows.MessageBox.Show(resetError, "Statistics reset", MessageBoxButton.OK, MessageBoxImage.Warning);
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
}
