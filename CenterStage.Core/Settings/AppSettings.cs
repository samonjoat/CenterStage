namespace CenterStage.Core.Settings;

/// <summary>
/// Console logging levels for controlling diagnostic output verbosity.
/// </summary>
public enum ConsoleLogLevel
{
    /// <summary>
    /// Off - No console logging output.
    /// </summary>
    Off,

    /// <summary>
    /// Standard logging - centering events and important information.
    /// </summary>
    Standard,

    /// <summary>
    /// Detailed logging - includes debug information for troubleshooting.
    /// </summary>
    Detailed,

    /// <summary>
    /// Verbose logging - all diagnostic output including trace-level details.
    /// </summary>
    Verbose
}

/// <summary>
/// Theme mode selection for application appearance.
/// </summary>
public enum ThemeMode
{
    /// <summary>
    /// Always use light theme regardless of system settings.
    /// </summary>
    Light,

    /// <summary>
    /// Always use dark theme regardless of system settings.
    /// </summary>
    Dark,

    /// <summary>
    /// Follow Windows system theme preference (default).
    /// Automatically switches between light and dark based on Windows settings.
    /// </summary>
    System
}

/// <summary>
/// Sensitivity levels for auto-centering behavior.
/// </summary>
public enum SensitivityLevel
{
    /// <summary>
    /// Aggressive centering with minimal delays and smaller size thresholds.
    /// </summary>
    Aggressive,
    
    /// <summary>
    /// Balanced centering with moderate stability checks.
    /// </summary>
    Normal,
    
    /// <summary>
    /// Permissive centering with longer delays and stability requirements.
    /// </summary>
    Permissive
}

/// <summary>
/// Per-application rules for auto-centering behavior.
/// </summary>
public class AppRule
{
    /// <summary>
    /// Process name (e.g., "chrome.exe").
    /// </summary>
    public string ProcessName { get; set; } = string.Empty;
    
    /// <summary>
    /// Minimum window width required for centering.
    /// </summary>
    public int MinWidth { get; set; } = 200;
    
    /// <summary>
    /// Minimum window height required for centering.
    /// </summary>
    public int MinHeight { get; set; } = 150;
    
    /// <summary>
    /// Cooldown period after window creation before centering (milliseconds).
    /// </summary>
    public int CooldownMsAfterCreate { get; set; } = 300;
    
    /// <summary>
    /// Whether automatic centering may include unowned windows with standard dialog styles.
    /// Child windows and windows with an owner are always excluded.
    /// </summary>
    public bool AllowDialogs { get; set; } = true;
    
    /// <summary>
    /// Whether automatic centering is enabled. Manual exclusion override is a separate setting.
    /// </summary>
    public bool IsEnabled { get; set; } = true;
}

/// <summary>
/// Application settings model with all configurable options.
/// </summary>
public class AppSettings
{
    public Guid Revision { get; set; }
    public int SchemaVersion { get; set; } = 1;
    /// <summary>
    /// Timeout for hotkey detection (default: 1000ms).
    /// </summary>
    public TimeSpan HotkeyTimeout { get; set; } = TimeSpan.FromMilliseconds(1000);

    /// <summary>
    /// The key to use for the hotkey (default: Shift).
    /// </summary>
    public string Hotkey { get; set; } = "Shift";

    /// <summary>
    /// Number of key presses required for hotkey detection (default: 3, range: 2-5).
    /// </summary>
    public int HotkeyPressCount { get; set; } = 3;

    /// <summary>
    /// Whether CenterStage is enabled (default: true).
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Whether to automatically center new windows (default: true).
    /// </summary>
    public bool AutoCenterNewWindows { get; set; } = true;

    /// <summary>
    /// Sensitivity level for auto-centering behavior (default: Normal).
    /// </summary>
    public SensitivityLevel AutoCenterSensitivity { get; set; } = SensitivityLevel.Normal;

    /// <summary>
    /// Reserved legacy field. Diagnostic verbosity is controlled by LogLevel.
    /// </summary>
    public bool DiagnosticsVerbose { get; set; } = false;

    /// <summary>
    /// Maximum watch duration for patient detection (default: 5000ms).
    /// </summary>
    public int PatientDetectionMaxWatchMs { get; set; } = 5000;

    /// <summary>
    /// Initial poll delay for stability checking (default: 15ms).
    /// </summary>
    public int PatientDetectionInitialPollMs { get; set; } = 15;

    /// <summary>
    /// Maximum poll delay after exponential backoff (default: 100ms).
    /// </summary>
    public int PatientDetectionMaxPollMs { get; set; } = 100;

    /// <summary>
    /// Reserved legacy placement-cache field; the active monitor does not restore placements.
    /// </summary>
    public int PlacementTolerancePixels { get; set; } = 12;

    /// <summary>
    /// Reserved legacy placement-cache field; retained for settings compatibility.
    /// </summary>
    public double PlacementTolerancePercent { get; set; } = 0.05;

    /// <summary>
    /// Reserved legacy placement-cache field; retained for settings compatibility.
    /// </summary>
    public int MaxPlacementsPerKey { get; set; } = 5;

    /// <summary>
    /// Reserved legacy placement-cache field; retained for settings compatibility.
    /// </summary>
    public int GlobalMaxPlacements { get; set; } = 200;

    /// <summary>
    /// Per-application rules for auto-centering behavior.
    /// </summary>
    public List<AppRule> PerAppRules { get; set; } = new()
    {
        // Browser extension popups use normal top-level browser window styles; 750px skips narrow popups automatically.
        new AppRule { ProcessName = "chrome.exe", MinWidth = 750, MinHeight = 160, CooldownMsAfterCreate = 400, AllowDialogs = false },
        new AppRule { ProcessName = "msedge.exe", MinWidth = 750, MinHeight = 160, CooldownMsAfterCreate = 400, AllowDialogs = false },
        new AppRule { ProcessName = "firefox.exe", MinWidth = 750, MinHeight = 160, CooldownMsAfterCreate = 350, AllowDialogs = false },
        new AppRule { ProcessName = "code.exe", MinWidth = 400, MinHeight = 300, CooldownMsAfterCreate = 200, AllowDialogs = true }
    };

    /// <summary>
    /// Simple exclusions edited by the UI; disabled PerAppRules also count as exclusions.
    /// </summary>
    public List<string> ExcludedApplications { get; set; } = new();

    public AppRule? FindRule(string processName) => PerAppRules.FirstOrDefault(rule =>
        ApplicationName.Normalize(rule.ProcessName) == ApplicationName.Normalize(processName));

    public IReadOnlyList<string> GetExcludedApplications() => ExcludedApplications
        .Concat(PerAppRules.Where(rule => !rule.IsEnabled).Select(rule => rule.ProcessName))
        .Select(ApplicationName.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>
    /// Whether to start CenterStage with Windows (default: true).
    /// </summary>
    public bool StartWithWindows { get; set; } = true;

    /// <summary>
    /// Legacy field retained for settings-file compatibility; launch origin now controls window visibility.
    /// </summary>
    public bool OpenWindowOnStartup { get; set; } = false;

    /// <summary>Hide a minimized settings window in the tray rather than the taskbar.</summary>
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>
    /// Whether to show notifications when centering windows (default: false).
    /// </summary>
    public bool ShowNotifications { get; set; } = false;

    /// <summary>
    /// Whether to allow manual centering (hotkey) of excluded applications (default: false).
    /// When true, excluded apps won't auto-center but can still be centered manually.
    /// When false, excluded apps are completely blocked from centering.
    /// </summary>
    public bool AllowManualCenteringOfExcludedApps { get; set; } = false;

    /// <summary>
    /// Console logging level for diagnostic output (default: Off).
    /// </summary>
    public ConsoleLogLevel LogLevel { get; set; } = ConsoleLogLevel.Off;

    /// <summary>
    /// Whether the sidebar is collapsed. Navigation labels are visible on first launch.
    /// </summary>
    public bool IsSidebarCollapsed { get; set; } = false;

    /// <summary>
    /// Application theme preference (default: follow system theme).
    /// </summary>
    public ThemeMode Theme { get; set; } = ThemeMode.System;

    /// <summary>
    /// Creates a copy of the current settings.
    /// </summary>
    public AppSettings Clone()
    {
        return new AppSettings
        {
            Revision = Revision,
            SchemaVersion = SchemaVersion,
            HotkeyTimeout = HotkeyTimeout,
            Hotkey = Hotkey,
            HotkeyPressCount = HotkeyPressCount,
            IsEnabled = IsEnabled,
            AutoCenterNewWindows = AutoCenterNewWindows,
            AutoCenterSensitivity = AutoCenterSensitivity,
            DiagnosticsVerbose = DiagnosticsVerbose,
            PatientDetectionMaxWatchMs = PatientDetectionMaxWatchMs,
            PatientDetectionInitialPollMs = PatientDetectionInitialPollMs,
            PatientDetectionMaxPollMs = PatientDetectionMaxPollMs,
            PlacementTolerancePixels = PlacementTolerancePixels,
            PlacementTolerancePercent = PlacementTolerancePercent,
            MaxPlacementsPerKey = MaxPlacementsPerKey,
            GlobalMaxPlacements = GlobalMaxPlacements,
            PerAppRules = PerAppRules.Select(r => new AppRule 
            { 
                ProcessName = r.ProcessName, 
                MinWidth = r.MinWidth, 
                MinHeight = r.MinHeight, 
                CooldownMsAfterCreate = r.CooldownMsAfterCreate, 
                AllowDialogs = r.AllowDialogs, 
                IsEnabled = r.IsEnabled 
            }).ToList(),
#pragma warning disable CS0618 // Type or member is obsolete
            ExcludedApplications = new List<string>(ExcludedApplications),
#pragma warning restore CS0618 // Type or member is obsolete
            StartWithWindows = StartWithWindows,
            OpenWindowOnStartup = OpenWindowOnStartup,
            MinimizeToTray = MinimizeToTray,
            ShowNotifications = ShowNotifications,
            AllowManualCenteringOfExcludedApps = AllowManualCenteringOfExcludedApps,
            LogLevel = LogLevel,
            IsSidebarCollapsed = IsSidebarCollapsed,
            Theme = Theme
        };
    }

    /// <summary>
    /// Validates the settings and returns any validation errors.
    /// </summary>
    public List<string> Validate()
    {
        var errors = new List<string>();

        if (SchemaVersion != 1) errors.Add("Unsupported settings schema version");
        if (Hotkey != "Shift" && Hotkey != "Control") errors.Add("Hotkey must be Shift or Control");
        if (!Enum.IsDefined(Theme)) errors.Add("Invalid theme mode");
        if (!Enum.IsDefined(LogLevel)) errors.Add("Invalid log level");
        if (!Enum.IsDefined(AutoCenterSensitivity)) errors.Add("Invalid sensitivity");
        if (PatientDetectionMaxWatchMs < 100 || PatientDetectionMaxWatchMs > 60000)
            errors.Add("Watch duration must be between 100 and 60000ms");
        if (PatientDetectionInitialPollMs < 1 || PatientDetectionMaxPollMs < PatientDetectionInitialPollMs ||
            PatientDetectionMaxPollMs > PatientDetectionMaxWatchMs)
            errors.Add("Poll intervals must be positive, ordered, and within the watch duration");
        if (PlacementTolerancePixels < 0 || PlacementTolerancePixels > 1000 ||
            !double.IsFinite(PlacementTolerancePercent) || PlacementTolerancePercent < 0 || PlacementTolerancePercent > 1)
            errors.Add("Invalid placement tolerance");
        if (MaxPlacementsPerKey < 1 || MaxPlacementsPerKey > 1000 ||
            GlobalMaxPlacements < MaxPlacementsPerKey || GlobalMaxPlacements > 10000)
            errors.Add("Invalid placement limits");
#pragma warning disable CS0618
        if (ExcludedApplications == null || ExcludedApplications.Count > 1000 ||
            ExcludedApplications.Any(string.IsNullOrWhiteSpace))
            errors.Add("Exclusions must be a non-null list of up to 1000 application names");
        else if (ExcludedApplications.Any(name => !ApplicationName.IsValid(name)))
            errors.Add("Exclusions must contain executable names, not paths or patterns");
#pragma warning restore CS0618
        if (PerAppRules == null || PerAppRules.Count > 1000)
            errors.Add("Application rules must be a non-null list of up to 1000 rules");

        if (HotkeyTimeout < TimeSpan.FromMilliseconds(1) || HotkeyTimeout > TimeSpan.FromSeconds(2))
            errors.Add("HotkeyTimeout must be between 1ms and 2000ms");

        if (HotkeyPressCount < 2 || HotkeyPressCount > 5)
            errors.Add("HotkeyPressCount must be between 2 and 5");

        // Validate PerAppRules
        if (PerAppRules != null)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in PerAppRules)
            {
                if (rule == null) { errors.Add("Application rule cannot be null"); continue; }
                if (!ApplicationName.IsValid(rule.ProcessName))
                    errors.Add("AppRule ProcessName must be an executable name, not a path or pattern");
                else if (!names.Add(ApplicationName.Normalize(rule.ProcessName)))
                    errors.Add("Application rules must have unique executable names");
                if (rule.MinWidth < 50 || rule.MinWidth > 2000)
                    errors.Add($"AppRule MinWidth for {rule.ProcessName} must be between 50 and 2000");
                if (rule.MinHeight < 30 || rule.MinHeight > 1500)
                    errors.Add($"AppRule MinHeight for {rule.ProcessName} must be between 30 and 1500");
                if (rule.CooldownMsAfterCreate < 0 || rule.CooldownMsAfterCreate > 5000)
                    errors.Add($"AppRule CooldownMsAfterCreate for {rule.ProcessName} must be between 0 and 5000ms");
            }
        }

        return errors;
    }

}
