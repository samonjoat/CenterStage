using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.Core;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.WPF.Models;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;

namespace CenterStage.WPF.Tests;

internal static class WpfTestHost
{
    public static string HostExecutable => typeof(WpfTestHost).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "CenterStageHostPath").Value!;

    public static Task RunAsync(Func<Task> body) => WpfTestThread.Run(body, TestContext.Current.CancellationToken);
    public static Task RunAsync(Action body) => WpfTestThread.Run(() => { body(); return Task.CompletedTask; }, TestContext.Current.CancellationToken);
    public static Task RunAsync(Func<CancellationToken, Task> body)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(() => body(token), token);
    }

    public static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

    public static AutomationPeer Peer(FrameworkElement element) => FrameworkElementAutomationPeer.CreatePeerForElement(element)!;

    public static bool KeyDown(UIElement target, Key key)
    {
        var args = new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), 0, key)
            { RoutedEvent = Keyboard.KeyDownEvent };
        target.RaiseEvent(args);
        return args.Handled;
    }

    public static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    public static IEnumerable<DependencyObject> Ancestors(DependencyObject child)
    {
        for (var current = VisualTreeHelper.GetParent(child); current != null; current = VisualTreeHelper.GetParent(current))
            yield return current;
    }

    public static IEnumerable<DependencyObject> LogicalChildren(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in LogicalChildren(child)) yield return nested;
        }
    }

    public static Window CreateWindow(object content, double width = 640, double height = 500,
        bool offscreen = true, bool showActivated = false, WindowStyle style = WindowStyle.SingleBorderWindow)
    {
        var window = new Window
        {
            Content = content, Width = width, Height = height,
            ShowActivated = showActivated, ShowInTaskbar = false, WindowStyle = style
        };
        if (offscreen) { window.Left = -10000; window.Top = -10000; }
        return window;
    }

    public static async Task ShowInWindowAsync<T>(T content, Func<T, Window, Task> check, double width = 640, double height = 500,
        bool offscreen = true, bool showActivated = false, WindowStyle style = WindowStyle.SingleBorderWindow)
    {
        var window = CreateWindow(content!, width, height, offscreen, showActivated, style);
        try { window.Show(); await Idle(); await check(content, window); }
        finally { window.Close(); }
    }

    public static Task ShowInWindowAsync<T>(T content, Func<T, Task> check, double width = 640, double height = 500,
        bool offscreen = true, bool showActivated = false, WindowStyle style = WindowStyle.SingleBorderWindow)
        => ShowInWindowAsync(content, (c, _) => check(c), width, height, offscreen, showActivated, style);

    public static Task ShowInWindowAsync<T>(T content, Action<T> check, double width = 640, double height = 500)
        => ShowInWindowAsync(content, c => { check(c); return Task.CompletedTask; }, width, height);

    public static Task ShowAsync<T>(Func<T> create, Func<T, Window, Task> check, double width = 640, double height = 500,
        bool offscreen = true, bool showActivated = false, WindowStyle style = WindowStyle.SingleBorderWindow)
        => RunAsync(() => ShowInWindowAsync(create(), check, width, height, offscreen, showActivated, style));

    public static Task ShowAsync<T>(Func<T, Task> check, double width = 640, double height = 500,
        bool offscreen = true, bool showActivated = false, WindowStyle style = WindowStyle.SingleBorderWindow) where T : new()
        => ShowAsync(() => new T(), (c, _) => check(c), width, height, offscreen, showActivated, style);

    public static Task ShowAsync<T>(Action<T> check, double width = 640, double height = 500) where T : new()
        => ShowAsync<T>(c => { check(c); return Task.CompletedTask; }, width, height);

    public static Task WithSettingsPageAsync<TPage>(Func<TPage, SettingsViewModel, SettingsService, Task> check,
        Action<SettingsService>? prepare = null, Action<TPage>? configurePage = null,
        Action<string>? afterClose = null, double width = 640, double height = 700,
        bool showActivated = false, WindowStyle style = WindowStyle.ToolWindow)
        where TPage : FrameworkElement, new()
        => RunAsync(async () =>
        {
            using var dir = new TempDir();
            var path = dir.File("settings.json");
            if (prepare != null) { using var seed = new SettingsService(path); prepare(seed); }
            using var settings = new SettingsService(path);
            using var theme = new ThemeService(settings, () => false, false);
            using var model = new SettingsViewModel(settings, theme);
            var page = new TPage { DataContext = model };
            configurePage?.Invoke(page);
            var window = CreateWindow(page, width, height, offscreen: !showActivated, showActivated: showActivated, style: style);
            try { window.Show(); await Idle(); await check(page, model, settings); }
            finally { window.Close(); }
            afterClose?.Invoke(path);
        });

    public static Task WithMainWindowAsync(Func<MainWindow, SettingsService, Task> check,
        Action<SettingsService>? prepare = null, bool showActivated = false)
        => RunAsync(async () =>
        {
            using var dir = new TempDir();
            using var settings = new SettingsService(dir.File("settings.json"));
            prepare?.Invoke(settings);
            using var theme = new ThemeService(settings, () => false, false);
            var window = new MainWindow(settings, theme)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Top = -10000, ShowActivated = showActivated, ShowInTaskbar = false
            };
            var closed = false;
            window.Closed += (_, _) => closed = true;
            try { window.Show(); await Idle(); await check(window, settings); }
            finally { if (!closed) window.Close(); }
        });

    public static Task WithTimelineAsync(CenteringStatistics stats, FakeClock clock,
        Func<ActivityTimeline, StatisticsViewModel, System.Windows.Controls.ListBox, Task> check,
        TimePeriod period = TimePeriod.Today, string? themeName = null)
        => RunAsync(async () =>
        {
            using var model = new StatisticsViewModel(stats, clock);
            var chart = new ActivityTimeline { DataContext = model };
            if (themeName != null)
                chart.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri($"/CenterStage;component/Themes/{themeName}.xaml", UriKind.Relative) });
            var window = CreateWindow(chart, offscreen: false);
            try
            {
                window.Show();
                await model.LoadTimelineDataAsync(period);
                await Idle();
                await check(chart, model, Assert.IsType<System.Windows.Controls.ListBox>(chart.FindName("ActivityBars")));
            }
            finally { window.Close(); }
        });

    public static Task WithStatisticsPageAsync(StatisticsViewModel model, Func<StatisticsPage, Task> check)
        => ShowInWindowAsync(new StatisticsPage(), async page =>
        {
            page.DataContext = model;
            await Idle();
            await check(page);
        }, offscreen: false);

    public static Task WithLogPageAsync(IDebugFileLogger logger, Func<DebugLogsPage, DebugLogViewModel, Task> check,
        ResourceDictionary? resources = null, bool waitForRead = true)
        => RunAsync(async token =>
        {
            var page = new DebugLogsPage(logger, resources ?? WpfTestResources.Create());
            var window = CreateWindow(page, 600, 400, offscreen: false);
            try
            {
                window.Show();
                await Idle();
                var model = Assert.IsType<DebugLogViewModel>(page.DataContext);
                if (waitForRead)
                {
                    await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                    await Idle();
                }
                await check(page, model);
            }
            finally { window.Close(); }
        });
}

internal sealed class TempDir : IDisposable
{
    public string FullPath { get; } = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
    public TempDir(bool create = false) { if (create) Directory.CreateDirectory(FullPath); }
    public string File(string name) => Path.Combine(FullPath, name);
    public void EnsureCreated() => Directory.CreateDirectory(FullPath);
    public void Dispose() { if (Directory.Exists(FullPath)) Directory.Delete(FullPath, true); }
}

internal sealed class FakeDebugFileLogger(string? path = null, bool enabled = true) : IDebugFileLogger
{
    private int _clearCalls;
    public string? CurrentPath { get; set; } = path;
    public int PathReads { get; private set; }
    public int ClearCalls => Volatile.Read(ref _clearCalls);
    public bool IsEnabled { get; set; } = enabled;
    public long DroppedMessageCount { get; set; }
    public string? LastError { get; set; }
    public Func<string?>? OnEnable { get; set; }
    public Action? OnDisable { get; set; }
    public Func<DebugLogClearResult>? OnClear { get; set; }
    public string? GetCurrentLogFilePath() { PathReads++; return CurrentPath; }
    public string? EnableDebugLogging() { if (OnEnable != null) return OnEnable(); IsEnabled = true; return CurrentPath; }
    public void DisableDebugLogging() { if (OnDisable != null) { OnDisable(); return; } IsEnabled = false; }
    public int Generation { get; set; }
    public DebugLogTarget? CurrentTarget => IsEnabled && GetCurrentLogFilePath() is { } current ? new(current, Generation) : null;
    public DebugLogClearResult ClearLogFile(DebugLogTarget? expected = null)
    {
        if (expected != null && expected != CurrentTarget) return new(DebugLogClearStatus.Changed);
        Interlocked.Increment(ref _clearCalls);
        return OnClear != null ? OnClear() : throw new InvalidOperationException("Surface tests must not invoke destructive commands.");
    }
}

internal sealed class FakeClock : TimeProvider
{
    private long _timestamp;
    public DateTimeOffset Now { get; set; } = new(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Utc;
    public override long TimestampFrequency => 1000;
    public override long GetTimestamp() => Interlocked.Read(ref _timestamp);
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => Zone;
    public void AdvanceMs(long ms) => Interlocked.Add(ref _timestamp, ms);
    public void AdvancePastThrottle() => AdvanceMs(1001);
}
