using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Image = System.Windows.Controls.Image;
using CenterStage.Core.Settings;
using CenterStage.WPF.Services;

namespace CenterStage.WPF.Helpers;

/// <summary>Loads optional icons after an Image is loaded; recycling/unload invalidates its pending publication.</summary>
public static class ApplicationIcon
{
    private static readonly ConditionalWeakTable<Image, Lifetime> Lifetimes = new();
    private static readonly Lazy<ApplicationIconCache> Shared = new(() => new ApplicationIconCache(NativeApplicationIcon.Load));
    public static readonly DependencyProperty NameProperty = DependencyProperty.RegisterAttached("Name", typeof(string),
        typeof(ApplicationIcon), new PropertyMetadata(null, NameChanged));

    public static string? GetName(DependencyObject target) => (string?)target.GetValue(NameProperty);
    public static void SetName(DependencyObject target, string? name) => target.SetValue(NameProperty, name);

    private static void NameChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is Image image) Lifetimes.GetValue(image, key => new Lifetime(key)).Restart();
    }

    internal static void SetLoader(Image image, IApplicationIconLoader loader)
    {
        var lifetime = Lifetimes.GetValue(image, key => new Lifetime(key));
        lifetime.Loader = loader;
        lifetime.Restart();
    }

    internal static void Shutdown() { if (Shared.IsValueCreated) Shared.Value.Dispose(); }
    internal static Task Pending(Image image) => Lifetimes.TryGetValue(image, out var lifetime) ? lifetime.Pending : Task.CompletedTask;

    private sealed class Lifetime
    {
        private readonly Image _image;
        private bool _loaded;
        private long _version;
        private CancellationTokenSource? _request;
        public IApplicationIconLoader? Loader;
        public Task Pending { get; private set; } = Task.CompletedTask;

        public Lifetime(Image image)
        {
            _image = image; _loaded = image.IsLoaded;
            image.Loaded += (_, _) => { _loaded = true; Restart(); };
            image.Unloaded += (_, _) => { _loaded = false; Restart(); };
        }

        public void Restart()
        {
            ++_version;
            _request?.Cancel();
            _request = null;
            _image.Source = null;
            var name = GetName(_image);
            if (!_loaded || !ApplicationName.IsValid(name)) return;
            var request = new CancellationTokenSource();
            _request = request;
            Pending = UpdateAsync(name!, _version, request);
        }

        private async Task UpdateAsync(string name, long version, CancellationTokenSource request)
        {
            try
            {
                var icon = await (Loader ?? Shared.Value).LoadAsync(name, request.Token);
                if (_loaded && version == _version && !request.IsCancellationRequested) _image.Source = icon;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception) { /* The declarative fallback remains visible for optional icon failures. */ }
            finally
            {
                if (ReferenceEquals(_request, request)) _request = null;
                request.Dispose();
            }
        }
    }
}
