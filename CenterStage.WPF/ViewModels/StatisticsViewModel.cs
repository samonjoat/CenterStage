using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using CenterStage.Core;
using CenterStage.WPF.Models;

namespace CenterStage.WPF.ViewModels;

public sealed class StatisticsViewModel : INotifyPropertyChanged, IDisposable
{
    private CenteringStatistics _stats;
    private TimePeriod _selectedTimePeriod;
    private readonly TimeProvider _clock;
    private readonly LatestTimelineRefresh _refresh;
    private readonly DispatcherTimer _calendar;
    private DateTime _calendarDate;
    private string _zoneId;
    private TimeSpan _zoneOffset;
    private bool _disposed;
    private string? _timelineError;

    public StatisticsViewModel(CenteringStatistics stats) : this(stats, TimeProvider.System) { }
    internal StatisticsViewModel(CenteringStatistics stats, TimeProvider clock, TimelineBuilder? build = null)
    {
        _stats = stats.Clone();
        _clock = clock;
        var dispatcher = Dispatcher.CurrentDispatcher;
        _refresh = new LatestTimelineRefresh(clock, action => dispatcher.InvokeAsync(action).Task,
            PublishTimeline, error => { _timelineError = error; OnPropertyChanged(nameof(TimelineError)); }, build);
        _calendarDate = clock.GetLocalNow().Date;
        _zoneId = clock.LocalTimeZone.Id;
        _zoneOffset = clock.GetLocalNow().Offset;
        _calendar = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMinutes(1) };
        _calendar.Tick += CalendarTick;
        _calendar.Start();
    }

    public ObservableCollection<TimelineDataPoint> TimelineData { get; } = new();
    public int ChartMaximum => Math.Max(1, TimelineData.Count == 0 ? 0 : TimelineData.Max(point => point.Count));
    public string TimelineSummary => $"{TimelineData.Sum(point => point.Count)} successful centerings (local time)";
    public TimePeriod SelectedTimePeriod
    {
        get => _selectedTimePeriod;
        set { if (_selectedTimePeriod != value) _ = LoadTimelineDataAsync(value); }
    }
    public int WindowsCentered => _stats.SuccessfulCenterings;
    public int ManualCenterings => _stats.ManualCenteredWindows;
    public string SuccessRate => $"{_stats.SuccessRate:F1}%";
    public string AverageTime => $"{_stats.AverageResponseTime.TotalMilliseconds:F1}ms";
    public string? PersistenceError => _stats.PersistenceError;
    public string? TimelineError => _timelineError;
    public int TotalAttempts => _stats.TotalCenteringAttempts;
    public int FailedCenterings => _stats.FailedCenterings;
    public string LastCentering => _stats.LastCenteringTime == default ? "Never" :
        TimeZoneInfo.ConvertTimeFromUtc(_stats.LastCenteringTime.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(_stats.LastCenteringTime, DateTimeKind.Utc) : _stats.LastCenteringTime.ToUniversalTime(),
            _clock.LocalTimeZone).ToString("h:mm tt");

    public List<AppStatistic> TopApplications
    {
        get
        {
            var top = _stats.ApplicationCounts.OrderByDescending(pair => pair.Value).Take(10).ToList();
            var maximum = top.Count == 0 ? 0 : top[0].Value;
            return top.Select(pair => new AppStatistic
            {
                AppName = FriendlyName(pair.Key), Icon = Presentation.TryGetValue(pair.Key, out var app) ? app.Icon : "Application",
                Count = pair.Value, MaxCount = maximum
            }).ToList();
        }
    }

    internal Task PendingTimelineUpdate { get; private set; } = Task.CompletedTask;
    public void UpdateStats(CenteringStatistics newStats)
    {
        if (_disposed) return;
        _stats = newStats.Clone();
        PendingTimelineUpdate = _refresh.Update(_stats, _selectedTimePeriod, immediate: false);
        OnPropertyChanged(null);
    }

    public Task LoadTimelineDataAsync(TimePeriod period)
    {
        if (_disposed) return Task.CompletedTask;
        if (!Enum.IsDefined(period)) throw new ArgumentOutOfRangeException(nameof(period));
        _selectedTimePeriod = period;
        OnPropertyChanged(nameof(SelectedTimePeriod));
        return PendingTimelineUpdate = _refresh.Update(_stats, period, immediate: true);
    }

    private void CalendarTick(object? sender, EventArgs e) => RefreshCalendar();
    internal void RefreshCalendar()
    {
        if (_disposed) return;
        var now = _clock.GetLocalNow();
        if (now.Date == _calendarDate && _clock.LocalTimeZone.Id == _zoneId && now.Offset == _zoneOffset) return;
        _calendarDate = now.Date; _zoneId = _clock.LocalTimeZone.Id; _zoneOffset = now.Offset;
        _ = LoadTimelineDataAsync(_selectedTimePeriod);
        OnPropertyChanged(nameof(LastCentering));
    }

    private void PublishTimeline(List<TimelineDataPoint> points)
    {
        TimelineData.Clear();
        foreach (var point in points) TimelineData.Add(point);
        OnPropertyChanged(nameof(ChartMaximum));
        OnPropertyChanged(nameof(TimelineSummary));
    }

    private static readonly Dictionary<string, (string Name, string Icon)> Presentation = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome.exe"] = ("Chrome", "GoogleChrome"), ["msedge.exe"] = ("Microsoft Edge", "MicrosoftEdge"),
        ["firefox.exe"] = ("Firefox", "Firefox"), ["code.exe"] = ("Visual Studio Code", "MicrosoftVisualStudioCode"),
        ["notepad.exe"] = ("Notepad", "NoteText"), ["calc.exe"] = ("Calculator", "Calculator"),
        ["winword.exe"] = ("Microsoft Word", "MicrosoftWord"), ["excel.exe"] = ("Microsoft Excel", "MicrosoftExcel"),
        ["powerpnt.exe"] = ("PowerPoint", "MicrosoftPowerpoint"), ["devenv.exe"] = ("Visual Studio", "MicrosoftVisualStudio"),
        ["explorer.exe"] = ("File Explorer", "Folder"), ["mstsc.exe"] = ("Remote Desktop", "RemoteDesktop"),
        ["teams.exe"] = ("Microsoft Teams", "MicrosoftTeams"), ["discord.exe"] = ("Discord", "Discord"),
        ["slack.exe"] = ("Slack", "Slack"), ["spotify.exe"] = ("Spotify", "Spotify"), ["vlc.exe"] = ("VLC Media Player", "Vlc"),
        ["photoshop.exe"] = ("Photoshop", "AdobePhotoshop"), ["cmd.exe"] = ("Command Prompt", "Console"),
        ["powershell.exe"] = ("PowerShell", "Powershell"), ["pwsh.exe"] = ("PowerShell", "Powershell")
    };
    private static string FriendlyName(string executable)
    {
        if (Presentation.TryGetValue(executable, out var app)) return app.Name;
        var name = Path.GetFileNameWithoutExtension(executable);
        return string.IsNullOrEmpty(name) ? "Application" : char.ToUpper(name[0]) + name[1..];
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _calendar.Stop();
        _calendar.Tick -= CalendarTick;
        _refresh.Dispose();
    }
}

public sealed class AppStatistic
{
    public string AppName { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public int Count { get; set; }
    public int MaxCount { get; set; }
    public double ProgressPercentage => MaxCount > 0 ? Count * 100.0 / MaxCount : 0;
}
