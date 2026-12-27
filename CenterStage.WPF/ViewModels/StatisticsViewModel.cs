using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CenterStage.Core.Settings;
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
            PublishTimeline, error =>
            {
                _timelineError = error;
                OnPropertyChanged(nameof(TimelineError));
                if (error is not null)
                {
                    TimelineData.Clear();
                    NotifyTimelineChanged();
                }
                else OnPropertyChanged(nameof(ChartHelp));
            }, build);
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
    public string ChartHelp => TimelineError ?? (TimelineData.Count == 0 ? "Loading activity…" : TimelineSummary);
    public TimePeriod SelectedTimePeriod
    {
        get => _selectedTimePeriod;
        set { if (_selectedTimePeriod != value || TimelineError is not null) _ = LoadTimelineDataAsync(value); }
    }
    public bool ReportAvailable { get; internal set; } = true;
    public bool CanShowMetrics => ReportAvailable && (HasStatistics || string.IsNullOrWhiteSpace(PersistenceError));
    public int WindowsCentered => _stats.SuccessfulCenterings;
    internal int CenteringAttempts => _stats.TotalCenteringAttempts;
    internal int SkippedDueToExclusions => _stats.SkippedDueToExclusions;
    public string ManualAutoSummary => $"{ManualCenterings} / {AutomaticCenterings}";
    public string ManualAutoTooltip
    {
        get
        {
            var summary = $"Manual: {ManualCenterings}. Automatic: {AutomaticCenterings}.";
            var missing = WindowsCentered - ManualCenterings - AutomaticCenterings;
            return missing > 0 ? $"{summary} Method not recorded: {missing}." : summary;
        }
    }
    public string SuccessTooltip
    {
        get
        {
            var summary = $"{SuccessRate} ({FailedCenterings} failed)";
            var missing = CenteringAttempts - WindowsCentered - FailedCenterings;
            return missing > 0
                ? $"{summary}. {WindowsCentered} of {CenteringAttempts} attempts succeeded. Missing outcomes: {missing}."
                : summary;
        }
    }
    private IEnumerable<KeyValuePair<string, int>> RecordedApps => _stats.ApplicationCounts.Where(pair => pair.Value > 0);
    public bool HasStatistics => _stats.TotalCenteringAttempts > 0 || _stats.CenteringEvents.Count > 0 ||
        RecordedApps.Any() || _stats.SuccessfulCenterings > 0 || _stats.FailedCenterings > 0;
    public bool CanResetStatistics => _stats.ApplicationCounts.Count > 0 || HasStatistics ||
        _stats.SkippedDueToExclusions > 0 || _stats.LastCenteringTime != default;
    public string EmptyTopApplicationsMessage => HasStatistics || _localLastCentering is not null ||
        !string.IsNullOrWhiteSpace(PersistenceError)
        ? "No application counts available." : "No centering activity recorded yet.";
    public string AxisStart => TimelineData.FirstOrDefault()?.Label ?? "";
    public string AxisMiddle => TimelineData.ElementAtOrDefault(TimelineData.Count / 2)?.Label ?? "";
    public string AxisEnd => TimelineData.LastOrDefault()?.Label ?? "";
    public int CurrentBucket => TimelineData.Count > 0 && _selectedTimePeriod == TimePeriod.Today
        ? _clock.GetLocalNow().Hour : TimelineData.Count - 1;
    public int ManualCenterings => _stats.ManualCenteredWindows;
    internal int AutomaticCenterings => _stats.AutoCenteredWindows;
    public string SuccessRate => $"{_stats.SuccessRate:F1}%";
    public string AverageTime => $"{_stats.AverageResponseTime.TotalMilliseconds:F1} ms";
    public string? PersistenceError => _stats.PersistenceError;
    public string? TimelineError => _timelineError;
    public int FailedCenterings => _stats.FailedCenterings;
    private bool CanConfirmNoCenterings => string.IsNullOrWhiteSpace(PersistenceError) &&
        WindowsCentered == 0 && CenteringAttempts == FailedCenterings &&
        !RecordedApps.Any() &&
        !_stats.CenteringEvents.Any(entry => entry.WasSuccessful);

    public string LastCentering
    {
        get
        {
            if (_localLastCentering is not { } local) return CanConfirmNoCenterings ? "Never" : "Unknown";
            var today = _clock.GetLocalNow().Date;
            var calendar = CultureInfo.CurrentCulture.DateTimeFormat.Calendar;
            if (!SupportsDate(calendar, local) || !SupportsDate(calendar, today))
                return local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (local.Date == today) return StatisticsTime.Format(local);
            return calendar.GetEra(local) == calendar.GetEra(today) && calendar.GetYear(local) == calendar.GetYear(today)
                ? $"{local:MMM d}, {StatisticsTime.Format(local)}"
                : local.ToString("MMM d, yyyy");
        }
    }

    public string LastCenteringTooltip
    {
        get
        {
            if (_localLastCentering is not { } local)
                return CanConfirmNoCenterings ? "No windows centered yet." : "Last centering time unavailable.";
            return SupportsDate(CultureInfo.CurrentCulture.DateTimeFormat.Calendar, local)
                ? $"{local:MMM d, yyyy}, {StatisticsTime.Format(local)}"
                : local.ToString("yyyy-MM-dd, HH:mm", CultureInfo.InvariantCulture);
        }
    }

    private static bool SupportsDate(Calendar calendar, DateTime date) =>
        date >= calendar.MinSupportedDateTime && date <= calendar.MaxSupportedDateTime;

    internal DateTime? LastCenteringUtc
    {
        get
        {
            var time = _stats.LastCenteringTime;
            if (time == default) return null;
            return time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime();
        }
    }

    private DateTime? GetLocalLastCentering() => LastCenteringUtc is { } utc
        ? TimeZoneInfo.ConvertTimeFromUtc(utc, _clock.LocalTimeZone) : null;

    public List<AppStatistic> TopApplications
    {
        get
        {
            // Windows executable names can differ in casing across saved sessions.
            var counts = RecordedApps.AggregateBy(pair => pair.Key, 0L,
                (sum, pair) => sum + pair.Value, StringComparer.OrdinalIgnoreCase).ToList();
            var top = counts.OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).Take(10).ToList();
            var maximum = top.Count == 0 ? 0 : top[0].Value;
            var applications = top.Select(pair => new AppStatistic
            {
                AppName = ApplicationName.DisplayName(pair.Key),
                Executable = System.IO.Path.GetFileName(pair.Key).ToLowerInvariant(),
                Count = pair.Value, MaxCount = maximum
            }).ToList();
            // An app outside the top ten can trade places with one using the same label.
            var sharedNames = counts.Select(pair => pair.Key)
                .CountBy(ApplicationName.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Where(pair => pair.Value > 1).Select(pair => pair.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var app in applications)
            {
                if (sharedNames.Contains(app.AppName))
                    app.AppName = app.Executable;
            }
            return applications;
        }
    }

    internal Task PendingTimelineUpdate { get; private set; } = Task.CompletedTask;
    public void UpdateStats(CenteringStatistics newStats) => AdoptStats(newStats.Clone());

    // GetStats supplies an exclusive snapshot. External callers of UpdateStats retain ownership.
    internal void AdoptStats(CenteringStatistics ownedStats)
    {
        if (_disposed) return;
        var historyReset = ownedStats.ResetId != _stats.ResetId;
        var metricsWereVisible = CanShowMetrics;
        _stats = ownedStats;
        ReportAvailable = true;
        _localLastCentering = GetLocalLastCentering();
        // A hidden chart may contain placeholder zeros from unreadable history.
        var replaceTimeline = historyReset || (!metricsWereVisible && CanShowMetrics);
        PendingTimelineUpdate = _refresh.Update(_stats, _selectedTimePeriod, immediate: replaceTimeline);
        if (replaceTimeline || TimelineError is not null) ClearTimeline();
        OnPropertyChanged(null);
    }

    public Task LoadTimelineDataAsync(TimePeriod period)
    {
        if (_disposed) return Task.CompletedTask;
        if (!Enum.IsDefined(period)) throw new ArgumentOutOfRangeException(nameof(period));
        var changed = _selectedTimePeriod != period;
        _selectedTimePeriod = period;
        PendingTimelineUpdate = _refresh.Update(_stats, period, immediate: true);
        if (changed || TimelineError is not null) ClearTimeline();
        OnPropertyChanged(nameof(SelectedTimePeriod));
        return PendingTimelineUpdate;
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
        ClearTimeline();
        OnPropertyChanged(nameof(LastCentering));
        OnPropertyChanged(nameof(LastCenteringTooltip));
    }

    private void ClearTimeline()
    {
        TimelineData.Clear();
        if (_timelineError is not null)
        {
            _timelineError = null;
            OnPropertyChanged(nameof(TimelineError));
        }
        NotifyTimelineChanged();
    }

    private void PublishTimeline(List<TimelineDataPoint> points)
    {
        var times = points.Select(point => point.Time).ToHashSet();
        for (var i = TimelineData.Count - 1; i >= 0; i--)
            if (!times.Contains(TimelineData[i].Time)) TimelineData.RemoveAt(i);
        for (var i = 0; i < points.Count; i++)
        {
            if (i < TimelineData.Count && TimelineData[i].Time == points[i].Time)
                TimelineData[i].UpdateFrom(points[i]);
            else TimelineData.Insert(i, points[i]);
        }
        NotifyTimelineChanged();
    }

    private void NotifyTimelineChanged()
    {
        OnPropertyChanged(nameof(AxisStart));
        OnPropertyChanged(nameof(AxisMiddle));
        OnPropertyChanged(nameof(AxisEnd));
        OnPropertyChanged(nameof(ChartMaximum));
        OnPropertyChanged(nameof(TimelineSummary));
        OnPropertyChanged(nameof(ChartHelp));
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
    public string Executable { get; set; } = string.Empty;
    public long Count { get; set; }
    public long MaxCount { get; set; }
    public double ProgressPercentage => MaxCount > 0 ? Count * 100.0 / MaxCount : 0;
}
