using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using CenterStage.Core;
using CenterStage.Core.Services;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using WpfApplication = System.Windows.Application;
using WpfMessageBox = System.Windows.MessageBox;

namespace CenterStage.WPF.Views;

public partial class StatisticsPage : System.Windows.Controls.UserControl
{
    private StatisticsViewModel? _viewModel;
    private ICenteringService? _centeringService;
    private int _refreshQueued;
    private bool _resetPending;
    private TimePeriod _selectedPeriod;
    private readonly Services.StatisticsResetCommand _reset;

    public StatisticsPage() : this((WpfApplication.Current as App)?.StatisticsReset ?? new()) { }

    internal StatisticsPage(Services.StatisticsResetCommand reset)
    {
        _reset = reset;
        InitializeComponent();
        Loaded += StatisticsPage_Loaded;
        Unloaded += StatisticsPage_Unloaded;
    }

    private void StatisticsPage_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            ReleaseStatistics();
            _centeringService = (WpfApplication.Current as App)?.ServiceProvider?.GetService<ICenteringService>();
            var stats = _centeringService?.GetStats() ?? new CenteringStatistics();
            AttachViewModel(stats);
            if (_centeringService != null)
            {
                // Subscribe AFTER ViewModel is set (prevents race condition)
                _centeringService.StatisticsChanged += OnStatisticsChanged;
                _viewModel!.AdoptStats(_centeringService.GetStats());
            }
            SyncPeriodButtons(_selectedPeriod);
        }
        catch (Exception ex)
        {
            ReleaseStatistics();
            AttachViewModel(new CenteringStatistics());
            System.Diagnostics.Debug.WriteLine($"Failed to load statistics: {ex.Message}");
        }
    }

    private void AttachViewModel(CenteringStatistics stats)
    {
        _viewModel = new StatisticsViewModel(stats);
        DataContext = _viewModel;
        _ = _viewModel.LoadTimelineDataAsync(_selectedPeriod);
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
            if (IsLoaded && _viewModel != null && _centeringService != null)
                _viewModel.AdoptStats(_centeringService.GetStats());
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
        var confirmed = WpfMessageBox.Show(
            "Clear all centering history and application counts for this Windows account?",
            "Reset Statistics", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirmed == MessageBoxResult.Yes) await ResetConfirmedAsync(service.ResetStats);
    }

    internal async Task ResetConfirmedAsync(Action reset)
    {
        if (_resetPending) return;
        _resetPending = true;
        ResetButton.IsEnabled = false;
        ResetStatus.Text = "Clearing statistics…";
        Task? accepted = null;
        try
        {
            accepted = _reset.Start(reset);
            await accepted;
            ResetStatus.Text = "Statistics cleared.";
        }
        catch (Exception ex) { ResetStatus.Text = ex.Message; }
        finally
        {
            if (IsLoaded && accepted != null) _reset.Acknowledge(accepted);
            _resetPending = false;
            ResetButton.IsEnabled = true;
        }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = $"centerstage-stats-{DateTime.Now:yyyy-MM-dd}.csv",
                DefaultExt = ".csv"
            };
            if (dialog.ShowDialog() != true) return;
            File.WriteAllText(dialog.FileName, StatisticsExport.Format(_viewModel));
            WpfMessageBox.Show($"Statistics exported successfully to:\n{dialog.FileName}",
                "Export Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show($"Failed to export statistics:\n{ex.Message}",
                "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
