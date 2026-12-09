using System;
using System.IO;
using System.Linq;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using Microsoft.Extensions.DependencyInjection;
using CenterStage.Core.Services;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Models;

namespace CenterStage.WPF.Views
{
    /// <summary>
    /// Statistics page displaying usage metrics and analytics with real-time updates
    /// </summary>
    public partial class StatisticsPage : System.Windows.Controls.UserControl
    {
        private StatisticsViewModel? _viewModel;
        private ICenteringService? _centeringService;
        private int _refreshQueued;
        private bool _resetPending;
        private TimePeriod _selectedPeriod;

        private readonly Services.StatisticsResetCommand _reset;
        public StatisticsPage() : this((System.Windows.Application.Current as App)?.StatisticsReset ?? new()) { }

        internal StatisticsPage(Services.StatisticsResetCommand reset)
        {
            _reset = reset;
            InitializeComponent();

            // Subscribe to Loaded/Unloaded events for event management
            this.Loaded += StatisticsPage_Loaded;
            this.Unloaded += StatisticsPage_Unloaded;
        }

        private void StatisticsPage_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                ReleaseStatistics();
                // Get service from DI container
                var app = System.Windows.Application.Current as App;
                _centeringService = app?.ServiceProvider?.GetService<ICenteringService>();

                if (_centeringService != null)
                {
                    // Load initial stats
                    var stats = _centeringService.GetStats();
                    _viewModel = new StatisticsViewModel(stats);
                    DataContext = _viewModel;

                    // Load initial timeline data (Today by default)
                    _ = _viewModel.LoadTimelineDataAsync(_selectedPeriod);

                    // Subscribe to statistics changes AFTER ViewModel is set (prevents race condition)
                    _centeringService.StatisticsChanged += OnStatisticsChanged;
                    _viewModel.AdoptStats(_centeringService.GetStats());
                }
                else
                {
                    // Fallback: empty stats
                    _viewModel = new StatisticsViewModel(new CenterStage.Core.CenteringStatistics());
                    DataContext = _viewModel;
                    _ = _viewModel.LoadTimelineDataAsync(_selectedPeriod);
                }

                TodayButton.IsChecked = _selectedPeriod == TimePeriod.Today;
                WeekButton.IsChecked = _selectedPeriod == TimePeriod.Week;
                MonthButton.IsChecked = _selectedPeriod == TimePeriod.Month;
            }
            catch (Exception ex)
            {
                ReleaseStatistics();
                _viewModel = new StatisticsViewModel(new CenterStage.Core.CenteringStatistics());
                DataContext = _viewModel;
                _ = _viewModel.LoadTimelineDataAsync(_selectedPeriod);
                System.Diagnostics.Debug.WriteLine($"Failed to load statistics: {ex.Message}");
            }
        }

        private void StatisticsPage_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_viewModel != null) _selectedPeriod = _viewModel.SelectedTimePeriod;
            ReleaseStatistics();
            DataContext = null;
        }

        private void ReleaseStatistics()
        {
            // Unsubscribe from event when page unloads (prevents memory leaks)
            if (_centeringService != null)
            {
                _centeringService.StatisticsChanged -= OnStatisticsChanged;
            }
            _centeringService = null;
            _viewModel?.Dispose();
            _viewModel = null;
        }

        private void OnStatisticsChanged(object? sender, EventArgs e)
        {
            if (Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref _refreshQueued, 1) != 0) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Volatile.Write(ref _refreshQueued, 0);
                if (IsLoaded && _viewModel != null && _centeringService != null)
                    _viewModel.AdoptStats(_centeringService.GetStats());
            }));
        }

        private void TimePeriodButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not ToggleButton clickedButton || _viewModel == null)
                return;

            // Uncheck other buttons (radio button behavior)
            TodayButton.IsChecked = false;
            WeekButton.IsChecked = false;
            MonthButton.IsChecked = false;

            // Check the clicked button
            clickedButton.IsChecked = true;

            // Update the selected time period
            if (clickedButton == TodayButton)
            {
                _viewModel.SelectedTimePeriod = Models.TimePeriod.Today;
            }
            else if (clickedButton == WeekButton)
            {
                _viewModel.SelectedTimePeriod = Models.TimePeriod.Week;
            }
            else if (clickedButton == MonthButton)
            {
                _viewModel.SelectedTimePeriod = Models.TimePeriod.Month;
            }
        }

        private async void ResetStats_Click(object sender, RoutedEventArgs e)
        {
            if (_resetPending || _centeringService is not { } service) return;
            var confirmed = System.Windows.MessageBox.Show(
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
                var saveFileDialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                    FileName = $"centerstage-stats-{DateTime.Now:yyyy-MM-dd}.csv",
                    DefaultExt = ".csv"
                };

                if (saveFileDialog.ShowDialog() == true)
                {
                    File.WriteAllText(saveFileDialog.FileName, StatisticsExport.Format(_viewModel));

                    System.Windows.MessageBox.Show(
                        $"Statistics exported successfully to:\n{saveFileDialog.FileName}",
                        "Export Complete",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    $"Failed to export statistics:\n{ex.Message}",
                    "Export Error",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Error);
            }
        }
    }
}
