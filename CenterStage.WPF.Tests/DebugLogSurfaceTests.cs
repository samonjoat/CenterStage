using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Window = System.Windows.Window;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class DebugLogSurfaceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualPageAndDialog_LoadLazily_FilterWholeEntries_AndReleaseTheirModels(bool dialog)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, "fixture.log");
            await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "information marker") + "\n" +
                DebugLogReaderTests.Entry("Error", "error marker") + "\n   at Fixture.Stack()\n", token);
            var logger = new LoggerStub(path);
            FrameworkElement surface = dialog ? new CenterStage.WPF.DebugLogDialog(logger, WpfTestResources.Create()) :
                new DebugLogsPage(logger, WpfTestResources.Create());
            Assert.Equal(0, logger.PathReads);
            var window = surface as Window ?? new Window { Content = surface };
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowStyle = WindowStyle.ToolWindow;
            window.Width = 600; window.Height = 400;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var model = Assert.IsType<DebugLogViewModel>(surface.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.Background);
                var text = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
                Assert.Contains("information marker", text.Text);
                var fullText = text.Text;
                Assert.Contains("error marker", fullText);
                Assert.Contains("Fixture.Stack()", fullText);
                var filter = Assert.IsType<ComboBox>(surface.FindName("LogLevelFilter"));
                filter.SelectedItem = filter.Items.Cast<ComboBoxItem>().Single(item => Equals(item.Content, "Error"));
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.Contains("error marker", text.Text);
                Assert.Contains("Fixture.Stack()", text.Text);
                Assert.DoesNotContain("information marker", text.Text);
                filter.SelectedItem = filter.Items.Cast<ComboBoxItem>().Single(item => Equals(item.Content, "All Levels"));
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(fullText, text.Text);
                if (dialog) window.Close();
                else window.Content = null;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(model.CanRefresh);
                Assert.Null(surface.DataContext);
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact]
    public Task OpenFileTracksFileAvailabilityInDialog_AndIsOmittedFromLogsTab()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, "availability.log");
            await File.WriteAllTextAsync(path, "first", token);
            var logger = new LoggerStub(path);

            var page = new DebugLogsPage(logger, WpfTestResources.Create());
            var pageWindow = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                pageWindow.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.DoesNotContain(LogicalChildren(page).OfType<System.Windows.Controls.Button>(),
                    item => Equals(item.Content, "Open File"));
            }
            finally { pageWindow.Close(); }

            var window = new CenterStage.WPF.DebugLogDialog(logger, WpfTestResources.Create());
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var model = Assert.IsType<DebugLogViewModel>(window.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                var button = LogicalChildren(window).OfType<System.Windows.Controls.Button>()
                    .Single(item => Equals(item.Content, "Open File"));
                var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(button);
                Assert.True(peer.IsEnabled());
                File.Delete(path);
                await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
                Assert.False(peer.IsEnabled());
                await File.WriteAllTextAsync(path, "restored", token);
                await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
                Assert.True(peer.IsEnabled());
            }
            finally { window.Close(); }
        }, token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefreshButtonShowsAppendedEntry(bool dialog)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, "refresh.log");
            await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "first marker") + "\n", token);
            var logger = new LoggerStub(path);
            FrameworkElement surface = dialog ? new CenterStage.WPF.DebugLogDialog(logger, WpfTestResources.Create()) :
                new DebugLogsPage(logger, WpfTestResources.Create());
            var window = surface as Window ?? new Window { Content = surface };
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var model = Assert.IsType<DebugLogViewModel>(surface.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                var text = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
                Assert.Contains("first marker", text.Text);
                await File.AppendAllTextAsync(path, DebugLogReaderTests.Entry("Information", "second marker") + "\n", token);
                Assert.DoesNotContain("second marker", text.Text);
                var button = LogicalChildren(surface).OfType<System.Windows.Controls.Button>().Single(b => Equals(b.Content, "Refresh"));
                var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(button);
                ((System.Windows.Automation.Provider.IInvokeProvider)peer).Invoke();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Contains("second marker", text.Text);
                Assert.True(text.Text.IndexOf("first marker", StringComparison.Ordinal) >= 0 &&
                    text.Text.IndexOf("first marker", StringComparison.Ordinal) < text.Text.IndexOf("second marker", StringComparison.Ordinal));
            }
            finally { window.Close(); }
        }, token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LogContentsRejectAutomationEdits(bool dialog)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, "readonly.log");
            await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "original message"), token);
            var logger = new LoggerStub(path);
            FrameworkElement surface = dialog ? new CenterStage.WPF.DebugLogDialog(logger, WpfTestResources.Create()) :
                new DebugLogsPage(logger, WpfTestResources.Create());
            var window = surface as Window ?? new Window { Content = surface };
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var model = Assert.IsType<DebugLogViewModel>(surface.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var text = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
                var peer = Assert.IsType<TextBoxAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(text));
                var provider = Assert.IsAssignableFrom<System.Windows.Automation.Provider.IValueProvider>(peer.GetPattern(PatternInterface.Value));
                var original = provider.Value;
                Assert.Contains("original message", original);
                Assert.True(peer.IsEnabled());
                Assert.True(provider.IsReadOnly, "The log viewer must expose its messages as read-only.");
                Assert.Throws<ElementNotEnabledException>(() => provider.SetValue("replacement"));
                Assert.Equal(original, provider.Value);
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact]
    public Task OpenFolderTracksDirectoryIndependentlyOfFile()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var page = new DebugLogsPage(new LoggerStub(Path.Combine(_directory, "missing.log")), WpfTestResources.Create());
            var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var model = Assert.IsType<DebugLogViewModel>(page.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                var button = LogicalChildren(page).OfType<System.Windows.Controls.Button>()
                    .Single(item => Equals(item.Content, "Open Folder"));
                var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(button);
                Assert.True(peer.IsEnabled());
                Directory.Delete(_directory);
                await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
                Assert.False(peer.IsEnabled());
                Directory.CreateDirectory(_directory);
                await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
                Assert.True(peer.IsEnabled());
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact]
    public Task LogsSubTabOmitsRedundantPageHeading() => WpfTestThread.Run(async () =>
    {
        var page = new DebugLogsPage(new LoggerStub(Path.Combine(_directory, "fixture.log")), WpfTestResources.Create());
        var window = new Window { Content = page, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var texts = LogicalChildren(page).OfType<TextBlock>().ToList();
            Assert.DoesNotContain(texts, text => text.Text == "Logs");
            var filter = Assert.Single(texts, text => text.Text == "Filter:");
            var peer = UIElementAutomationPeer.CreatePeerForElement(filter);
            Assert.NotNull(peer);
            Assert.Equal(AutomationHeadingLevel.None, peer.GetHeadingLevel());
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task SeparateLogWindowExposesItsHeading() => WpfTestThread.Run(async () =>
    {
        var window = new DebugLogDialog(new LoggerStub(Path.Combine(_directory, "fixture.log")), WpfTestResources.Create())
            { ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var texts = LogicalChildren(window).OfType<TextBlock>().ToList();
            foreach (var (label, level) in new[] { ("Diagnostic Logs", AutomationHeadingLevel.Level1), ("Filter:", AutomationHeadingLevel.None) })
            {
                var peer = UIElementAutomationPeer.CreatePeerForElement(Assert.Single(texts, text => text.Text == label));
                Assert.NotNull(peer);
                Assert.Equal(level, peer.GetHeadingLevel());
            }
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    private static IEnumerable<DependencyObject> LogicalChildren(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in LogicalChildren(child)) yield return nested;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task ClearAvailabilityFollowsLoggingSession(bool dialog, bool enabled)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, "clear.log");
            await File.WriteAllTextAsync(path, "fixture", token);
            var logger = new LoggerStub(path, enabled);
            FrameworkElement surface = dialog ? new DebugLogDialog(logger, WpfTestResources.Create()) :
                new DebugLogsPage(logger, WpfTestResources.Create());
            var window = surface as Window ?? new Window { Content = surface };
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var button = LogicalChildren(surface).OfType<System.Windows.Controls.Button>().Single(b => Equals(b.Content, "Clear"));
                Assert.Equal(enabled, new ButtonAutomationPeer(button).IsEnabled());
            }
            finally { window.Close(); }
        }, token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RefreshRemainsAvailableWithoutFileLogging(bool dialog)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var logger = new LoggerStub(Path.Combine(_directory, "disabled.log"), enabled: false);
            FrameworkElement surface = dialog ? new DebugLogDialog(logger, WpfTestResources.Create()) :
                new DebugLogsPage(logger, WpfTestResources.Create());
            var window = surface as Window ?? new Window { Content = surface };
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var model = Assert.IsType<DebugLogViewModel>(surface.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                var buttons = LogicalChildren(surface).OfType<System.Windows.Controls.Button>().ToArray();
                var refresh = buttons.Single(b => Equals(b.Content, "Refresh"));
                var clear = buttons.Single(b => Equals(b.Content, "Clear"));
                Assert.True(new ButtonAutomationPeer(refresh).IsEnabled());
                Assert.False(new ButtonAutomationPeer(clear).IsEnabled());
            }
            finally { window.Close(); }
        }, token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LogFilterKeepsAccessibleName(bool dialog)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var logger = new LoggerStub(Path.Combine(_directory, "filter.log"));
            FrameworkElement surface = dialog ? new DebugLogDialog(logger, WpfTestResources.Create()) :
                new DebugLogsPage(logger, WpfTestResources.Create());
            var window = surface as Window ?? new Window { Content = surface };
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var filter = Assert.IsType<ComboBox>(surface.FindName("LogLevelFilter"));
                var peer = Assert.IsType<ComboBoxAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(filter));
                Assert.Equal("Log level filter", peer.GetName());
                filter.SelectedItem = filter.Items.Cast<ComboBoxItem>().Single(item => Equals(item.Content, "Error"));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("Error", Assert.IsType<ComboBoxItem>(filter.SelectedItem).Content);
                Assert.Equal("Log level filter", peer.GetName());
            }
            finally { window.Close(); }
        }, token);
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    [InlineData("HighContrast")]
    public Task SelectedLogFilterItem_UsesContrastingTextForegroundOverSelectedBackground(string theme) => WpfTestThread.Run(async () =>
    {
        var resources = WpfTestResources.Create();
        resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
        var page = new DebugLogsPage(new LoggerStub(Path.Combine(_directory, "contrast.log")), resources);
        var window = new Window { Content = page, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var filter = Assert.IsType<ComboBox>(page.FindName("LogLevelFilter"));
            filter.IsDropDownOpen = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            var selected = Assert.IsType<ComboBoxItem>(filter.SelectedItem);
            var border = Assert.IsType<Border>(selected.Template.FindName("ItemBorder", selected));
            var text = VisualDescendants(border).OfType<TextBlock>().Single();
            var bg = Assert.IsType<System.Windows.Media.SolidColorBrush>(border.Background).Color;
            var fg = Assert.IsType<System.Windows.Media.SolidColorBrush>(text.Foreground).Color;
            var expectedBg = Assert.IsType<System.Windows.Media.SolidColorBrush>(resources["Surface.Control.Selected"]).Color;
            var expectedFg = Assert.IsType<System.Windows.Media.SolidColorBrush>(resources["Text.Control.Selected"]).Color;

            Assert.Equal(expectedBg, bg);
            Assert.Equal(expectedFg, fg);
            Assert.NotEqual(bg, fg);
        }
        finally { window.Close(); }
    }, TestContext.Current.CancellationToken);

    private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var nested in VisualDescendants(child)) yield return nested;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LogLocationFollowsTheActiveFile(bool dialog)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var first = Path.Combine(_directory, "first.log");
            var second = Path.Combine(_directory, "second.log");
            await File.WriteAllTextAsync(first, DebugLogReaderTests.Entry("Information", "first marker"), token);
            await File.WriteAllTextAsync(second, DebugLogReaderTests.Entry("Error", "second marker"), token);
            var logger = new LoggerStub(first);
            FrameworkElement surface = dialog ? new DebugLogDialog(logger, WpfTestResources.Create()) :
                new DebugLogsPage(logger, WpfTestResources.Create());
            var window = surface as Window ?? new Window { Content = surface };
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var model = Assert.IsType<DebugLogViewModel>(surface.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var location = Assert.IsType<TextBlock>(surface.FindName("LogPathText"));
                var messages = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
                Assert.Equal(first, location.Text);
                Assert.Contains("first marker", messages.Text);
                logger.CurrentPath = second;
                await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(second, location.Text);
                Assert.Contains("second marker", messages.Text);
                Assert.DoesNotContain("first marker", messages.Text);
            }
            finally { window.Close(); }
        }, token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LogMessageAreaKeepsAccessibleName(bool dialog)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, "messages.log");
            await File.WriteAllTextAsync(path, string.Empty, token);
            var logger = new LoggerStub(path);
            FrameworkElement surface = dialog ? new DebugLogDialog(logger, WpfTestResources.Create()) :
                new DebugLogsPage(logger, WpfTestResources.Create());
            var window = surface as Window ?? new Window { Content = surface };
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var model = Assert.IsType<DebugLogViewModel>(surface.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                var text = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
                var peer = Assert.IsType<TextBoxAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(text));
                Assert.Equal("Diagnostic log contents", peer.GetName());
                await File.AppendAllTextAsync(path, DebugLogReaderTests.Entry("Information", "message marker"), token);
                await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Contains("message marker", text.Text);
                Assert.Equal("Diagnostic log contents", peer.GetName());
            }
            finally { window.Close(); }
        }, token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LogViewerStatusNameTracksActionResult(bool dialog)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, "status.log");
            await File.WriteAllTextAsync(path, string.Empty, token);
            var logger = new LoggerStub(path);
            FrameworkElement surface = dialog ? new DebugLogDialog(logger, WpfTestResources.Create()) :
                new DebugLogsPage(logger, WpfTestResources.Create());
            var window = surface as Window ?? new Window { Content = surface };
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var model = Assert.IsType<DebugLogViewModel>(surface.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                var status = Assert.IsType<TextBlock>(surface.FindName("StatusText"));
                var peer = UIElementAutomationPeer.CreatePeerForElement(status);
                Assert.NotNull(peer);
                foreach (var result in new[] { "First action result", "Second action result" })
                {
                    model.ReportAction(result);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.Equal(result, status.Text);
                    Assert.Equal(result, peer.GetName());
                }
            }
            finally { window.Close(); }
        }, token);
    }

    private sealed class LoggerStub(string path, bool enabled = true) : IDebugFileLogger
    {
        public string CurrentPath { get; set; } = path;
        public int PathReads;
        public bool IsEnabled => enabled;
        public long DroppedMessageCount => 0;
        public string? LastError => null;
        public string? GetCurrentLogFilePath() { PathReads++; return CurrentPath; }
        public string? EnableDebugLogging() => CurrentPath;
        public void DisableDebugLogging() { }
        public DebugLogClearResult ClearLogFile() => throw new InvalidOperationException("Surface tests must not invoke destructive commands.");
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
