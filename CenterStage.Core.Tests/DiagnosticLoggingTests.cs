using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Tests;

[Collection("Native window fixtures")]
public sealed class DiagnosticLoggingTests
{
    [Fact]
    public void CenteringService_LogsTargetFingerprintGeometryMonitorAndOutcome_WithoutWindowTitles()
    {
        var sink = new CapturingLogger<CenteringService>();
        var facts = new WindowEligibilityFacts(
            Visible: true, Child: false, Cloaked: false, ExtendedStyle: 0x00000100,
            Owner: IntPtr.Zero, ClassName: "Chrome_WidgetWin_1", ProcessName: "chrome.exe",
            Style: 0x16CF0000, ClassStyle: 0x00000008);
        var detection = new WindowDetectionService(_ => facts);
        var path = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            using var settings = new SettingsService(path);
            var monitor = new FakeMonitor();
            var bounds = new FakeBounds(new Rectangle(100, 120, 420, 620), new Rectangle(107, 120, 406, 613));
            var state = new WindowStateService(detection, new ApplicationExclusionService(), settings, monitor, boundsService: bounds);
            var placement = new FixedPlacement(new CenteringOutcome(CenteringStatus.Centered, true));
            using var service = new CenteringService(bounds, monitor, new NormalStateProxy(state),
                new FakeNotifications(), settings, sink, placement: placement);

            var outcome = service.CenterWindowGuarded(new IntPtr(0x1234), isManual: false, () => true, () => true);

            Assert.True(outcome.Success);
            Assert.Contains(sink.Entries, e => e.Level == LogLevel.Debug &&
                e.Message.Contains("Centering target", StringComparison.Ordinal) &&
                e.Message.Contains("0x1234", StringComparison.Ordinal) &&
                e.Message.Contains("outer=(100,120 420x620)", StringComparison.Ordinal) &&
                e.Message.Contains("visible=(107,120 406x613)", StringComparison.Ordinal) &&
                e.Message.Contains("workArea=0,0 1920x1040", StringComparison.Ordinal));
            Assert.Contains(sink.Entries, e => e.Level == LogLevel.Information &&
                e.Message.Contains("centering confirmed", StringComparison.Ordinal) &&
                e.Message.Contains("elapsedMs=", StringComparison.Ordinal));
            var detail = state.DescribeDiagnosticMetadata(new IntPtr(0x1234), isManual: false, "chrome.exe");
            Assert.Contains("class=Chrome_WidgetWin_1", detail, StringComparison.Ordinal);
            Assert.Contains("style=0x16CF0000", detail, StringComparison.Ordinal);
            Assert.Contains("exStyle=0x00000100", detail, StringComparison.Ordinal);
            Assert.Contains("clsStyle=0x00000008", detail, StringComparison.Ordinal);
            Assert.Contains("owner=0x0", detail, StringComparison.Ordinal);
        }
        finally
        {
            var dir = Path.GetDirectoryName(path);
            if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void WindowDetectionService_ClassifiesIneligibilityReasonsAccurately()
    {
        var owned = new WindowEligibilityFacts(true, false, false, 0, new IntPtr(99), "Chrome_WidgetWin_1", "chrome.exe", 0x16CF0000, 0);
        var tool = new WindowEligibilityFacts(true, false, false, 0x80, IntPtr.Zero, "Chrome_WidgetWin_1", "chrome.exe", 0x96000000, 0);
        var dialog = new WindowEligibilityFacts(true, false, false, 0x1, IntPtr.Zero, "#32770", "app.exe", 0x94C80000, 0);
        var eligible = new WindowEligibilityFacts(true, false, false, 0, IntPtr.Zero, "Chrome_WidgetWin_1", "chrome.exe", 0x16CF0000, 0x8);

        Assert.Equal("OwnedWindow", WindowDetectionService.ClassifyEligibility(owned, allowDialogs: true));
        Assert.Equal("ToolWindow", WindowDetectionService.ClassifyEligibility(tool, allowDialogs: true));
        Assert.Equal("DialogDisallowed", WindowDetectionService.ClassifyEligibility(dialog, allowDialogs: false));
        Assert.Equal("Eligible", WindowDetectionService.ClassifyEligibility(dialog, allowDialogs: true));
        Assert.Equal("Eligible", WindowDetectionService.ClassifyEligibility(eligible, allowDialogs: false));
        Assert.Contains("class=Chrome_WidgetWin_1 style=0x16CF0000 exStyle=0x00000000 clsStyle=0x00000008 owner=0x0",
            eligible.FormatDiagnosticSummary(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NativeWindowPlacement_LogsObservedBoundsOnceOnTimeout_WithoutPerPollSpam()
    {
        var sink = new CapturingLogger<NativeWindowPlacement>();
        using var fixture = new PumpedPlacementWindow();
        fixture.RejectMove();

        var result = await Task.Run(() =>
        {
            using var pixels = new PumpedPlacementWindow.PhysicalPixels();
            var frame = Assert.IsType<WindowFrameBounds>(new WindowBoundsService().GetWindowFrameBounds(fixture.Handle));
            return new NativeWindowPlacement(80, 120, sink).Place(fixture.Handle, frame, new Point(333, 222), () => true, () => true);
        }, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.Equal(CenteringStatus.TimedOut, result.Status);
        var entry = Assert.Single(sink.Entries);
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Contains("Placement confirmation timed out", entry.Message, StringComparison.Ordinal);
        Assert.Contains("target=(333,222)", entry.Message, StringComparison.Ordinal);
        Assert.Contains("observed=(", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WindowCandidateTracker_TracesTransitionsOnly_NotWaitingPolls()
    {
        var messages = new List<string>();
        var tracker = new WindowCandidateTracker(_ => new WindowWatchOptions(), messages.Add);
        tracker.Initialize(new(true, Array.Empty<WindowObservation>()), 0, new HashSet<IntPtr>());
        var window = WindowTestSource.Window(handle: 0x55, process: 100, thread: 200);

        Assert.Empty(tracker.Observe(new(true, new[] { window }), 0));
        // Repeated waiting polls must not spam logs.
        for (var t = 50; t < 300; t += 50)
            Assert.Empty(tracker.Observe(new(true, new[] { window }), t));

        Assert.Single(tracker.Observe(new(true, new[] { window }), 300));
        var reservation = Assert.IsType<CenteringReservation>(tracker.Reserve(window, 1, 300));
        tracker.Complete(reservation, true, true, 300);

        Assert.Equal(3, messages.Count);
        Assert.Contains("New candidate", messages[0], StringComparison.Ordinal);
        Assert.Contains("Candidate ready", messages[1], StringComparison.Ordinal);
        Assert.Contains("Candidate centered", messages[2], StringComparison.Ordinal);
    }

    [Fact]
    public void SnapshotDescribesBothDisplays()
    {
        var entries = new ConcurrentQueue<(LogLevel Level, string Message)>();
        var left = new MonitorInfo
        {
            DeviceName = "LEFT", Bounds = new(-1280, 0, 1280, 1024),
            WorkArea = new(-1280, 40, 1280, 984)
        };
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(new QueueLoggerProvider(entries)));
        services.AddSingleton<IMonitorService>(new FakeMonitor(left));
        using var provider = services.BuildServiceProvider();

        DiagnosticSnapshotLogger.LogSessionSnapshot(provider);

        var rows = entries.Select(e => e.Message).Where(m => m.StartsWith("Display ", StringComparison.Ordinal));
        Assert.Collection(rows,
            first => Assert.Contains("device=DISPLAY1, bounds=(0,0 1920x1080), workArea=(0,0 1920x1040)", first, StringComparison.Ordinal),
            second => Assert.Contains("device=LEFT, bounds=(-1280,0 1280x1024), workArea=(-1280,40 1280x984)", second, StringComparison.Ordinal));
    }

    [Fact]
    public void DiagnosticSnapshotLogger_LogsEnvironmentDisplaysSettingsAndRuntimeStatus()
    {
        var entries = new ConcurrentQueue<(LogLevel Level, string Message)>();
        var path = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            using var settings = new SettingsService(path);
            settings.UpdateSettings(s => s.ExcludedApplications.Add("example.exe"));
            var services = new ServiceCollection();
            services.AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(new QueueLoggerProvider(entries)));
            services.AddSingleton<ISettingsService>(settings);
            services.AddSingleton<IMonitorService>(new FakeMonitor());
            services.AddSingleton<IWindowMonitor>(new FakeWindowMonitor());
            using var provider = services.BuildServiceProvider();

            DiagnosticSnapshotLogger.LogSessionSnapshot(provider);

            var all = entries.ToArray();
            Assert.Contains(all, e => e.Message.Contains("Diagnostic session snapshot:", StringComparison.Ordinal));
            Assert.Contains(all, e => e.Message.Contains("Display 1:", StringComparison.Ordinal) && e.Message.Contains("workArea=", StringComparison.Ordinal));
            Assert.Contains(all, e => e.Message.Contains("Active settings:", StringComparison.Ordinal) && e.Message.Contains("example.exe", StringComparison.Ordinal));
            Assert.Contains(all, e => e.Message.Contains("Per-app rule: process=chrome.exe", StringComparison.Ordinal));
            Assert.Contains(all, e => e.Message.Contains("Window monitor status: isMonitoring=True", StringComparison.Ordinal));
        }
        finally
        {
            var dir = Path.GetDirectoryName(path);
            if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DiagnosticSnapshotLogger_WritesToDebugFileLogger_WhenConsoleFilterIsOff()
    {
        var dir = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var settings = new SettingsService(Path.Combine(dir, "settings.json"));
            var services = new ServiceCollection();
            services.AddLogging(builder => builder
                .AddFilter("Microsoft", LogLevel.Warning)
                .AddFilter<Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider>(null, LogLevel.None)
                .SetMinimumLevel(LogLevel.Trace));
            services.AddSingleton<ISettingsService>(settings);
            services.AddSingleton<IMonitorService>(new FakeMonitor());
            services.AddSingleton<IWindowMonitor>(new FakeWindowMonitor());
            services.AddSingleton<IDebugFileLogger>(sp => new DebugFileLogger(
                sp.GetRequiredService<ILoggerFactory>(), new DebugLogOptions { DirectoryPath = dir }));
            using var provider = services.BuildServiceProvider();

            var fileLogger = provider.GetRequiredService<IDebugFileLogger>();
            var logPath = Assert.IsType<string>(fileLogger.EnableDebugLogging());
            DiagnosticSnapshotLogger.LogSessionSnapshot(provider);
            fileLogger.DisableDebugLogging();

            var content = File.ReadAllText(logPath);
            Assert.Contains("Diagnostic session snapshot:", content, StringComparison.Ordinal);
            Assert.Contains("Active settings:", content, StringComparison.Ordinal);
            Assert.Contains("Per-app rule: process=chrome.exe", content, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, formatter(state, exception)));
    }

    private sealed class QueueLoggerProvider(ConcurrentQueue<(LogLevel Level, string Message)> entries) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Sink(entries);
        public void Dispose() { }
        private sealed class Sink(ConcurrentQueue<(LogLevel Level, string Message)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    private sealed class FixedPlacement(CenteringOutcome outcome) : IWindowPlacementService
    {
        public CenteringOutcome Place(IntPtr window, WindowFrameBounds original, Point outerOrigin, Func<bool> canMove, Func<bool> isActive) => outcome;
    }

    private sealed class FakeBounds(Rectangle outer, Rectangle visible) : IWindowBoundsService
    {
        public Rectangle GetWindowBounds(IntPtr window) => visible;
        public Rectangle GetVisibleWindowBounds(IntPtr window) => visible;
        public WindowFrameBounds? GetWindowFrameBounds(IntPtr window) => new(outer, visible);
    }

    private sealed class FakeMonitor(params MonitorInfo[] additional) : IMonitorService
    {
        public MonitorInfo? GetMonitorFromWindow(IntPtr window) => GetPrimaryMonitor();
        public MonitorInfo GetPrimaryMonitor() => new()
        {
            Bounds = new(0, 0, 1920, 1080), WorkArea = new(0, 0, 1920, 1040),
            IsPrimary = true, DpiScaling = 1.25f, DeviceName = "DISPLAY1"
        };
        public IEnumerable<MonitorInfo> GetAllMonitors() => additional.Prepend(GetPrimaryMonitor());
    }

    private sealed class NormalStateProxy(WindowStateService inner) : IWindowStateService
    {
        public WindowState GetWindowState(IntPtr window) => WindowState.Normal;
        public bool CanCenterWindow(IntPtr window, bool isManual = false) => true;
        public bool IsFullscreen(IntPtr window) => false;
        public CenteringEligibility EvaluateWindow(IntPtr window, bool isManual = false) => CenteringEligibility.Allowed;
        internal WindowStateService Inner => inner;
    }

    private sealed class FakeNotifications : INotificationService
    {
        public bool NotificationsEnabled { get; set; }
        public void ShowCenteringSucceededNotification(string processName, bool isManual) { }
        public void ShowCenteringFailedNotification(string processName, string reason) { }
        public void ShowApplicationStateNotification(bool isStarting) { }
    }

    private sealed class FakeWindowMonitor : IWindowMonitor
    {
        public bool IsMonitoring => true;
        public string? DetectionError => null;
        public event Action? DetectionStateChanged { add { } remove { } }
        public event EventHandler<List<IntPtr>>? NewWindowsDetected { add { } remove { } }
        public void StartMonitoring() { }
        public void StopMonitoring() { }
        public void WaitForIdle() { }
        public CenteringReservation? TryReserve(IntPtr window) => null;
        public bool IsReservationCurrent(CenteringReservation reservation) => false;
        public bool IsReservationActive(CenteringReservation reservation) => false;
        public void SuppressAutomatic(WindowIdentity identity) { }
        public void Complete(CenteringReservation reservation, bool success, bool attempted) { }
        public void Dispose() { }
    }
}
