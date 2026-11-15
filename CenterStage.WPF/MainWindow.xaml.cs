using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Interop;
using Microsoft.Extensions.DependencyInjection;
using CenterStage.Core.Settings;
using CenterStage.Core.Services;
using CenterStage.Core.Monitoring;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using CenterStage.WPF.Services;

namespace CenterStage.WPF
{
    public partial class MainWindow : Window
    {
        static MainWindow()
        {
            // Reject a programmatic maximize request before WPF starts its native
            // state transition. Reversing it inside OnStateChanged is reentrant.
            WindowStateProperty.OverrideMetadata(typeof(MainWindow), new FrameworkPropertyMetadata(
                System.Windows.WindowState.Normal, null,
                (_, value) => (System.Windows.WindowState)value == System.Windows.WindowState.Maximized
                    ? System.Windows.WindowState.Normal : value));
        }

        private readonly ISettingsService? _settingsService;
        private readonly IThemeService? _themeService;
        private readonly IWindowMonitor? _monitor;
        private SettingsViewModel? _viewModel;
        private ThemeDispatcherSubscription? _themeSubscription;
        private HwndSource? _fixedSizeSource;
        private bool _isSidebarCollapsed;
        private System.Windows.Controls.UserControl? _currentPage;
        private System.Windows.Controls.Button? _activeNavButton;

        // Cached brushes for navigation selection (performance optimization)
        private System.Windows.Media.Brush? _navSelectedBrush;
        private System.Windows.Media.Brush? _navSelectedTextBrush;
        private System.Windows.Media.Brush? _textPrimaryBrush;

        // Cached page instances for instant navigation (performance optimization)
        private GeneralSettingsPage? _generalSettingsPage;
        private ExclusionsPage? _exclusionsPage;
        private DiagnosticsPage? _diagnosticsPage;
        private AboutPage? _aboutPage;

        public MainWindow(ISettingsService settingsService, IThemeService themeService, IWindowMonitor? monitor = null)
        {
            InitializeComponent();
            WindowFrameAppearance.Configure(this);

            if (System.ComponentModel.DesignerProperties.GetIsInDesignMode(this))
            {
                // In design mode, don't load services
                return;
            }

            _settingsService = settingsService;
            _themeService = themeService;
            _monitor = monitor;
            if (_settingsService == null)
            {
                System.Windows.MessageBox.Show("Error: Settings service not found.", "Fatal Error", MessageBoxButton.OK, MessageBoxImage.Error);
                System.Windows.Application.Current.Shutdown();
                return;
            }
            if (_themeService == null)
            {
                System.Windows.MessageBox.Show("Error: Theme service not found.", "Fatal Error", MessageBoxButton.OK, MessageBoxImage.Error);
                System.Windows.Application.Current.Shutdown();
                return;
            }

            LoadSettings();

            RefreshNavigationBrushes();

            // Load sidebar state from settings and apply initial UI state
            var currentSettings = _settingsService!.LoadSettings();
            _isSidebarCollapsed = currentSettings.IsSidebarCollapsed;
            ApplySidebarState();

            // Pre-initialize all pages during startup for instant navigation
            InitializePages();

            // Navigate to General Settings on startup
            NavigateToGeneralSettings();
            _themeSubscription = new ThemeDispatcherSubscription(_themeService, Dispatcher, RefreshThemeNavigation,
                ex => System.Diagnostics.Debug.WriteLine($"Could not refresh window theme: {ex.Message}"), DispatcherPriority.Render);
            _themeSubscription.RequestRefresh();
        }

        /// <summary>
        /// Pre-initialize all pages during window startup to eliminate first-click delays
        /// </summary>
        private void InitializePages()
        {
            // Create all pages upfront so navigation is instant
            _generalSettingsPage = new GeneralSettingsPage();
            _exclusionsPage = new ExclusionsPage();
            _diagnosticsPage = new DiagnosticsPage();
            _aboutPage = new AboutPage();

            // Set DataContext for pages that need SettingsViewModel
            _generalSettingsPage.DataContext = _viewModel;
            _exclusionsPage.DataContext = _viewModel;
            _aboutPage.DataContext = _viewModel;
            _diagnosticsPage.DataContext = _viewModel;
            // StatisticsPage and DebugLogsPage manage their own view-model lifetimes.
        }

        private void LoadSettings()
        {
            var currentSettings = _settingsService!.LoadSettings();
            _viewModel = new SettingsViewModel(currentSettings.Clone(), _settingsService, _themeService!, _monitor);
            this.DataContext = _viewModel;
        }

        private void RefreshNavigationBrushes()
        {
            _navSelectedBrush = (System.Windows.Media.Brush)FindResource("Nav.Selected");
            _navSelectedTextBrush = (System.Windows.Media.Brush)FindResource("Nav.Selected.Text");
            _textPrimaryBrush = (System.Windows.Media.Brush)FindResource("Text.Primary");
        }

        private void ApplyNavButtonActiveState(System.Windows.Controls.Button button)
        {
            if (_navSelectedBrush == null || _navSelectedTextBrush == null)
            {
                return;
            }

            button.Resources["BtnHover"] = _navSelectedBrush;
            button.Resources["BtnPressed"] = _navSelectedBrush;
            button.Resources["BtnBg"] = _navSelectedBrush;
            button.Background = _navSelectedBrush;
            SetButtonForeground(button, _navSelectedTextBrush);
        }

        private void ApplyNavButtonInactiveState(System.Windows.Controls.Button button)
        {
            button.Resources.Remove("BtnHover");
            button.Resources.Remove("BtnPressed");
            button.Resources.Remove("BtnBg");
            button.Background = System.Windows.Media.Brushes.Transparent;
            if (_textPrimaryBrush != null)
            {
                SetButtonForeground(button, _textPrimaryBrush);
            }
        }

        private void RefreshThemeNavigation()
        {
            RefreshNavigationBrushes();

            var navButtons = new[] { GeneralNavButton, ExclusionsNavButton, AboutNavButton, DiagnosticsNavButton };
            foreach (var button in navButtons)
            {
                if (button == null)
                {
                    continue;
                }

                if (button == _activeNavButton)
                {
                    ApplyNavButtonActiveState(button);
                    continue;
                }

                ApplyNavButtonInactiveState(button);
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _fixedSizeSource?.RemoveHook(FixedSizeMessage);
            _themeSubscription?.Dispose();

            // Clean up cached pages
            _viewModel?.Dispose();
            _generalSettingsPage = null;
            _exclusionsPage = null;
            _diagnosticsPage = null;
            _aboutPage = null;

            base.OnClosed(e);
        }

        /// <summary>
        /// Navigate to a specific page with instant visual feedback
        /// </summary>
        public void NavigateToPage(System.Windows.Controls.UserControl page, System.Windows.Controls.Button navButton)
        {
            // Skip if already on this page
            if (_currentPage == page && _activeNavButton == navButton)
            {
                return;
            }

            // PHASE 1: Instant visual feedback (update button states immediately)
            if (_navSelectedBrush == null || _navSelectedTextBrush == null || _textPrimaryBrush == null)
            {
                RefreshNavigationBrushes();
            }

            if (_activeNavButton != null)
            {
                ApplyNavButtonInactiveState(_activeNavButton);
            }

            _activeNavButton = navButton;
            ApplyNavButtonActiveState(_activeNavButton);

            // PHASE 2: Instant page navigation (pages are pre-initialized, so this is instant)
            PageContent.Content = page;
            _currentPage = page;
        }

        /// <summary>
        /// Sets the foreground color of all TextBlock and PackIcon elements within a button
        /// </summary>
        private void SetButtonForeground(System.Windows.Controls.Button button, System.Windows.Media.Brush foreground)
        {
            if (button.Content is Grid grid)
            {
                foreach (var child in grid.Children)
                {
                    if (child is TextBlock textBlock)
                    {
                        textBlock.Foreground = foreground;
                    }
                    else if (child is MaterialDesignThemes.Wpf.PackIcon icon)
                    {
                        icon.Foreground = foreground;
                    }
                }
            }
        }

        /// <summary>
        /// Navigate to General Settings page (public for SystemTrayManager)
        /// </summary>
        public void NavigateToGeneralSettings()
        {
            NavigateToPage(_generalSettingsPage!, GeneralNavButton);
        }

        private void NavigateToGeneralSettings_Click(object sender, RoutedEventArgs e)
        {
            NavigateToGeneralSettings();
        }

        private void NavigateToExclusions_Click(object sender, RoutedEventArgs e)
        {
            NavigateToPage(_exclusionsPage!, ExclusionsNavButton);
        }

        private void NavigateToDiagnostics_Click(object sender, RoutedEventArgs e)
        {
            NavigateToPage(_diagnosticsPage!, DiagnosticsNavButton);
        }

        private void NavigateToAbout_Click(object sender, RoutedEventArgs e)
        {
            NavigateToPage(_aboutPage!, AboutNavButton);
        }

        private void ApplySidebarState()
        {
            var navigationAction = _isSidebarCollapsed ? "Expand navigation" : "Collapse navigation";
            System.Windows.Automation.AutomationProperties.SetName(ToggleSidebarButton, navigationAction);
            ToggleSidebarButton.ToolTip = navigationAction;
            // Switch toggle icon based on state
            ToggleIcon.Kind = _isSidebarCollapsed
                ? MaterialDesignThemes.Wpf.PackIconKind.ChevronDoubleLeft
                : MaterialDesignThemes.Wpf.PackIconKind.ChevronDoubleRight;

            // Show/hide labels (sidebar width will auto-adjust with Width="Auto")
            var visibility = _isSidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
            MenuLabel.Visibility = visibility;
            GeneralLabel.Visibility = visibility;
            ExclusionsLabel.Visibility = visibility;
            DiagnosticsLabel.Visibility = visibility;
            AboutLabel.Visibility = visibility;
        }

        private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
        {
            _isSidebarCollapsed = !_isSidebarCollapsed;

            // Apply the new state to UI
            ApplySidebarState();

            // Save the sidebar state to settings
            try { _settingsService!.UpdateSettings(settings => settings.IsSidebarCollapsed = _isSidebarCollapsed); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                _isSidebarCollapsed = _settingsService!.LoadSettings().IsSidebarCollapsed;
                ApplySidebarState();
                System.Windows.MessageBox.Show($"Sidebar preference was not saved: {ex.Message}", "Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // Title Bar Event Handlers
        private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ClickCount > 1) { e.Handled = true; return; }
            if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
            {
                // Single click to drag
                this.DragMove();
            }
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel?.MinimizeToTray == true) Hide();
            else WindowState = System.Windows.WindowState.Minimized;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _fixedSizeSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            _fixedSizeSource?.AddHook(FixedSizeMessage);
        }

        private IntPtr FixedSizeMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Keep native caption double-click/system commands consistent with
            // CanMinimize and the equal minimum/maximum size contract.
            if ((message == 0x112 && (wParam.ToInt64() & 0xFFF0) == 0xF030) ||
                (message == 0xA3 && wParam.ToInt64() == 2)) handled = true;
            return IntPtr.Zero;
        }

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (WindowState == System.Windows.WindowState.Minimized && _viewModel?.MinimizeToTray == true)
                Hide();
        }
    }
}
