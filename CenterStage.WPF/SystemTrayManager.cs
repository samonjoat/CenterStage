using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Services;
using Microsoft.Extensions.DependencyInjection;
using FormsMessageBox = System.Windows.Forms.MessageBox;
using WpfApplication = System.Windows.Application;

namespace CenterStage.WPF;

/// <summary>Manages system tray integration for CenterStage.</summary>
public class SystemTrayManager : IDisposable
{
    private readonly ISettingsService _settingsService;
    private readonly IServiceProvider _serviceProvider;
    private readonly IDebugFileLogger _debugFileLogger;
    private readonly IThemeService _themeService;
    private NotifyIcon? _notifyIcon;
    private Icon? _trayIcon;
    private NotificationService? _notifications;
    private ContextMenuStrip? _contextMenu;
    private ToolStripMenuItem? _statusItem, _enabledItem, _centerItem;
    private TrayForeground? _foreground;
    private Func<bool>? _center;
    private Font? _headerFont;

    internal void TrackForeground(Core.CenterStageApplication application)
    {
        _foreground = new TrayForeground();
        var detection = _serviceProvider.GetRequiredService<WindowDetectionService>();
        PrepareCenter = () => _foreground.Current() is { } identity && detection.IsEligibleWindow(identity.Handle)
            ? application.PrepareTrayCenter(identity) : null;
    }

    internal Func<Func<bool>?>? PrepareCenter { get; set; }
    private ToolStripMenuItem? _debugLoggingItem;
    private MainWindow? _settingsWindow;
    private bool _disposed;
    private bool? _enabledState;

    internal NotifyIcon? NotificationIcon => _notifyIcon;

    public SystemTrayManager(ISettingsService settingsService, IServiceProvider serviceProvider, IThemeService? themeService = null)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _debugFileLogger = _serviceProvider.GetRequiredService<IDebugFileLogger>();
        _themeService = themeService ?? _serviceProvider.GetRequiredService<IThemeService>();
    }

    public void Initialize()
    {
        if (_notifyIcon != null) return;
        try
        {
            _contextMenu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = false };
            _headerFont = new Font(_contextMenu.Font, System.Drawing.FontStyle.Bold);
            _statusItem = new ToolStripMenuItem { Name = "Status", Enabled = false, Font = _headerFont };
            _enabledItem = new ToolStripMenuItem { Name = "Pause" };
            _enabledItem.Click += EnabledItem_Click;
            _centerItem = new ToolStripMenuItem("Center Active Window") { Name = "Center", Enabled = false };
            _centerItem.Click += (_, _) =>
            {
                var command = _center;
                _center = null;
                command?.Invoke();
            };
            var settingsItem = new ToolStripMenuItem("Open Settings") { Name = "Settings" };
            settingsItem.Click += (_, _) => ShowSettingsWindow(navigateToGeneral: true);
            _debugLoggingItem = new ToolStripMenuItem("Diagnostic Logging")
            {
                Name = "Logging",
                ToolTipText = "Save diagnostic logs to a timestamped file in %APPDATA%\\CenterStage\\."
            };
            _debugLoggingItem.Click += DebugLoggingItem_Click;
            var exitItem = new ToolStripMenuItem("Exit") { Name = "Exit" };
            exitItem.Click += (_, _) => WpfApplication.Current.Shutdown();
            _contextMenu.Items.AddRange([_statusItem, new ToolStripSeparator(), _enabledItem, _centerItem,
                _debugLoggingItem, settingsItem, new ToolStripSeparator(), exitItem]);
            foreach (var item in _contextMenu.Items.OfType<ToolStripMenuItem>())
                item.Padding = new Padding(item == _statusItem ? 9 : 31, 4, 9, 4);
            _contextMenu.Opening += (_, _) => RefreshMenu();
            RefreshLogging();
            ApplyThemeToContextMenu(_themeService.IsDarkMode);

            try { _notifyIcon = new NotifyIcon { ContextMenuStrip = _contextMenu, Visible = true }; }
            catch (Exception ex)
            {
                FormsMessageBox.Show($"CenterStage could not create its system tray icon.\n\n{ex.Message}",
                    "CenterStage", MessageBoxButtons.OK, MessageBoxIcon.Error);
                throw;
            }

            _notifyIcon.DoubleClick += (_, _) => ShowSettingsWindow(navigateToGeneral: true);
            _notifications = _serviceProvider.GetService<INotificationService>() as NotificationService;
            _notifications?.SetNotifyIcon(_notifyIcon);
            UpdateEnabledState(_settingsService.LoadSettings().IsEnabled);

            _themeService.ThemeChanged += OnAppThemeChanged;
            SystemParameters.StaticPropertyChanged += OnSystemAppearanceChanged;
            _settingsService.OnSettingsChanged += SettingsChanged;
        }
        catch (Exception ex) { throw new InvalidOperationException("Failed to initialize system tray", ex); }
    }

    internal void RefreshMenu()
    {
        ApplyThemeToContextMenu(_themeService.IsDarkMode);
        if (_contextMenu is { } menu)
        {
            var scale = menu.DeviceDpi / 96d;
            var textWidth = TextRenderer.MeasureText("Diagnostic Logging     Off", menu.Font).Width;
            menu.MinimumSize = new System.Drawing.Size(Math.Max((int)(214 * scale), textWidth + (int)(54 * scale)), 0);
        }
        RefreshLogging();
        var enabled = _settingsService.LoadSettings().IsEnabled;
        _center = enabled ? PrepareCenter?.Invoke() : null;
        UpdateEnabledState(enabled);
    }

    private void RefreshLogging()
    {
        if (_debugLoggingItem == null) return;
        var state = _debugFileLogger.IsEnabled ? "On" : "Off";
        _debugLoggingItem.ShortcutKeyDisplayString = state;
        _debugLoggingItem.AccessibleName = "Diagnostic Logging, " + state;
    }

    public void UpdateEnabledState(bool isEnabled)
    {
        if (!isEnabled) _center = null;
        if (_statusItem != null) _statusItem.Text = isEnabled ? "CenterStage - Active" : "CenterStage - Paused";
        if (_enabledItem != null) _enabledItem.Text = isEnabled ? "Pause" : "Resume";
        if (_centerItem != null) _centerItem.Enabled = isEnabled && _center != null;
        if (_notifyIcon == null) return;

        var current = _settingsService.LoadSettings();
        _notifyIcon.Text = isEnabled
            ? $"CenterStage - Press {current.Hotkey} {current.HotkeyPressCount} times to center windows"
            : "CenterStage - Paused";

        if (_enabledState == isEnabled && _notifyIcon.Icon != null) return;
        Icon next;
        try { next = TrayIconFactory.Load(isEnabled ? "Resources/app-icon-active.ico" : "Resources/app-icon-inactive.ico"); }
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

    public void ShowSettingsWindow(bool navigateToGeneral = false)
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new MainWindow(
                _serviceProvider.GetRequiredService<ISettingsService>(),
                _serviceProvider.GetRequiredService<IThemeService>(),
                _serviceProvider.GetRequiredService<IWindowMonitor>());
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        if (_settingsWindow.WindowState == System.Windows.WindowState.Minimized) _settingsWindow.WindowState = System.Windows.WindowState.Normal;
        _settingsWindow.Show();
        _settingsWindow.Activate();
        if (navigateToGeneral) _settingsWindow.NavigateToGeneralSettings();
    }

    private void EnabledItem_Click(object? sender, EventArgs e)
    {
        if (sender is not ToolStripMenuItem item) return;
        try { _settingsService.UpdateSettings(settings => settings.IsEnabled = !settings.IsEnabled); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            FormsMessageBox.Show($"Enabled state was not saved: {ex.Message}", "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        UpdateEnabledState(_settingsService.LoadSettings().IsEnabled);
    }

    private async void DebugLoggingItem_Click(object? sender, EventArgs e)
    {
        if (sender is not ToolStripMenuItem item || !item.Enabled) return;
        item.Enabled = false;
        try { await FileLoggingChange.ApplyAsync(_debugFileLogger, !_debugFileLogger.IsEnabled, _serviceProvider); }
        catch (Exception ex)
        {
            if (!_disposed) FormsMessageBox.Show(ex.Message, "Diagnostic logging", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (!_disposed)
            {
                RefreshLogging();
                item.Enabled = true;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _foreground?.Dispose();
        PrepareCenter = null;
        _center = null;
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
            finally { _trayIcon = null; _contextMenu?.Dispose(); _contextMenu = null; _headerFont?.Dispose(); _enabledItem = _centerItem = _statusItem = _debugLoggingItem = null; }
        }
        GC.SuppressFinalize(this);
    }

    private void OnAppThemeChanged(object? sender, EventArgs e)
    {
        if (_contextMenu == null || _contextMenu.IsDisposed) return;
        try
        {
            _contextMenu.BeginInvoke(() =>
            {
                if (_contextMenu != null && !_contextMenu.IsDisposed)
                    ApplyThemeToContextMenu(_themeService.IsDarkMode);
            });
        }
        catch (InvalidOperationException) { /* Handle not created or disposed. */ }
    }

    private void SettingsChanged(AppSettings _)
    {
        if (_disposed || WpfApplication.Current?.Dispatcher is not { } dispatcher) return;
        void Refresh() { if (!_disposed) UpdateEnabledState(_settingsService.LoadSettings().IsEnabled); }
        if (dispatcher.CheckAccess()) Refresh();
        else dispatcher.BeginInvoke(Refresh);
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

    private void OnSystemAppearanceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SystemParameters.HighContrast))
            OnAppThemeChanged(sender, EventArgs.Empty);
    }
}
