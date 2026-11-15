using CenterStage.Core.Services;
using MaterialDesignThemes.Wpf;
using Microsoft.Extensions.Logging;
using System.Windows;
using System.Windows.Threading;
using System.ComponentModel;
using WpfApplication = System.Windows.Application;

namespace CenterStage.WPF.Services;

/// <summary>Owns cached palettes and applies the latest theme on its resource dictionary's dispatcher.</summary>
public sealed class ThemeResourceCoordinator : IDisposable
{
    private readonly IThemeService _theme;
    private readonly Dispatcher _dispatcher;
    private readonly ILogger<ThemeResourceCoordinator>? _logger;
    private readonly Func<bool> _highContrast;
    private readonly bool _subscribeSystem;
    private ResourceDictionary? _resources, _light, _dark, _contrast, _current;
    private ThemeDispatcherSubscription? _subscription;
    private bool? _appliedDark;
    private bool? _appliedContrast;
    private bool _disposed;

    public ThemeResourceCoordinator(IThemeService themeService, Dispatcher dispatcher,
        ILogger<ThemeResourceCoordinator>? logger = null, Func<bool>? highContrast = null, bool subscribeSystem = true)
    {
        _theme = themeService ?? throw new ArgumentNullException(nameof(themeService));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _logger = logger;
        _highContrast = highContrast ?? (() => SystemParameters.HighContrast);
        _subscribeSystem = subscribeSystem;
    }

    public void Initialize(WpfApplication application)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (application.Dispatcher != _dispatcher) throw new ArgumentException("The application must use the owning dispatcher.", nameof(application));
        Initialize(application.Resources);
    }

    internal void Initialize(ResourceDictionary resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_resources != null) return;
        _light = new ResourceDictionary { Source = new Uri("/CenterStage;component/Themes/Light.xaml", UriKind.Relative) };
        _dark = new ResourceDictionary { Source = new Uri("/CenterStage;component/Themes/Dark.xaml", UriKind.Relative) };
        _contrast = new ResourceDictionary { Source = new Uri("/CenterStage;component/Themes/HighContrast.xaml", UriKind.Relative) };
        _resources = resources;
        // Match the application palette explicitly rather than removing whichever dictionary happens to be first.
        _current = resources.MergedDictionaries.FirstOrDefault(IsApplicationPalette);
        _subscription = new ThemeDispatcherSubscription(_theme, _dispatcher, ApplyCurrentTheme,
            ex => _logger?.LogError(ex, "Could not apply theme resources"));
        try
        {
            if (_subscribeSystem) SystemParameters.StaticPropertyChanged += SystemChanged;
            ApplyCurrentTheme();
        }
        catch
        {
            _subscription.Dispose();
            _subscription = null;
            if (_subscribeSystem) SystemParameters.StaticPropertyChanged -= SystemChanged;
            _resources = _light = _dark = _contrast = _current = null;
            throw;
        }
    }

    private void SystemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SystemParameters.HighContrast))
            RequestSystemRefresh();
    }

    internal void RequestSystemRefresh() => _subscription?.RequestRefresh();

    private static bool IsApplicationPalette(ResourceDictionary dictionary)
    {
        var source = dictionary.Source?.OriginalString.Replace('\\', '/');
        return string.Equals(source, "Themes/Light.xaml", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(source, "Themes/Dark.xaml", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(source, "Themes/HighContrast.xaml", StringComparison.OrdinalIgnoreCase) ||
            source?.EndsWith("/CenterStage;component/Themes/Light.xaml", StringComparison.OrdinalIgnoreCase) == true ||
            source?.EndsWith("/CenterStage;component/Themes/Dark.xaml", StringComparison.OrdinalIgnoreCase) == true ||
            source?.EndsWith("/CenterStage;component/Themes/HighContrast.xaml", StringComparison.OrdinalIgnoreCase) == true;
    }

    private void ApplyCurrentTheme()
    {
        if (_disposed || _resources == null) return;
        _dispatcher.VerifyAccess();
        var dark = _theme.IsDarkMode;
        var contrast = _highContrast();
        if (_appliedDark == dark && _appliedContrast == contrast) return;
        var materialResources = _resources.MergedDictionaries.FirstOrDefault(dictionary => dictionary is IMaterialDesignThemeDictionary)
            ?? _resources;
        var materialTheme = materialResources.GetTheme();
        materialTheme.SetBaseTheme(dark ? BaseTheme.Dark : BaseTheme.Light);
        // The application's normal design is monochrome; the library palette
        // must follow it too, including when returning from Windows contrast mode.
        var regularPalette = dark ? _dark! : _light!;
        var accent = ((System.Windows.Media.SolidColorBrush)regularPalette["Accent"]).Color;
        materialTheme.SetPrimaryColor(accent);
        materialTheme.SetSecondaryColor(accent);
        materialTheme.ValidationError = accent;
        materialResources.SetTheme(materialTheme);
        var palette = contrast ? _contrast! : dark ? _dark! : _light!;
        if (_current != palette)
        {
            if (_current != null) _resources.MergedDictionaries.Remove(_current);
            // Contrast overrides Material colors as well as our semantic roles.
            if (!_resources.MergedDictionaries.Contains(palette))
            {
                if (contrast) _resources.MergedDictionaries.Add(palette);
                else _resources.MergedDictionaries.Insert(0, palette);
            }
            _current = palette;
        }
        _appliedDark = dark;
        _appliedContrast = contrast;
        // DynamicResource bindings invalidate through WPF; do not force recursive synchronous layout.
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _subscription?.Dispose();
        _subscription = null;
        if (_subscribeSystem) SystemParameters.StaticPropertyChanged -= SystemChanged;
        _resources = _light = _dark = _contrast = _current = null;
    }
}
