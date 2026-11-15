using System.Drawing;
using System.Windows.Forms;
using System.Windows;
using System.IO;
using CenterStage.Core;
using CenterStage.Core.Settings;
using CenterStage.Core.Services;
using CenterStage.Core.Monitoring;
using CenterStage.WPF.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CenterStage.WPF;

/// <summary>
/// Manages system tray integration for CenterStage.
/// </summary>
public class SystemTrayManager : IDisposable
{
    private readonly CenterStageApplication _app;
    private readonly ISettingsService _settingsService;
    private readonly IServiceProvider _serviceProvider;
    private readonly IDebugFileLogger _debugFileLogger;
    private readonly IThemeService _themeService;
    private NotifyIcon? _notifyIcon;
    private Icon? _trayIcon;
    private NotificationService? _notifications;
    private ContextMenuStrip? _contextMenu;
    private ToolStripMenuItem? _debugLoggingItem;
    private bool _disposed = false;
    private bool? _enabledState;

    public bool IsVisible => _notifyIcon?.Visible == true;

    public SystemTrayManager(CenterStageApplication app, ISettingsService settingsService, IServiceProvider serviceProvider, IThemeService? themeService = null)
    {
        _app = app ?? throw new ArgumentNullException(nameof(app));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _debugFileLogger = _serviceProvider.GetRequiredService<IDebugFileLogger>();
        _themeService = themeService ?? _serviceProvider.GetRequiredService<IThemeService>();
    }

    public void Initialize()
    {
        if (_notifyIcon != null)
            return;

        try
        {
            // Create context menu
            _contextMenu = new ContextMenuStrip();

            var enabledItem = new ToolStripMenuItem("Enabled")
            {
                Checked = _settingsService.LoadSettings().IsEnabled,
                CheckOnClick = true
            };
            enabledItem.Click += EnabledItem_Click;
            
            var settingsItem = new ToolStripMenuItem("Open Settings");
            settingsItem.Click += SettingsItem_Click;

            _debugLoggingItem = new ToolStripMenuItem("File logging")
            {
                Checked = _debugFileLogger.IsEnabled,
                CheckOnClick = true,
                ToolTipText = "Save all diagnostic logs to a timestamped file in %APPDATA%\\CenterStage\\. Toggle works immediately without restart."
            };
            _debugLoggingItem.Click += DebugLoggingItem_Click;
            
            var separator = new ToolStripSeparator();
            
            var exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += ExitItem_Click;

            _contextMenu.Items.AddRange(new ToolStripItem[]
            {
                enabledItem,
                new ToolStripSeparator(),
                settingsItem,
                _debugLoggingItem,
                separator,
                exitItem
            });

            _contextMenu.Opening += (_, _) =>
            {
                ApplyThemeToContextMenu(_themeService.IsDarkMode);
                if (_debugLoggingItem != null) _debugLoggingItem.Checked = _debugFileLogger.IsEnabled;
                if (_contextMenu.Items[0] is ToolStripMenuItem enabled) enabled.Checked = _settingsService.LoadSettings().IsEnabled;
            };
            ApplyThemeToContextMenu(_themeService.IsDarkMode);

            // Create notify icon
            try
            {
                _notifyIcon = new NotifyIcon
                {
                    Text = "CenterStage - Press Shift+Shift+Shift to center windows",
                    ContextMenuStrip = _contextMenu,
                    Visible = true
                };
            }
            catch (Exception ex)
            {
                // Log the specific exception details
                System.Windows.Forms.MessageBox.Show($"Error creating NotifyIcon: {ex.Message}\n\nStack Trace:\n{ex.StackTrace}", "NotifyIcon Error", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
                throw;
            }

            // Set icon (you would typically load from resources)
                        _notifyIcon.DoubleClick += NotifyIcon_DoubleClick;

            // Connect notification service to this NotifyIcon
            _notifications = _serviceProvider.GetService<INotificationService>() as NotificationService;
            _notifications?.SetNotifyIcon(_notifyIcon);

            // Set initial icon based on current enabled state
            UpdateEnabledState(_settingsService.LoadSettings().IsEnabled);

            _themeService.ThemeChanged += OnAppThemeChanged;
            SystemParameters.StaticPropertyChanged += OnSystemAppearanceChanged;
            _settingsService.OnSettingsChanged += SettingsChanged;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Failed to initialize system tray", ex);
        }
    }

    public void Show()
    {
        if (_notifyIcon != null)
            _notifyIcon.Visible = true;
    }

    public void Hide()
    {
        if (_notifyIcon != null)
            _notifyIcon.Visible = false;
    }

    public void UpdateEnabledState(bool isEnabled)
    {
        if (_contextMenu?.Items[0] is ToolStripMenuItem enabledItem)
        {
            enabledItem.Checked = isEnabled;
        }

        if (_notifyIcon != null)
        {
            var current = _settingsService.LoadSettings();
            _notifyIcon.Text = isEnabled
                ? $"CenterStage - Press {current.Hotkey} {current.HotkeyPressCount} times to center windows"
                : "CenterStage - Disabled";

            if (_enabledState == isEnabled && _notifyIcon.Icon != null) return;
            Icon next;
            try
            {
                next = TrayIconFactory.Load(isEnabled ? "Resources/app-icon-active.ico" : "Resources/app-icon-inactive.ico");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load tray icon: {ex.Message}");
                next = TrayIconFactory.Fallback(isEnabled);
            }
            try { _notifyIcon.Icon = next; }
            catch { next.Dispose(); throw; }
            var previous = _trayIcon;
            _trayIcon = next;
            previous?.Dispose();
            _enabledState = isEnabled;
        }
    }

    private MainWindow? _settingsWindow;

    public void ShowSettingsWindow(bool navigateToGeneral = false)
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new MainWindow(
                _serviceProvider.GetRequiredService<ISettingsService>(),
                _serviceProvider.GetRequiredService<IThemeService>(),
                _serviceProvider.GetRequiredService<IWindowMonitor>());
            _settingsWindow.Closed += (s, args) => _settingsWindow = null;
        }

        if (_settingsWindow.WindowState == System.Windows.WindowState.Minimized)
        {
            _settingsWindow.WindowState = System.Windows.WindowState.Normal;
        }

        _settingsWindow.Show();
        _settingsWindow.Activate();

        if (navigateToGeneral)
        {
            _settingsWindow.NavigateToGeneralSettings();
        }
    }

    private void EnabledItem_Click(object? sender, EventArgs e)
    {
        if (sender is ToolStripMenuItem item)
        {
            try { _settingsService.UpdateSettings(settings => settings.IsEnabled = item.Checked); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                System.Windows.Forms.MessageBox.Show($"Enabled state was not saved: {ex.Message}", "Settings",
                    System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
            }
            UpdateEnabledState(_settingsService.LoadSettings().IsEnabled);
        }
    }

    private void SettingsItem_Click(object? sender, EventArgs e)
    {
        ShowSettingsWindow(navigateToGeneral: true);
    }

    private void DebugLoggingItem_Click(object? sender, EventArgs e)
    {
        if (sender is not ToolStripMenuItem item) return;
        try
        {
            if (item.Checked)
            {
                if (_debugFileLogger.EnableDebugLogging() == null)
                    throw new IOException(_debugFileLogger.LastError ?? "File logging could not be enabled.");
            }
            else _debugFileLogger.DisableDebugLogging();
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show(ex.Message, "File logging", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { item.Checked = _debugFileLogger.IsEnabled; }
    }

    private void ExitItem_Click(object? sender, EventArgs e)
    {
        System.Windows.Application.Current.Shutdown();
    }

    private void NotifyIcon_DoubleClick(object? sender, EventArgs e)
    {
        // Double-click opens MainWindow and navigates to General Settings
        ShowSettingsWindow(navigateToGeneral: true);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _themeService.ThemeChanged -= OnAppThemeChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemAppearanceChanged;
        _settingsService.OnSettingsChanged -= SettingsChanged;
        _notifications?.SetNotifyIcon(null);
        _notifications = null;
        try { _notifyIcon?.Dispose(); }
        finally
        {
            _notifyIcon = null;
            try { _trayIcon?.Dispose(); }
            finally { _trayIcon = null; _contextMenu?.Dispose(); _contextMenu = null; }
        }
        GC.SuppressFinalize(this);
    }

    private void OnAppThemeChanged(object? sender, EventArgs e)
    {
        if (_contextMenu == null || _contextMenu.IsDisposed)
        {
            return;
        }

        try
        {
            _contextMenu.BeginInvoke(new Action(() =>
            {
                if (_contextMenu == null || _contextMenu.IsDisposed)
                    return;

                ApplyThemeToContextMenu(_themeService.IsDarkMode);
            }));
        }
        catch (InvalidOperationException)
        {
            // Context menu handle may not be created or has been disposed. Ignore.
        }
    }

    private void SettingsChanged(AppSettings _)
    {
        if (_disposed) return;
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null) return;
        void Refresh()
        {
            if (!_disposed) UpdateEnabledState(_settingsService.LoadSettings().IsEnabled);
        }
        if (dispatcher.CheckAccess()) Refresh();
        else dispatcher.BeginInvoke(new Action(Refresh));
    }

    private void ApplyThemeToContextMenu(bool isDarkMode)
    {
        if (_contextMenu != null) ApplyContextMenuTheme(_contextMenu, isDarkMode, SystemInformation.HighContrast);
    }

    internal static void ApplyContextMenuTheme(ContextMenuStrip menu, bool isDarkMode, bool highContrast = false)
    {
        var renderer = new TrayMenuRenderer(isDarkMode, highContrast);
        menu.Renderer = renderer;
        menu.BackColor = renderer.BackgroundColor;
        menu.ForeColor = renderer.ForegroundColor;
        foreach (ToolStripItem item in menu.Items)
        {
            item.BackColor = renderer.BackgroundColor;
            item.ForeColor = renderer.ForegroundColor;
        }
        menu.Invalidate();
    }

    private void OnSystemAppearanceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SystemParameters.HighContrast))
            OnAppThemeChanged(sender, EventArgs.Empty);
    }
}
