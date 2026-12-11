using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.Core.Monitoring;

namespace CenterStage.WPF.ViewModels;

public sealed class SettingsViewModel : INotifyPropertyChanged, IDisposable
{
    private AppSettings _settings;
    private readonly ISettingsService _settingsService;
    private readonly IThemeService _themeService;
    private readonly IWindowMonitor? _monitor;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly ObservableCollection<string> _exclusions = new();
    private bool _disposed;
    private double _dragStart;
    private double? _timeoutDraft;
    private int? _countDraft;
    private StartupRepair? _startupRepair;
    private string? _saveError;

    public SettingsViewModel(AppSettings settings, ISettingsService settingsService, IThemeService themeService,
        IWindowMonitor? monitor = null)
        : this(settings == null ? throw new ArgumentNullException(nameof(settings)) : settingsService, themeService, monitor) { }

    public SettingsViewModel(ISettingsService settingsService, IThemeService themeService, IWindowMonitor? monitor = null)
    {
        _settingsService = settingsService;
        _themeService = themeService;
        _monitor = monitor;
        _settings = _settingsService.LoadSettings();
        ExcludedApplications = new ReadOnlyObservableCollection<string>(_exclusions);
        LogLevels = new ObservableCollection<ConsoleLogLevel>
        {
            ConsoleLogLevel.Standard, ConsoleLogLevel.Detailed, ConsoleLogLevel.Verbose
        };
        _saveError = _settingsService.LastError;
        Refresh(_settings);
        _settingsService.OnSettingsChanged += SettingsChanged;
        _themeService.ThemeChanged += ThemeChanged;
        if (_monitor != null) _monitor.DetectionStateChanged += ScheduleRefresh;
    }

    public bool HasStartupRepair => _startupRepair != null;
    public string? StartupRepairDescription => _startupRepair is { } repair
        ? $"Existing sign-in entry: {string.Join(" and ", new[] { repair.RunCommand, repair.ShortcutTarget }.Where(s => s != null))}. Replace it with {repair.CurrentPath}?"
        : null;
    public void RepairStartup()
    {
        if (_startupRepair is not { } repair) return;
        Execute(() => _settingsService.RepairStartup(repair));
        _startupRepair = _settingsService.GetStartupRepair();
        OnPropertyChanged(null);
    }

    public bool StartWithWindows { get => _settings.StartWithWindows; set { if (value != StartWithWindows) Update(s => s.StartWithWindows = value); } }
    public bool MinimizeToTray { get => _settings.MinimizeToTray; set { if (value != MinimizeToTray) Update(s => s.MinimizeToTray = value); } }
    public string MinimizeAction => MinimizeToTray ? "Minimize to tray" : "Minimize";
    public bool AutoCenterNewWindows { get => _settings.AutoCenterNewWindows; set { if (value != AutoCenterNewWindows) Update(s => s.AutoCenterNewWindows = value); } }
    public bool ShowNotifications { get => _settings.ShowNotifications; set { if (value != ShowNotifications) Update(s => s.ShowNotifications = value); } }
    public bool AllowManualCenteringOfExcludedApps { get => _settings.AllowManualCenteringOfExcludedApps; set { if (value != AllowManualCenteringOfExcludedApps) Update(s => s.AllowManualCenteringOfExcludedApps = value); } }
    public double HotkeyTimeoutMilliseconds
    {
        get => _timeoutDraft ?? _settings.HotkeyTimeout.TotalMilliseconds;
        set
        {
            if (_timeoutDraft.HasValue)
            {
                _timeoutDraft = value;
                OnPropertyChanged(nameof(HotkeyTimeoutMilliseconds));
            }
            else if (value != HotkeyTimeoutMilliseconds) Update(s => s.HotkeyTimeout = TimeSpan.FromMilliseconds(value));
        }
    }
    // A legacy timeout still applies until edited. Give the slider an in-range
    // position so loading the binding cannot write a coerced value back to disk.
    public double SelectableHotkeyTimeoutMilliseconds
    {
        get => Math.Max(300, HotkeyTimeoutMilliseconds);
        set { if (value != SelectableHotkeyTimeoutMilliseconds) HotkeyTimeoutMilliseconds = value; }
    }
    public string Hotkey { get => _settings.Hotkey; set { if (value != Hotkey) Update(s => s.Hotkey = value); } }
    public int HotkeyPressCount
    {
        get => _countDraft ?? _settings.HotkeyPressCount;
        set
        {
            if (_countDraft.HasValue) _countDraft = value;
            else if (value != HotkeyPressCount) Update(s => s.HotkeyPressCount = value);
        }
    }

    internal void BeginShortcutDrag(bool editsTimeout)
    {
        _dragStart = editsTimeout ? HotkeyTimeoutMilliseconds : HotkeyPressCount;
        if (editsTimeout) _timeoutDraft = _dragStart;
        else _countDraft = (int)_dragStart;
    }

    internal void FinishShortcutDrag(bool commit)
    {
        var timeout = _timeoutDraft;
        var count = _countDraft;
        if (timeout == null && count == null) return;
        _timeoutDraft = null;
        _countDraft = null;
        if (commit && timeout.HasValue && timeout.Value != _dragStart) HotkeyTimeoutMilliseconds = timeout.Value;
        if (commit && count.HasValue && count.Value != _dragStart) HotkeyPressCount = count.Value;
        OnPropertyChanged(null);
    }
    public string HotkeyDescriptionText => $"Configure the hotkey used to center windows. Press the selected key {HotkeyPressCount} times quickly to center the active window.";
    public string HotkeySummaryText => $"Press {Hotkey} {HotkeyPressCount} times quickly to center the active window.";
    public ReadOnlyObservableCollection<string> ExcludedApplications { get; }
    public ObservableCollection<ConsoleLogLevel> LogLevels { get; }
    public string? SaveError => _saveError;
    public bool IsSidebarCollapsed => _settings.IsSidebarCollapsed;
    public bool IsEnabled
    {
        get => _settings.IsEnabled;
        set { if (value != IsEnabled) Update(s => s.IsEnabled = value); }
    }
    public bool IsPaused => !_settings.IsEnabled;
    public void Resume() => Update(settings => settings.IsEnabled = true);
    public string? AutomaticCenteringStatus => IsPaused
        ? "CenterStage is paused. Automatic centering and the keyboard shortcut are off."
        : _settings.AutoCenterNewWindows && _monitor?.DetectionError != null
        ? "Automatic centering is unavailable. Restart CenterStage or use the manual shortcut." : null;

    public ThemeMode Theme
    {
        get => _settings.Theme;
        set { if (value != Theme) Execute(() => _themeService.ApplyTheme(value)); }
    }
    public bool EffectiveThemeIsDark => _themeService.IsDarkMode;
    public bool EnableConsoleDiagnostics
    {
        get => _settings.LogLevel != ConsoleLogLevel.Off;
        set => SetLogLevel(value ? (EnableConsoleDiagnostics ? _settings.LogLevel : ConsoleLogLevel.Standard) : ConsoleLogLevel.Off);
    }
    public ConsoleLogLevel SelectedConsoleLogLevel
    {
        get => EnableConsoleDiagnostics ? _settings.LogLevel : ConsoleLogLevel.Standard;
        set => SetLogLevel(value);
    }
    public bool IsStandardLogLevel { get => _settings.LogLevel == ConsoleLogLevel.Standard; set { if (value) SetLogLevel(ConsoleLogLevel.Standard); } }
    public bool IsDetailedLogLevel { get => _settings.LogLevel == ConsoleLogLevel.Detailed; set { if (value) SetLogLevel(ConsoleLogLevel.Detailed); } }
    public bool IsVerboseLogLevel { get => _settings.LogLevel == ConsoleLogLevel.Verbose; set { if (value) SetLogLevel(ConsoleLogLevel.Verbose); } }

    public void AddExclusion(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        name = ApplicationName.Normalize(name);
        Update(settings =>
        {
            if (!settings.GetExcludedApplications().Contains(name, StringComparer.OrdinalIgnoreCase))
                settings.ExcludedApplications.Add(name);
        });
    }

    public void RemoveExclusion(string name) => Update(settings =>
    {
        settings.ExcludedApplications.RemoveAll(item => ApplicationName.Normalize(item) == ApplicationName.Normalize(name));
        var rule = settings.FindRule(name);
        if (rule != null) rule.IsEnabled = true;
    });

    private void SetLogLevel(ConsoleLogLevel level)
    {
        if (level != _settings.LogLevel) Update(s => s.LogLevel = level);
    }
    private void Update(Action<AppSettings> update) => Execute(() => _settingsService.UpdateSettings(update));

    private void Execute(Action action)
    {
        if (_disposed) return;
        try
        {
            action();
            _saveError = _settingsService.LastError;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            _saveError = "Settings were not saved: " + ex.Message;
        }
        Refresh();
    }

    private void SettingsChanged(AppSettings _)
    {
        _saveError = _settingsService.LastError;
        ScheduleRefresh();
    }
    private void ThemeChanged(object? sender, EventArgs e) => ScheduleRefresh();

    private void ScheduleRefresh()
    {
        if (_disposed) return;
        if (_context != null && SynchronizationContext.Current != _context)
            _context.Post(_ => { if (!_disposed) Refresh(); }, null);
        else Refresh();
    }

    private void Refresh(AppSettings? snapshot = null)
    {
        if (_disposed) return;
        _settings = snapshot ?? _settingsService.LoadSettings();
        _startupRepair = _settingsService.GetStartupRepair();
        var exclusions = _settings.GetExcludedApplications();
        if (!_exclusions.SequenceEqual(exclusions))
        {
            _exclusions.Clear();
            foreach (var name in exclusions) _exclusions.Add(name);
        }
        OnPropertyChanged(null);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
        if (_disposed) return;
        FinishShortcutDrag(true);
        _disposed = true;
        _settingsService.OnSettingsChanged -= SettingsChanged;
        _themeService.ThemeChanged -= ThemeChanged;
        if (_monitor != null) _monitor.DetectionStateChanged -= ScheduleRefresh;
    }
}
