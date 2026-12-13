using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using CenterStage.Core.Native;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Views;
using Rectangle = System.Drawing.Rectangle;

namespace CenterStage.WPF.Services;

/// <summary>One pending dispatcher callback and one non-activating surface, even during a burst.</summary>
internal sealed class DesktopNotifications : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly ISettingsService _settings;
    private readonly Func<bool> _canInterrupt;
    private readonly Func<IntPtr, Rectangle> _area;
    private readonly DispatcherTimer _timeout;
    private readonly object _gate = new();
    private CenteringNotice? _latest;
    private int _successes, _failures;
    private bool _scheduled, _disposed, _enabled;
    internal NotificationWindow? VisibleWindow { get; private set; }

    internal DesktopNotifications(Dispatcher dispatcher, ISettingsService settings,
        Func<bool>? canInterrupt = null, Func<IntPtr, Rectangle>? area = null, TimeSpan? lifetime = null)
    {
        _dispatcher = dispatcher;
        _settings = settings;
        _area = area ?? (handle => System.Windows.Forms.Screen.FromHandle(handle).WorkingArea);
        _canInterrupt = canInterrupt ?? (() => SHQueryUserNotificationState(out var state) == 0 && state == 5);
        _timeout = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
            { Interval = lifetime ?? MessageDuration() };
        _timeout.Tick += Expire;
        settings.OnSettingsChanged += SettingsChanged;
        SettingsChanged(settings.LoadSettings());
    }

    private static TimeSpan MessageDuration() =>
        TimeSpan.FromSeconds(SystemParametersInfoW(0x2016, 0, out var seconds, 0) ? Math.Max(5u, seconds) : 5u);

    // SPI_GETMESSAGEDURATION returns the accessibility preference for temporary messages in seconds.
    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint action, uint parameter, out uint seconds, uint flags);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    private void SettingsChanged(AppSettings settings)
    {
        var enabled = settings.ShowNotifications && settings.IsEnabled;
        lock (_gate)
        {
            if (_disposed || _enabled == enabled) return;
            _enabled = enabled;
            if (enabled) return;
            ResetBatch();
        }
        if (_dispatcher.CheckAccess()) Dismiss();
        else _dispatcher.InvokeAsync(Dismiss);
    }

    internal void Post(CenteringNotice notice)
    {
        lock (_gate)
        {
            if (_disposed || !_enabled || _dispatcher.HasShutdownStarted) return;
            _latest = notice;
            if (notice.Failed) _failures++; else _successes++;
            if (_scheduled) return;
            _scheduled = true;
        }
        _dispatcher.InvokeAsync(Flush, DispatcherPriority.Background);
    }

    private void Flush()
    {
        CenteringNotice latest;
        int successes, failures;
        lock (_gate)
        {
            _scheduled = false;
            if (_disposed || !_enabled || _latest == null) return;
            latest = _latest;
            _latest = null;
            successes = _successes;
            failures = _failures;
        }
        try
        {
            if (!_canInterrupt()) { Dismiss(); return; }
            lock (_gate) { if (_disposed || !_enabled) return; }
            var title = latest.Failed ? "Couldn’t center window" : "Window centered";
            var detail = $"{latest.Application} · {latest.Detail}";
            if (successes + failures > 1)
            {
                title = failures == 0 ? $"{successes} windows centered" : $"{successes} centered · {failures} failed";
                detail = $"Latest: {detail}";
            }
            Show(title, detail, NativeMethods.GetForegroundWindow());
        }
        catch (Exception ex) { PresentationFailed(ex); }
    }

    internal void Preview(Window owner)
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        Dismiss();
        try { Show("Test notification", "This is how CenterStage notifications look.", new WindowInteropHelper(owner).Handle); }
        catch (Exception ex) { PresentationFailed(ex); }
    }

    private void Show(string title, string detail, IntPtr handle)
    {
        if (VisibleWindow == null)
        {
            var window = VisibleWindow = new NotificationWindow();
            window.Closed += (_, _) =>
            {
                _timeout.Stop();
                VisibleWindow = null;
                lock (_gate) { if (_latest == null) ResetBatch(); }
            };
            window.MouseEnter += (_, _) => _timeout.Stop();
            window.MouseLeave += (_, _) => { if (window.IsVisible) _timeout.Start(); };
        }
        _timeout.Stop();
        VisibleWindow.Display(title, detail, _area(handle));
        if (!VisibleWindow.IsMouseOver) _timeout.Start();
    }

    private void ResetBatch() { _latest = null; _successes = _failures = 0; }
    private void Expire(object? sender, EventArgs e) => Dismiss();
    private void Dismiss()
    {
        lock (_gate) ResetBatch();
        _timeout.Stop();
        VisibleWindow?.Close();
    }

    private void PresentationFailed(Exception ex)
    {
        System.Diagnostics.Debug.WriteLine(ex);
        Dismiss();
    }

    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _settings.OnSettingsChanged -= SettingsChanged;
        _timeout.Tick -= Expire;
        Dismiss();
    }
}
