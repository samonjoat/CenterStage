using CenterStage.Core.Services;
using System.Windows.Threading;

namespace CenterStage.WPF.Services;

/// <summary>Coalesces theme signals onto an owning dispatcher and invalidates queued work on disposal.</summary>
internal sealed class ThemeDispatcherSubscription : IDisposable
{
    private readonly IThemeService _theme;
    private readonly Dispatcher _dispatcher;
    private readonly Action _refresh;
    private readonly Action<Exception> _failure;
    private readonly DispatcherPriority _priority;
    private int _queued;
    private int _disposed;

    public ThemeDispatcherSubscription(IThemeService theme, Dispatcher dispatcher, Action refresh,
        Action<Exception> failure, DispatcherPriority priority = DispatcherPriority.Normal)
    {
        _theme = theme; _dispatcher = dispatcher; _refresh = refresh; _failure = failure; _priority = priority;
        theme.ThemeChanged += Changed;
    }

    private void Changed(object? sender, EventArgs e) => RequestRefresh();
    public void RequestRefresh()
    {
        if (Volatile.Read(ref _disposed) != 0 || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished) return;
        if (Interlocked.CompareExchange(ref _queued, 1, 0) != 0) return;
        try
        {
            _dispatcher.InvokeAsync(() =>
            {
                Volatile.Write(ref _queued, 0);
                if (Volatile.Read(ref _disposed) != 0) return;
                try { _refresh(); }
                catch (Exception ex) { _failure(ex); }
            }, _priority);
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _queued, 0);
            _failure(ex);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _theme.ThemeChanged -= Changed;
    }
}
