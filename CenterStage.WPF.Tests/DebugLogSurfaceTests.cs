using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class DebugLogSurfaceTests : IDisposable
{
    private readonly TempDir _dir = new(create: true);

    private async Task<string> WriteLogAsync(string name, string content)
    {
        var path = _dir.File(name);
        await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        return path;
    }

    [Fact]
    public async Task ActualPage_LoadsLazily_FiltersWholeEntries_AndReleasesItsModel()
    {
        var token = TestContext.Current.CancellationToken;
        var path = await WriteLogAsync("fixture.log", DebugLogReaderTests.Entry("Information", "information marker") + "\n" +
            DebugLogReaderTests.Entry("Error", "error marker") + "\n   at Fixture.Stack()\n");
        var logger = new FakeDebugFileLogger(path);
        await WpfTestThread.Run(async () =>
        {
            var surface = new DebugLogsPage(logger, WpfTestResources.Create());
            Assert.Equal(0, logger.PathReads);
            var window = CreateWindow(surface, 600, 400, offscreen: false, style: WindowStyle.ToolWindow);
            try
            {
                window.Show(); await Idle();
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
                await Idle();
                Assert.Equal(fullText, text.Text);
                window.Content = null;
                await Idle();
                Assert.False(model.CanRefresh);
                Assert.Null(surface.DataContext);
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact]
    public async Task OpenFileIsOmittedFromLogsTab()
    {
        var path = await WriteLogAsync("availability.log", "first");
        await WithLogPageAsync(new FakeDebugFileLogger(path), (page, _) =>
        {
            Assert.DoesNotContain(LogicalChildren(page).OfType<Button>(), item => Equals(item.Content, "Open File"));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task RefreshButtonShowsAppendedEntry()
    {
        var token = TestContext.Current.CancellationToken;
        var path = await WriteLogAsync("refresh.log", DebugLogReaderTests.Entry("Information", "first marker") + "\n");
        await WithLogPageAsync(new FakeDebugFileLogger(path), async (surface, model) =>
        {
            var text = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
            Assert.Contains("first marker", text.Text);
            await File.AppendAllTextAsync(path, DebugLogReaderTests.Entry("Information", "second marker") + "\n", token);
            Assert.DoesNotContain("second marker", text.Text);
            var button = LogicalChildren(surface).OfType<Button>().Single(b => Equals(b.Content, "Refresh"));
            ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
            await Idle();
            await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
            await Idle();
            Assert.Contains("second marker", text.Text);
            Assert.True(text.Text.IndexOf("first marker", StringComparison.Ordinal) >= 0 &&
                text.Text.IndexOf("first marker", StringComparison.Ordinal) < text.Text.IndexOf("second marker", StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task LogContentsRejectAutomationEdits()
    {
        var path = await WriteLogAsync("readonly.log", DebugLogReaderTests.Entry("Information", "original message"));
        await WithLogPageAsync(new FakeDebugFileLogger(path), (surface, _) =>
        {
            var text = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
            var peer = Assert.IsType<TextBoxAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(text));
            var provider = Assert.IsAssignableFrom<IValueProvider>(peer.GetPattern(PatternInterface.Value));
            var original = provider.Value;
            Assert.Contains("original message", original);
            Assert.True(peer.IsEnabled());
            Assert.True(provider.IsReadOnly, "The log viewer must expose its messages as read-only.");
            Assert.Throws<ElementNotEnabledException>(() => provider.SetValue("replacement"));
            Assert.Equal(original, provider.Value);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task OpenFolderTracksDirectoryIndependentlyOfFile() =>
        WithLogPageAsync(new FakeDebugFileLogger(_dir.File("missing.log")), async (page, model) =>
        {
            var token = TestContext.Current.CancellationToken;
            var button = LogicalChildren(page).OfType<Button>().Single(item => Equals(item.Content, "Open Folder"));
            var peer = new ButtonAutomationPeer(button);
            Assert.True(peer.IsEnabled());
            Directory.Delete(_dir.FullPath);
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.False(peer.IsEnabled());
            _dir.EnsureCreated();
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.True(peer.IsEnabled());
        });

    [Fact]
    public Task LogsSubTabOmitsRedundantPageHeading() =>
        WithLogPageAsync(new FakeDebugFileLogger(_dir.File("fixture.log")), (page, _) =>
        {
            var texts = LogicalChildren(page).OfType<TextBlock>().ToList();
            Assert.DoesNotContain(texts, text => text.Text == "Logs");
            var filter = Assert.Single(texts, text => text.Text == "Filter:");
            var peer = UIElementAutomationPeer.CreatePeerForElement(filter);
            Assert.NotNull(peer);
            Assert.Equal(AutomationHeadingLevel.None, peer.GetHeadingLevel());
            return Task.CompletedTask;
        }, waitForRead: false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearAvailabilityFollowsLoggingSession(bool enabled)
    {
        var path = await WriteLogAsync("clear.log", "fixture");
        await WithLogPageAsync(new FakeDebugFileLogger(path, enabled), (surface, _) =>
        {
            var button = LogicalChildren(surface).OfType<Button>().Single(b => Equals(b.Content, "Clear"));
            Assert.Equal(enabled, new ButtonAutomationPeer(button).IsEnabled());
            return Task.CompletedTask;
        }, waitForRead: false);
    }

    [Fact]
    public Task RefreshRemainsAvailableWithoutFileLogging() =>
        WithLogPageAsync(new FakeDebugFileLogger(_dir.File("disabled.log"), enabled: false), (surface, _) =>
        {
            var buttons = LogicalChildren(surface).OfType<Button>().ToArray();
            Assert.True(new ButtonAutomationPeer(buttons.Single(b => Equals(b.Content, "Refresh"))).IsEnabled());
            Assert.False(new ButtonAutomationPeer(buttons.Single(b => Equals(b.Content, "Clear"))).IsEnabled());
            return Task.CompletedTask;
        });

    [Fact]
    public Task LogFilterKeepsAccessibleName() =>
        WithLogPageAsync(new FakeDebugFileLogger(_dir.File("filter.log")), async (surface, _) =>
        {
            var filter = Assert.IsType<ComboBox>(surface.FindName("LogLevelFilter"));
            var peer = Assert.IsType<ComboBoxAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(filter));
            Assert.Equal("Log level filter", peer.GetName());
            filter.SelectedItem = filter.Items.Cast<ComboBoxItem>().Single(item => Equals(item.Content, "Error"));
            await Idle();
            Assert.Equal("Error", Assert.IsType<ComboBoxItem>(filter.SelectedItem).Content);
            Assert.Equal("Log level filter", peer.GetName());
        });

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    [InlineData("HighContrast")]
    public Task SelectedLogFilterItem_UsesContrastingTextForegroundOverSelectedBackground(string theme) => RunAsync(async () =>
    {
        var resources = WpfTestResources.Create();
        resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
        var page = new DebugLogsPage(new FakeDebugFileLogger(_dir.File("contrast.log")), resources);
        var window = CreateWindow(page);
        try
        {
            window.Show(); await Idle();
            var filter = Assert.IsType<ComboBox>(page.FindName("LogLevelFilter"));
            filter.IsDropDownOpen = true;
            await Idle();
            var selected = Assert.IsType<ComboBoxItem>(filter.SelectedItem);
            var border = Assert.IsType<Border>(selected.Template.FindName("ItemBorder", selected));
            var text = Descendants(border).OfType<TextBlock>().Single();
            var bg = Assert.IsType<SolidColorBrush>(border.Background).Color;
            var fg = Assert.IsType<SolidColorBrush>(text.Foreground).Color;
            Assert.Equal(Assert.IsType<SolidColorBrush>(resources["Surface.Control.Selected"]).Color, bg);
            Assert.Equal(Assert.IsType<SolidColorBrush>(resources["Text.Control.Selected"]).Color, fg);
            Assert.NotEqual(bg, fg);
        }
        finally { window.Close(); }
    });

    [Fact]
    public async Task LogLocationFollowsTheActiveFile()
    {
        var token = TestContext.Current.CancellationToken;
        var prefix = new string('w', 80);
        var first = await WriteLogAsync(prefix + "-first.log", DebugLogReaderTests.Entry("Information", "first marker"));
        var second = await WriteLogAsync(prefix + "-second.log", DebugLogReaderTests.Entry("Error", "second marker"));
        var logger = new FakeDebugFileLogger(first);
        await WithLogPageAsync(logger, async (surface, model) =>
        {
            var location = Assert.IsType<TextBlock>(surface.FindName("LogPathText"));
            var messages = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
            Assert.Equal(first, location.Text);
            Assert.Equal(first, Assert.IsType<string>(location.ToolTip));
            Assert.Contains("first marker", messages.Text);
            logger.CurrentPath = second;
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            await Idle();
            Assert.Equal(second, location.Text);
            Assert.Equal(second, Assert.IsType<string>(location.ToolTip));
            Assert.Contains("second marker", messages.Text);
            Assert.DoesNotContain("first marker", messages.Text);
        });
    }

    [Fact]
    public async Task LogMessageAreaKeepsAccessibleName()
    {
        var token = TestContext.Current.CancellationToken;
        var path = await WriteLogAsync("messages.log", string.Empty);
        await WithLogPageAsync(new FakeDebugFileLogger(path), async (surface, model) =>
        {
            var text = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
            var peer = Assert.IsType<TextBoxAutomationPeer>(UIElementAutomationPeer.CreatePeerForElement(text));
            Assert.Equal("Diagnostic log contents", peer.GetName());
            await File.AppendAllTextAsync(path, DebugLogReaderTests.Entry("Information", "message marker"), token);
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            await Idle();
            Assert.Contains("message marker", text.Text);
            Assert.Equal("Diagnostic log contents", peer.GetName());
        });
    }

    [Fact]
    public async Task LogViewerStatusNameTracksActionResult()
    {
        var path = await WriteLogAsync("status.log", string.Empty);
        await WithLogPageAsync(new FakeDebugFileLogger(path), async (surface, model) =>
        {
            var status = Assert.IsType<TextBlock>(surface.FindName("StatusText"));
            var peer = UIElementAutomationPeer.CreatePeerForElement(status);
            Assert.NotNull(peer);
            foreach (var result in new[] { "First action result", "Second action result" })
            {
                model.ReportAction(result);
                await Idle();
                Assert.Equal(result, status.Text);
                Assert.Equal(result, peer.GetName());
            }
        });
    }

    public void Dispose() => _dir.Dispose();
}
