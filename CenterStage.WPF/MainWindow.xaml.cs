using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Services;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using MaterialDesignThemes.Wpf;
using WpfApplication = System.Windows.Application;
using WpfButton = System.Windows.Controls.Button;
using WpfMessageBox = System.Windows.MessageBox;
using WpfUserControl = System.Windows.Controls.UserControl;
using WpfWindowState = System.Windows.WindowState;

namespace CenterStage.WPF;

public partial class MainWindow : Window
{
    static MainWindow()
    {
        // Reject a programmatic maximize request before WPF starts its native
        // state transition. Reversing it inside OnStateChanged is reentrant.
        WindowStateProperty.OverrideMetadata(typeof(MainWindow), new FrameworkPropertyMetadata(
            WpfWindowState.Normal, null,
            (_, value) => (WpfWindowState)value == WpfWindowState.Maximized ? WpfWindowState.Normal : value));
    }

    private readonly ISettingsService? _settingsService;
    private SettingsViewModel? _viewModel;
    private HwndSource? _fixedSizeSource;
    private bool _isSidebarCollapsed;
    private WpfUserControl? _currentPage;
    private WpfButton? _activeNavButton;
    private GeneralSettingsPage? _generalSettingsPage;
    private ExclusionsPage? _exclusionsPage;
    private DiagnosticsPage? _diagnosticsPage;
    private AboutPage? _aboutPage;

    public MainWindow(ISettingsService settingsService, IThemeService themeService, IWindowMonitor? monitor = null)
    {
        InitializeComponent();
        WindowFrameAppearance.Configure(this);
        if (DesignerProperties.GetIsInDesignMode(this)) return;

        if (settingsService == null || themeService == null)
        {
            var missing = settingsService == null ? "Settings" : "Theme";
            WpfMessageBox.Show($"Error: {missing} service not found.", "Fatal Error", MessageBoxButton.OK, MessageBoxImage.Error);
            WpfApplication.Current.Shutdown();
            return;
        }

        _settingsService = settingsService;
        _viewModel = new SettingsViewModel(settingsService, themeService, monitor);
        DataContext = _viewModel;

        _isSidebarCollapsed = _viewModel.IsSidebarCollapsed;
        ApplySidebarState();

        _generalSettingsPage = new GeneralSettingsPage { DataContext = _viewModel };
        _exclusionsPage = new ExclusionsPage { DataContext = _viewModel };
        _diagnosticsPage = new DiagnosticsPage { DataContext = _viewModel };
        _aboutPage = new AboutPage { DataContext = _viewModel };

        NavigateToGeneralSettings();
    }

    protected override void OnClosed(EventArgs e)
    {
        _fixedSizeSource?.RemoveHook(FixedSizeMessage);
        _viewModel?.Dispose();
        _generalSettingsPage = null;
        _exclusionsPage = null;
        _diagnosticsPage = null;
        _aboutPage = null;
        base.OnClosed(e);
    }

    public void NavigateToPage(WpfUserControl page, WpfButton navButton)
    {
        if (_currentPage == page && _activeNavButton == navButton) return;
        if (_activeNavButton != null) _activeNavButton.Tag = null;
        _activeNavButton = navButton;
        _activeNavButton.Tag = "Active";
        Helpers.StatusAnnouncement.SetEnabled(WindowSaveErrorText, page is not ExclusionsPage);
        PageContent.Content = page;
        _currentPage = page;
    }

    public void NavigateToGeneralSettings() => NavigateToPage(_generalSettingsPage!, GeneralNavButton);
    private void NavigateToGeneralSettings_Click(object sender, RoutedEventArgs e) => NavigateToGeneralSettings();
    private void NavigateToExclusions_Click(object sender, RoutedEventArgs e) => NavigateToPage(_exclusionsPage!, ExclusionsNavButton);
    private void NavigateToDiagnostics_Click(object sender, RoutedEventArgs e) => NavigateToPage(_diagnosticsPage!, DiagnosticsNavButton);
    private void NavigateToAbout_Click(object sender, RoutedEventArgs e) => NavigateToPage(_aboutPage!, AboutNavButton);

    private void ApplySidebarState()
    {
        var navigationAction = _isSidebarCollapsed ? "Expand navigation" : "Collapse navigation";
        AutomationProperties.SetName(ToggleSidebarButton, navigationAction);
        ToggleSidebarButton.ToolTip = navigationAction;
        ToggleIcon.Kind = _isSidebarCollapsed ? PackIconKind.ChevronDoubleRight : PackIconKind.ChevronDoubleLeft;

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
        ApplySidebarState();

        try { _settingsService!.UpdateSettings(settings => settings.IsSidebarCollapsed = _isSidebarCollapsed); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            _isSidebarCollapsed = _settingsService!.LoadSettings().IsSidebarCollapsed;
            ApplySidebarState();
            WpfMessageBox.Show($"Sidebar preference was not saved: {ex.Message}", "Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1) { e.Handled = true; return; }
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel?.MinimizeToTray == true) Hide();
        else WindowState = WpfWindowState.Minimized;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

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
        if (WindowState == WpfWindowState.Minimized && _viewModel?.MinimizeToTray == true) Hide();
    }
}
