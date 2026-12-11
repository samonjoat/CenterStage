using System.Collections.ObjectModel;
using System.ComponentModel;
using CenterStage.Core.Settings;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using CenterStage.Core;
using CenterStage.WPF.Models;

namespace CenterStage.WPF.ViewModels;

public sealed class StatisticsViewModel : INotifyPropertyChanged, IDisposable
{
    private CenteringStatistics _stats;
    private TimePeriod? _publishedPeriod;
    private TimePeriod _selectedTimePeriod;
    private readonly TimeProvider _clock;
    private readonly LatestTimelineRefresh _refresh;
    private readonly DispatcherTimer _calendar;
    private DateTime _calendarDate;
    private DateTime? _localLastCentering;
    private string _zoneId;
    private TimeSpan _zoneOffset;
    private bool _disposed;
    private string? _timelineError;

    public StatisticsViewModel(CenteringStatistics stats) : this(stats, TimeProvider.System) { }
    internal StatisticsViewModel(CenteringStatistics stats, TimeProvider clock, TimelineBuilder? build = null)
    {
        _stats = stats.Clone();
        _clock = clock;
        _localLastCentering = GetLocalLastCentering();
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
        set { if (_selectedTimePeriod != value || TimelineError is not null) _ = LoadTimelineDataAsync(value); }
    }
    public int WindowsCentered => _stats.SuccessfulCenterings;
    public int ManualCenterings => _stats.ManualCenteredWindows;
    public string SuccessRate => $"{_stats.SuccessRate:F1}%";
    public string AverageTime => $"{_stats.AverageResponseTime.TotalMilliseconds:F1}ms";
    public string? PersistenceError => _stats.PersistenceError;
    public string? TimelineError => _timelineError;
    public int TotalAttempts => _stats.TotalCenteringAttempts;
    public int FailedCenterings => _stats.FailedCenterings;
    public string LastCentering
    {
        get
        {
            if (_localLastCentering is not { } local) return "Never";
            var today = _clock.GetLocalNow().Date;
            if (local.Date == today) return local.ToString("h:mm tt");
            return local.ToString(local.Year == today.Year ? "MMM d, h:mm tt" : "MMM d, yyyy");
        }
    }
    public string LastCenteringTooltip => _localLastCentering?.ToString("MMM d, yyyy, h:mm tt") ?? "No windows centered yet.";

    private DateTime? GetLocalLastCentering()
    {
        var time = _stats.LastCenteringTime;
        if (time == default) return null;
        var utc = time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime();
        return TimeZoneInfo.ConvertTimeFromUtc(utc, _clock.LocalTimeZone);
    }

    public List<AppStatistic> TopApplications
    {
        get
        {
            var top = _stats.ApplicationCounts.OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).Take(10).ToList();
            var maximum = top.Count == 0 ? 0 : top[0].Value;
            return top.Select(pair => new AppStatistic
            {
                AppName = ApplicationName.DisplayName(pair.Key), Icon = Icons.GetValueOrDefault(pair.Key, "Application"),
                Count = pair.Value, MaxCount = maximum
            }).ToList();
        }
    }

    internal Task PendingTimelineUpdate { get; private set; } = Task.CompletedTask;
    public void UpdateStats(CenteringStatistics newStats) => AdoptStats(newStats.Clone());

    // GetStats supplies an exclusive snapshot. External callers of UpdateStats retain ownership.
    internal void AdoptStats(CenteringStatistics ownedStats)
    {
        if (_disposed) return;
        _stats = ownedStats;
        _localLastCentering = GetLocalLastCentering();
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
        _localLastCentering = GetLocalLastCentering();
        _ = LoadTimelineDataAsync(_selectedTimePeriod);
        OnPropertyChanged(nameof(LastCentering));
        OnPropertyChanged(nameof(LastCenteringTooltip));
    }

    private void PublishTimeline(List<TimelineDataPoint> points)
    {
        if (_publishedPeriod != _selectedTimePeriod)
        {
            TimelineData.Clear();
            _publishedPeriod = _selectedTimePeriod;
        }
        var times = points.Select(point => point.Time).ToHashSet();
        for (var i = TimelineData.Count - 1; i >= 0; i--)
            if (!times.Contains(TimelineData[i].Time)) TimelineData.RemoveAt(i);
        for (var i = 0; i < points.Count; i++)
        {
            if (i < TimelineData.Count && TimelineData[i].Time == points[i].Time)
                TimelineData[i].UpdateFrom(points[i]);
            else TimelineData.Insert(i, points[i]);
        }
        OnPropertyChanged(nameof(ChartMaximum));
        OnPropertyChanged(nameof(TimelineSummary));
    }

    private static readonly Dictionary<string, string> Icons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome.exe"] = "GoogleChrome", ["msedge.exe"] = "MicrosoftEdge",
        ["firefox.exe"] = "Firefox", ["code.exe"] = "MicrosoftVisualStudioCode",
        ["notepad.exe"] = "NoteText", ["calc.exe"] = "Calculator",
        ["winword.exe"] = "MicrosoftWord", ["excel.exe"] = "MicrosoftExcel",
        ["powerpnt.exe"] = "MicrosoftPowerpoint", ["devenv.exe"] = "MicrosoftVisualStudio",
        ["explorer.exe"] = "Folder", ["mstsc.exe"] = "RemoteDesktop",
        ["teams.exe"] = "MicrosoftTeams", ["discord.exe"] = "Discord",
        ["slack.exe"] = "Slack", ["spotify.exe"] = "Spotify", ["vlc.exe"] = "Vlc",
        ["photoshop.exe"] = "AdobePhotoshop", ["cmd.exe"] = "Console",
        ["powershell.exe"] = "Powershell", ["pwsh.exe"] = "Powershell"
    };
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
