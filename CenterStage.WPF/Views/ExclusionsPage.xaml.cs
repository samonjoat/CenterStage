using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Data;
using CenterStage.WPF.ViewModels;
using CenterStage.Core.Settings;
using System.Windows.Input;
using System.Windows.Threading;

namespace CenterStage.WPF.Views
{
    /// <summary>
    /// Exclusions page for managing application exclusion list
    /// </summary>
    public partial class ExclusionsPage : System.Windows.Controls.UserControl
    {
        internal Func<IReadOnlyList<string>>? RunningAppsProvider { get; set; }
        private bool _refreshRequested;
        private bool _refreshInProgress;

        public ExclusionsPage()
        {
            InitializeComponent();
            ExclusionTextBox.TextChanged += (_, _) =>
            {
                if (RunningAppsComboBox.SelectedItem is string selected && selected != ExclusionTextBox.Text)
                    RunningAppsComboBox.SelectedIndex = -1;
                RefreshAddButton();
            };
            Loaded += (_, _) => RequestRunningApps();
            Unloaded += (_, _) => _refreshRequested = false;
            DataContextChanged += (_, e) =>
            {
                if (e.OldValue is SettingsViewModel oldModel)
                    CollectionChangedEventManager.RemoveHandler(oldModel.ExcludedApplications, ExclusionsChanged);
                if (e.NewValue is SettingsViewModel newModel)
                    CollectionChangedEventManager.AddHandler(newModel.ExcludedApplications, ExclusionsChanged);
                RefreshAddButton();
                RequestRunningApps();
            };
        }

        private void ExclusionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            RefreshAddButton();
            RequestRunningApps();
        }

        private void RefreshAddButton()
        {
            var raw = ExclusionTextBox.Text;
            var name = ApplicationName.Normalize(raw);
            string hint = string.Empty;
            if (name.Length > 0 && !ApplicationName.IsValid(raw))
                hint = "Enter an executable name only, such as notepad.exe (no folder paths or wildcards).";
            else if (DataContext is SettingsViewModel model && model.ExcludedApplications.Contains(name, StringComparer.OrdinalIgnoreCase))
                hint = $"{name} is already excluded.";
            ValidationHintText.Text = hint;
            AddButton.IsEnabled = DataContext is SettingsViewModel && name.Length > 0 && hint.Length == 0;
        }

        private void RefreshRunningApps_Click(object sender, System.Windows.RoutedEventArgs e) => RequestRunningApps();

        private async void RequestRunningApps()
        {
            if (!IsLoaded) return;
            _refreshRequested = true;
            if (_refreshInProgress) return;
            _refreshInProgress = true;
            try
            {
                // A settings change can reset and then repopulate the collection in one UI turn.
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                while (_refreshRequested && IsLoaded)
                {
                    _refreshRequested = false;
                    var provider = RunningAppsProvider ?? GetRunningApps;
                    IReadOnlyList<string> names;
                    string? error = null;
                    try
                    {
                        names = await Task.Run(provider);
                    }
                    catch (Exception)
                    {
                        names = [];
                        error = "Could not load running applications. Select Refresh to try again.";
                    }
                    if (!IsLoaded || _refreshRequested) continue;
                    var excluded = (DataContext as SettingsViewModel)?.ExcludedApplications;
                    var available = names.Where(ApplicationName.IsValid).Select(ApplicationName.Normalize)
                        .Except(excluded?.AsEnumerable() ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase)
                        .Order(StringComparer.OrdinalIgnoreCase).ToArray();
                    if (!RunningAppsComboBox.Items.Cast<string>().SequenceEqual(available))
                    {
                        var selected = RunningAppsComboBox.SelectedItem as string;
                        RunningAppsComboBox.ItemsSource = available;
                        if (selected != null && available.Contains(selected))
                            RunningAppsComboBox.SelectedItem = selected;
                    }
                    RunningAppsComboBox.IsEnabled = available.Length > 0;
                    RunningAppsComboBox.ToolTip = error ?? (available.Length == 0
                        ? "No other running applications found" : "Choose an application to fill in its executable name");
                }
            }
            finally { _refreshInProgress = false; }
        }

        private static IReadOnlyList<string> GetRunningApps()
        {
            var names = new List<string>();
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    try
                    {
                        if (process.Id != Environment.ProcessId && process.MainWindowHandle != IntPtr.Zero)
                            names.Add(process.ProcessName);
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                    {
                        // The process may have closed or may deny access.
                    }
                }
            }
            return names;
        }

        private void RunningApps_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RunningAppsComboBox.SelectedItem is string name)
                ExclusionTextBox.Text = name;
        }

        private void ExclusionListBox_SizeChanged(object sender, System.Windows.SizeChangedEventArgs e)
        {
            var list = (System.Windows.Controls.ListBox)sender;
            var frame = ExclusionListFrame;
            // Border rounds its own paint, not its child. Contain both the list's
            // background and selected rows without changing layout or row targets.
            list.Clip = new System.Windows.Media.RectangleGeometry(new System.Windows.Rect(e.NewSize),
                Math.Max(0, frame.CornerRadius.TopLeft - frame.BorderThickness.Left),
                Math.Max(0, frame.CornerRadius.TopLeft - frame.BorderThickness.Top));
        }

        private void SearchTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != Key.Escape || SearchTextBox.Text.Length == 0) return;
            SearchTextBox.Clear();
            e.Handled = true;
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ExclusionListBox == null || DataContext == null) return;

            var searchText = SearchTextBox.Text.Trim();

            // Get the collection view for filtering
            var view = CollectionViewSource.GetDefaultView(ExclusionListBox.ItemsSource);

            if (view != null)
            {
                if (string.IsNullOrWhiteSpace(searchText))
                {
                    // Clear filter if search is empty
                    view.Filter = null;
                }
                else
                {
                    // Apply filter to show only matching items
                    view.Filter = item =>
                    {
                        if (item is string appName)
                        {
                            return appName.Contains(searchText, StringComparison.OrdinalIgnoreCase);
                        }
                        return false;
                    };
                }
            }
        }

        private void AddExclusion_Click(object sender, System.Windows.RoutedEventArgs e)
            => AddExclusion();

        private void AddExclusion()
        {
            var viewModel = DataContext as SettingsViewModel;
            if (viewModel == null) return;

            var appName = ApplicationName.Normalize(ExclusionTextBox.Text);
            if (AddButton.IsEnabled)
            {
                viewModel.AddExclusion(appName);
                if (viewModel.ExcludedApplications.Contains(appName, StringComparer.OrdinalIgnoreCase))
                    ExclusionTextBox.Clear();
            }
        }

        private void ExclusionTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            // An explicit invalid submission also uses the existing accessible save-status channel.
            var raw = ExclusionTextBox.Text;
            if (!string.IsNullOrWhiteSpace(raw) && !ApplicationName.IsValid(raw) && DataContext is SettingsViewModel model)
                model.AddExclusion(raw);
            else
                AddExclusion();
            e.Handled = true;
        }

        private void ExclusionListBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != Key.Delete || ExclusionListBox.SelectedItem is not string name || DataContext is not SettingsViewModel model) return;
            model.RemoveExclusion(name); e.Handled = true;
        }

        private void RemoveExclusion_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            var viewModel = DataContext as SettingsViewModel;
            if (viewModel == null) return;

            if (ExclusionListBox.SelectedItem is string selectedApp)
            {
                viewModel.RemoveExclusion(selectedApp);
            }
        }
    }
}
