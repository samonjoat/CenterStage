using System;
using System.IO;
using System.Linq;
using System.Text;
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
        private TimePeriod _selectedPeriod;

        public StatisticsPage()
        {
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
                    _viewModel.UpdateStats(_centeringService.GetStats());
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
            // Early null checks (safe from any thread)
            if (_viewModel == null || _centeringService == null)
                return;

            // Update UI on UI thread
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    // Check if page is still loaded (must be done on UI thread)
                    if (this.IsLoaded && _viewModel != null && _centeringService != null)
                    {
                        var updatedStats = _centeringService.GetStats();
                        _viewModel.UpdateStats(updatedStats);
                    }
                }));
            }
            catch (System.Threading.Tasks.TaskCanceledException)
            {
                // Ignore - page was disposed during Dispatcher.Invoke
            }
            catch (Exception)
            {
                // Ignore any other exceptions (page might be disposing)
            }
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

        private void ResetStats_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Show confirmation dialog
                var result = System.Windows.MessageBox.Show(
                    "Are you sure you want to reset all statistics?\n\n" +
                    "This action cannot be undone. All centering history, " +
                    "application counts, and metrics will be permanently cleared.",
                    "Reset Statistics",
                    System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Warning,
                    System.Windows.MessageBoxResult.No);

                if (result == System.Windows.MessageBoxResult.Yes)
                {
                    // User confirmed - reset statistics
                    if (_centeringService != null)
                    {
                        _centeringService.ResetStats();

                        System.Windows.MessageBox.Show(
                            "All statistics have been reset successfully.",
                            "Reset Complete",
                            System.Windows.MessageBoxButton.OK,
                            System.Windows.MessageBoxImage.Information);
                    }
                    else
                    {
                        System.Windows.MessageBox.Show(
                            "Unable to reset statistics: Service not available.",
                            "Reset Error",
                            System.Windows.MessageBoxButton.OK,
                            System.Windows.MessageBoxImage.Error);
                    }
                }
                // If user clicked No, do nothing
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    $"Failed to reset statistics:\n{ex.Message}",
                    "Reset Error",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Error);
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
                    var csv = new StringBuilder();
                    csv.AppendLine(CsvRow.Format("Metric", "Value"));
                    csv.AppendLine(CsvRow.Format("Windows Centered", (_viewModel?.WindowsCentered ?? 0).ToString()));
                    csv.AppendLine(CsvRow.Format("Manual Centerings", (_viewModel?.ManualCenterings ?? 0).ToString()));
                    csv.AppendLine(CsvRow.Format("Success Rate", _viewModel?.SuccessRate ?? "0%"));
                    csv.AppendLine(CsvRow.Format("Average Time", _viewModel?.AverageTime ?? "0ms"));
                    csv.AppendLine();
                    csv.AppendLine(CsvRow.Format("Top Applications"));
                    csv.AppendLine(CsvRow.Format("App Name", "Count"));

                    if (_viewModel?.TopApplications != null)
                    {
                        foreach (var app in _viewModel.TopApplications)
                        {
                            csv.AppendLine(CsvRow.Format(app.AppName, app.Count.ToString()));
                        }
                    }

                    File.WriteAllText(saveFileDialog.FileName, csv.ToString());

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
