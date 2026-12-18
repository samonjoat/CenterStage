using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using CenterStage.Core;
using CenterStage.Core.Services;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using WpfApplication = System.Windows.Application;

namespace CenterStage.WPF.Views;

public partial class StatisticsPage : System.Windows.Controls.UserControl
{
    private StatisticsViewModel? _viewModel;
    private readonly ICenteringService? _injectedService;
    private ICenteringService? _centeringService;
    private int _refreshQueued;
    private bool _resetPending;
    private TimePeriod _selectedPeriod;
    private readonly Services.StatisticsResetCommand _reset;

    public StatisticsPage() : this((WpfApplication.Current as App)?.StatisticsReset ?? new()) { }

    internal StatisticsPage(Services.StatisticsResetCommand reset, ICenteringService? service = null)
    {
        _reset = reset;
        _injectedService = service;
        InitializeComponent();
        Loaded += StatisticsPage_Loaded;
        Unloaded += StatisticsPage_Unloaded;
    }

    private void StatisticsPage_Loaded(object sender, RoutedEventArgs e)
    {
        // A replacement settings window shares the command, not the original page.
        if (!_resetPending && _reset.Unacknowledged is { } existing)
            _ = ObserveResetAsync(() => existing);
        try
        {
            ReleaseStatistics();
            _centeringService = _injectedService ?? (WpfApplication.Current as App)?.ServiceProvider?.GetService<ICenteringService>();
            if (_centeringService == null)
            {
                ShowUnavailable();
                return;
            }
            AttachViewModel(_centeringService.GetStats());
            _centeringService.StatisticsChanged += OnStatisticsChanged;
            RefreshReport(_centeringService);
            SyncPeriodButtons(_selectedPeriod);
        }
        catch (Exception ex)
        {
            ShowUnavailable();
            System.Diagnostics.Debug.WriteLine($"Failed to load statistics: {ex.Message}");
        }
    }

    private void ShowUnavailable()
    {
        if (_viewModel != null) _selectedPeriod = _viewModel.SelectedTimePeriod;
        ReleaseStatistics();
        AttachViewModel(new CenteringStatistics { PersistenceError = "Statistics unavailable. Reopen Statistics to retry." }, available: false);
        SyncPeriodButtons(_selectedPeriod);
    }

    private void AttachViewModel(CenteringStatistics stats, bool available = true)
    {
        _viewModel = new StatisticsViewModel(stats) { ReportAvailable = available };
        UpdateExportAvailability();
        DataContext = _viewModel;
        _ = _viewModel.LoadTimelineDataAsync(_selectedPeriod);
    }

    private void RefreshReport(ICenteringService service)
    {
        _viewModel!.AdoptStats(service.GetStats());
        UpdateExportAvailability();
    }

    private void UpdateExportAvailability()
    {
        // A read error can return an empty snapshot rather than throwing. CSV omits the warning.
        var emptyWithWarning = _viewModel is { HasStatistics: false } report &&
            !string.IsNullOrWhiteSpace(report.PersistenceError);
        ExportButton.IsEnabled = !_resetPending && _viewModel?.ReportAvailable != false && !emptyWithWarning;
    }

    private void SyncPeriodButtons(TimePeriod period)
    {
        TodayButton.IsChecked = period == TimePeriod.Today;
        WeekButton.IsChecked = period == TimePeriod.Week;
        MonthButton.IsChecked = period == TimePeriod.Month;
    }

    private void StatisticsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel != null) _selectedPeriod = _viewModel.SelectedTimePeriod;
        ReleaseStatistics();
        DataContext = null;
    }

    private void ReleaseStatistics()
    {
        if (_centeringService != null) _centeringService.StatisticsChanged -= OnStatisticsChanged;
        _centeringService = null;
        _viewModel?.Dispose();
        _viewModel = null;
    }

    private void OnStatisticsChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref _refreshQueued, 1) != 0) return;
        Dispatcher.BeginInvoke(() =>
        {
            Volatile.Write(ref _refreshQueued, 0);
            if (!IsLoaded || _viewModel == null || _centeringService == null) return;
            try { RefreshReport(_centeringService); }
            catch (Exception ex)
            {
                ShowUnavailable();
                System.Diagnostics.Debug.WriteLine($"Failed to refresh statistics: {ex.Message}");
            }
        });
    }

    private void TimePeriodButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton clicked || _viewModel == null) return;
        var period = clicked == TodayButton ? TimePeriod.Today
            : clicked == WeekButton ? TimePeriod.Week
            : TimePeriod.Month;
        SyncPeriodButtons(period);
        _viewModel.SelectedTimePeriod = period;
    }

    private async void ResetStats_Click(object sender, RoutedEventArgs e)
    {
        if (_resetPending || _centeringService is not { } service) return;
        if (AppDialog.Confirm(Window.GetWindow(this), "Reset statistics?",
            "This clears all centering history and application counts for this Windows account, across every period.",
            "Reset statistics") && IsLoaded && service == _centeringService)
            await ResetConfirmedAsync(service.ResetStats);
    }

    internal Task ResetConfirmedAsync(Action reset) => ObserveResetAsync(() => _reset.Start(reset));

    private async Task ObserveResetAsync(Func<Task> accept)
    {
        if (_resetPending) return;
        _resetPending = true;
        ExportButton.IsEnabled = ResetHost.IsEnabled = false;
        ResetStatus.Text = "Clearing statistics…";
        Task? accepted = null;
        try
        {
            accepted = accept();
            await accepted;
            ResetStatus.Text = "Statistics cleared.";
        }
        catch (Exception ex) { ResetStatus.Text = ex.Message; }
        finally
        {
            if (IsLoaded && accepted != null) _reset.Acknowledge(accepted);
            _resetPending = false;
            ResetHost.IsEnabled = true;
            UpdateExportAvailability();
        }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ResetStatus.Text = "";
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = $"centerstage-stats-{DateTime.Now:yyyy-MM-dd}.csv",
                DefaultExt = ".csv"
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            if (!IsLoaded || !ExportButton.IsEnabled || _viewModel == null) return;
            File.WriteAllText(dialog.FileName, StatisticsExport.Format(_viewModel));
            ResetStatus.Text = "CSV saved.";
        }
        catch (Exception ex)
        {
            AppDialog.Error(Window.GetWindow(this), "Could not save the CSV",
                "Choose a writable folder and make sure the file is not open in another app.", ex.Message);
        }
    }
}
