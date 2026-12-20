using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using CenterStage.Core.Settings;
using CenterStage.WPF.ViewModels;

namespace CenterStage.WPF.Views;
    /// <summary>
    /// Exclusions page for managing application exclusion list
    /// </summary>
    public partial class ExclusionsPage : System.Windows.Controls.UserControl
    {
        internal Func<IReadOnlyList<string>>? RunningAppsProvider { get; set; }
        private bool _addingFromPicker;
        private bool _refreshRequested;
        private bool _refreshInProgress;

        public ExclusionsPage()
        {
            InitializeComponent();
            ExclusionTextBox.TextChanged += (_, _) => RefreshAddButton();
            // The source may notify us before the filtered list has applied a change.
            ((INotifyCollectionChanged)ExclusionListBox.Items).CollectionChanged += (_, _) => UpdateRuleCount();
            Loaded += (_, _) => RequestRunningApps();
            Unloaded += (_, _) => _refreshRequested = false;
            DataContextChanged += (_, e) =>
            {
                if (e.OldValue is SettingsViewModel oldModel)
                    CollectionChangedEventManager.RemoveHandler(oldModel.ExcludedApplications, ExclusionsChanged);
                if (e.NewValue is SettingsViewModel newModel)
                    CollectionChangedEventManager.AddHandler(newModel.ExcludedApplications, ExclusionsChanged);
                RefreshAddButton();
                UpdateRuleCount();
                RequestRunningApps();
            };
        }

        private void ExclusionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            RefreshAddButton();
            UpdateRuleCount();
            RequestRunningApps();
        }

        private void UpdateRuleCount()
        {
            var total = (DataContext as SettingsViewModel)?.ExcludedApplications.Count ?? 0;
            var visible = ExclusionListBox.Items.Count;
            var filtering = !string.IsNullOrWhiteSpace(SearchTextBox.Text);
            var noun = total == 1 ? "rule" : "rules";
            RuleCountText.Text = filtering ? $"{visible} of {total} {noun}" : $"{total} {noun}";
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
                // Selecting an app saves a rule immediately. Stop offering the old list before yielding.
                RunningAppsComboBox.IsDropDownOpen = false;
                RunningAppsComboBox.IsEnabled = false;
                RunningAppsPrompt.Text = "Loading apps…";
                const string loading = "Loading running applications";
                RunningAppsComboBox.ToolTip = loading;
                System.Windows.Automation.AutomationProperties.SetHelpText(RefreshRunningAppsButton, loading);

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
                        RunningAppsComboBox.ItemsSource = available;
                    }
                    RunningAppsComboBox.IsEnabled = available.Length > 0;
                    RunningAppsPrompt.Text = error != null ? "Load failed. Refresh" :
                        available.Length == 0 ? "No apps to add" : "Pick a running app…";
                    var hint = error ?? (available.Length == 0
                        ? "No other running applications found" : "Choose an application to exclude it immediately");
                    RunningAppsComboBox.ToolTip = hint;
                    System.Windows.Automation.AutomationProperties.SetHelpText(RefreshRunningAppsButton,
                        available.Length == 0 ? hint : RefreshRunningAppsButton.ToolTip as string ?? string.Empty);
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
            if (_addingFromPicker || RunningAppsComboBox.SelectedItem is not string raw || DataContext is not SettingsViewModel model)
                return;
            _addingFromPicker = true;
            try
            {
                var name = ApplicationName.Normalize(raw);
                if (!ApplicationName.IsValid(raw))
                    ValidationHintText.Text = "Choose a valid executable name.";
                else if (model.ExcludedApplications.Contains(name, StringComparer.OrdinalIgnoreCase))
                    ValidationHintText.Text = $"{name} is already excluded.";
                else
                {
                    RefreshAddButton();
                    model.AddExclusion(name);
                    RevealAddedRule(model, name);
                }
            }
            finally
            {
                RunningAppsComboBox.SelectedIndex = -1;
                _addingFromPicker = false;
            }
        }

        private void ClearSearch_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            SearchTextBox.Clear();
            SearchTextBox.Focus();
        }

        private bool RevealAddedRule(SettingsViewModel model, string name)
        {
            if (!model.ExcludedApplications.Contains(name, StringComparer.OrdinalIgnoreCase)) return false;
            SearchTextBox.Clear();
            ExclusionListBox.SelectedItem = name;
            ExclusionListBox.ScrollIntoView(name);
            return true;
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

        private void ExclusionSearch_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != Key.Escape || SearchTextBox.Text.Length == 0) return;
            SearchTextBox.Clear();
            e.Handled = true;
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ExclusionListBox == null || DataContext == null) return;
            var view = CollectionViewSource.GetDefaultView(ExclusionListBox.ItemsSource);
            if (view == null) return;
            var searchText = SearchTextBox.Text.Trim();
            view.Filter = string.IsNullOrWhiteSpace(searchText)
                ? null
                : item => item is string appName &&
                    (appName.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                     ApplicationName.DisplayName(appName).Contains(searchText, StringComparison.OrdinalIgnoreCase));
            UpdateRuleCount();
        }

        private void AddExclusion_Click(object sender, System.Windows.RoutedEventArgs e) => AddExclusion();

        private void AddExclusion()
        {
            if (DataContext is not SettingsViewModel viewModel || !AddButton.IsEnabled) return;
            var appName = ApplicationName.Normalize(ExclusionTextBox.Text);
            viewModel.AddExclusion(appName);
            if (RevealAddedRule(viewModel, appName))
                ExclusionTextBox.Clear();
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
            if (DataContext is SettingsViewModel viewModel && ExclusionListBox.SelectedItem is string selectedApp)
                viewModel.RemoveExclusion(selectedApp);
        }
    }
