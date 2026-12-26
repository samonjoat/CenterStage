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

    private static string Messages(DebugLogsPage page) => string.Join("\n",
        Descendants(page.LogRows).OfType<TextBox>().Where(box => box.Name == "LogMessage").Select(box => box.Text));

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
                Assert.Contains("information marker", Messages(surface));
                Assert.Contains(Descendants(surface).OfType<TextBlock>(), item => item.Text == "INFO");
                Assert.Contains(Descendants(surface).OfType<TextBlock>(), item => item.Text == "ERR");
                Assert.Contains(Descendants(surface).OfType<TextBlock>(), item => item.Text == "12:34:56");
                var fullText = Messages(surface);
                Assert.Contains("error marker", fullText);
                Assert.Contains("Fixture.Stack()", fullText);
                var filter = Assert.IsType<ComboBox>(surface.FindName("LogLevelFilter"));
                filter.SelectedItem = filter.Items.Cast<ComboBoxItem>().Single(item => Equals(item.Content, "Error"));
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.Contains("error marker", Messages(surface));
                Assert.Contains("Fixture.Stack()", Messages(surface));
                Assert.DoesNotContain("information marker", Messages(surface));
                filter.SelectedItem = filter.Items.Cast<ComboBoxItem>().Single(item => Equals(item.Content, "All Levels"));
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                await Idle();
                Assert.Equal(fullText, Messages(surface));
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
    public async Task RefreshReflectsWriterShutdownWithoutTogglingLogging()
    {
        var path = await WriteLogAsync("stopped.log", DebugLogReaderTests.Entry("Information", "before stop"));
        var logger = new FakeDebugFileLogger(path);
        await WithLogPageAsync(logger, async (page, model) =>
        {
            Assert.True(page.FileLoggingSwitch.IsChecked);
            var previousChange = page.PendingFileLoggingChange;
            logger.IsEnabled = false;
            logger.LastError = "fixture write failure";
            var refresh = LogicalChildren(page).OfType<Button>().Single(b => Equals(b.Content, "Refresh"));
            refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            await Idle();

            Assert.Contains("Logging off", page.StatusText.Text);
            Assert.Contains("fixture write failure", page.StatusText.Text);
            Assert.False(page.FileLoggingSwitch.IsChecked);
            Assert.Same(previousChange, page.PendingFileLoggingChange);
        });
    }

    [Fact]
    public async Task StoppedLoggerKeepsTheFailureVisibleAfterFolderFeedbackUntilRecovery()
    {
        var path = await WriteLogAsync("restart.log", DebugLogReaderTests.Entry("Information", "restarted"));
        var logger = new FakeDebugFileLogger(path, enabled: false) { LastError = "Disk full" };
        await WithLogPageAsync(logger, async (page, viewer) =>
        {
            Assert.Contains("Disk full", viewer.Status);
            viewer.ReportAction("Opened log folder in File Explorer");
            await Idle();
            Assert.Contains("Opened log folder", page.StatusText.Text);
            Assert.Contains("Disk full", page.EmptyLog.Text);
            Assert.Contains("Enable logging", page.EmptyLog.Text);
            Assert.False(viewer.CanCopy);

            logger.LastError = null;
            logger.IsEnabled = true;
            await viewer.RefreshAsync();
            await Idle();
            Assert.Empty(page.EmptyLog.Text);
            Assert.DoesNotContain("Disk full", viewer.Status);
            Assert.Contains("restarted", viewer.Content);
        });
    }

    [Fact]
    public async Task RefreshButtonShowsAppendedEntry()
    {
        var token = TestContext.Current.CancellationToken;
        var path = await WriteLogAsync("refresh.log", DebugLogReaderTests.Entry("Information", "first marker") + "\n");
        await WithLogPageAsync(new FakeDebugFileLogger(path), async (surface, model) =>
        {
            Assert.Contains("first marker", Messages(surface));
            await File.AppendAllTextAsync(path, DebugLogReaderTests.Entry("Information", "second marker") + "\n", token);
            Assert.DoesNotContain("second marker", Messages(surface));
            var button = LogicalChildren(surface).OfType<Button>().Single(b => Equals(b.Content, "Refresh"));
            ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
            await Idle();
            await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
            await Idle();
            Assert.Contains("second marker", Messages(surface));
            Assert.True(Messages(surface).IndexOf("first marker", StringComparison.Ordinal) >= 0 &&
                Messages(surface).IndexOf("first marker", StringComparison.Ordinal) < Messages(surface).IndexOf("second marker", StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task LogContentsRejectAutomationEdits()
    {
        var path = await WriteLogAsync("readonly.log", DebugLogReaderTests.Entry("Information", "original message"));
        await WithLogPageAsync(new FakeDebugFileLogger(path), (surface, _) =>
        {
            var text = Assert.Single(Descendants(surface.LogRows).OfType<TextBox>(), box => box.Name == "LogMessage");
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
            var button = LogicalChildren(page).OfType<Button>().Single(item => Equals(item.Content, "Folder"));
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
            Assert.DoesNotContain(texts, text => text.Text == "Filter:");
            Assert.Equal("Log level filter", Peer(page.LogLevelFilter).GetName());
            return Task.CompletedTask;
        }, waitForRead: false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearAvailabilityFollowsLoggingSession(bool enabled)
    {
        var path = await WriteLogAsync("clear.log", "fixture");
        await WithLogPageAsync(new FakeDebugFileLogger(path, enabled), async (surface, model) =>
        {
            var button = LogicalChildren(surface).OfType<Button>().Single(b => Equals(b.Content, "Clear"));
            await model.PendingRead; await Idle();
            Assert.Equal("Clear all entries in the current log file", button.ToolTip);
            Assert.Equal(enabled, new ButtonAutomationPeer(button).IsEnabled());
            await File.WriteAllTextAsync(path, "", TestContext.Current.CancellationToken);
            await model.RefreshAsync(); await Idle();
            Assert.False(button.IsEnabled);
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
    public async Task FolderStillIdentifiesTheLogLocationAfterLoggingStops()
    {
        var token = TestContext.Current.CancellationToken;
        var path = await WriteLogAsync("active.log", DebugLogReaderTests.Entry("Information", "active"));
        var logger = new FakeDebugFileLogger(path);
        await WithLogPageAsync(logger, async (page, model) =>
        {
            Assert.Equal(path, page.OpenFolderButton.ToolTip);
            logger.DisableDebugLogging();
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            await Idle();

            var hint = Assert.IsType<string>(page.OpenFolderButton.ToolTip);
            Assert.Contains(Assert.IsType<string>(model.LogFolderPath), hint);
            Assert.DoesNotContain("active.log", hint);
            Assert.Contains("No log file active", hint);
            Assert.Equal(model.CanOpenFolder, page.OpenFolderButton.IsEnabled);
        });
    }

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
            Assert.Null(surface.FindName("LogPathText"));
            var location = Assert.IsType<Button>(surface.FindName("OpenFolderButton"));
            Assert.Equal("Folder", location.Content);
            Assert.Equal(first, model.DisplayPath);
            Assert.Equal(first, Assert.IsType<string>(location.ToolTip));
            Assert.Contains("first marker", Messages(surface));
            logger.CurrentPath = second;
            var loading = model.RefreshAsync();
            // Inspect the folder target before the dispatcher publishes the new file contents.
            Assert.Equal(second, model.DisplayPath);
            Assert.False(model.CanOpenFolder);
            await loading.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.True(model.CanOpenFolder);
            await Idle();
            Assert.Equal(second, model.DisplayPath);
            Assert.Equal(second, Assert.IsType<string>(location.ToolTip));
            Assert.Contains("second marker", Messages(surface));
            Assert.DoesNotContain("first marker", Messages(surface));
        });
    }

    [Fact]
    public async Task LogMessageAreaKeepsAccessibleName()
    {
        var token = TestContext.Current.CancellationToken;
        var path = await WriteLogAsync("messages.log", string.Empty);
        await WithLogPageAsync(new FakeDebugFileLogger(path), async (surface, model) =>
        {
            var peer = Peer(surface.LogRows);
            Assert.Equal("Diagnostic log contents", peer.GetName());
            await File.AppendAllTextAsync(path, DebugLogReaderTests.Entry("Information", "message marker"), token);
            await model.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5), token);
            await Idle();
            Assert.Contains("message marker", Messages(surface));
            Assert.Equal("Diagnostic log contents", peer.GetName());
        });
    }

    [Fact]
    public async Task MissingLogKeepsRetryGuidanceAfterFolderFeedbackUntilReadSucceeds()
    {
        var path = _dir.File("missing.log");
        await WithLogPageAsync(new FakeDebugFileLogger(path), async (page, viewer) =>
        {
            Assert.Contains("Could not load log", viewer.Status);
            Assert.True(viewer.CanOpenFolder);
            viewer.ReportAction("Opened log folder in File Explorer");
            await Idle();
            Assert.Contains("Opened log folder", page.StatusText.Text);
            Assert.Equal("Could not load the log. Select Refresh to try again.", page.EmptyLog.Text);
            Assert.False(viewer.CanCopy);
            Assert.False(viewer.CanClear);

            await WriteLogAsync("missing.log", DebugLogReaderTests.Entry("Information", "recovered"));
            await viewer.RefreshAsync();
            await Idle();
            Assert.Empty(page.EmptyLog.Text);
            Assert.Contains("recovered", viewer.Content);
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

    [Fact]
    public async Task UnclassifiedLogTextCanBeCopiedButDoesNotMatchALevel()
    {
        const string text = "Incomplete diagnostic header";
        var path = await WriteLogAsync("unclassified.log", text);
        await WithLogPageAsync(new FakeDebugFileLogger(path), async (page, viewer) =>
        {
            Assert.Equal(text, Assert.Single(viewer.Rows).Message);
            Assert.True(page.CopyLogButton.IsEnabled);
            Assert.Contains("Unclassified", viewer.Status);
            string? copied = null;
            page.CopyText = value => copied = value;
            page.CopyLogButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(text + Environment.NewLine, copied);

            await viewer.SelectLevel("Error");
            await Idle();
            Assert.Empty(viewer.Rows);
            Assert.False(page.CopyLogButton.IsEnabled);
            Assert.Equal("No matching entries", viewer.EmptyMessage);
        });
    }

    [Fact]
    public async Task ClearRemainsAvailableWhenTheFilterHidesUnclassifiedText()
    {
        var path = await WriteLogAsync("filtered.log", "Incomplete diagnostic header");
        var logger = new FakeDebugFileLogger(path);
        await WithLogPageAsync(logger, async (page, viewer) =>
        {
            var clear = Descendants(page).OfType<Button>().Single(button => Equals(button.Content, "Clear"));
            Assert.True(clear.IsEnabled);
            await viewer.SelectLevel("Error");
            await Idle();
            Assert.Empty(viewer.Rows);
            Assert.False(page.CopyLogButton.IsEnabled);
            Assert.True(clear.IsEnabled);

            await WriteLogAsync("filtered.log", string.Empty);
            await viewer.RefreshAsync();
            await Idle();
            Assert.False(clear.IsEnabled);
            Assert.Equal(0, logger.ClearCalls);
        });
    }

    [Fact]
    public async Task CopyKeepsWarningsAboutMissingLogEntries()
    {
        var path = await WriteLogAsync("limited.log", string.Join("\n", Enumerable.Range(1, 201)
            .Select(i => DebugLogReaderTests.Entry("Information", $"event #{i}."))));
        var logger = new FakeDebugFileLogger(path) { DroppedMessageCount = 7 };
        await WithLogPageAsync(logger, async (page, viewer) =>
        {
            string? copied = null;
            page.CopyText = value => copied = value;
            Assert.Contains("latest 200", viewer.Status);
            page.CopyLogButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Idle();
            Assert.DoesNotContain("event #1.", copied);
            Assert.Contains("event #201.", copied);
            Assert.Contains("Copied", page.StatusText.Text);
            Assert.Contains("latest 200", page.StatusText.Text);
            Assert.Contains("7 entries dropped", page.StatusText.Text);

            logger.DroppedMessageCount = 0;
            await viewer.SelectLevel("Error");
            viewer.ReportAction("Opened folder");
            Assert.Equal("Opened folder", viewer.Status);
        });
    }

    [Fact]
    public async Task CopyFeedbackDistinguishesSelectedRowsFromTheWholePreview()
    {
        var first = DebugLogReaderTests.Entry("Information", "not selected");
        var second = DebugLogReaderTests.Entry("Error", "selected");
        var path = await WriteLogAsync("selection.log", first + "\n" + second);
        await WithLogPageAsync(new FakeDebugFileLogger(path), async (page, viewer) =>
        {
            string? copied = null;
            page.CopyText = value => copied = value;
            page.LogRows.SelectedIndex = 1;
            await Idle();
            System.Windows.Input.ApplicationCommands.Copy.Execute(null, page.LogRows);
            Assert.Equal(second + Environment.NewLine, copied);
            Assert.Equal("Copied selected log entries.", viewer.Status);

            Assert.Contains("Ctrl+C", Assert.IsType<string>(page.CopyLogButton.ToolTip));
            page.CopyLogButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(first + Environment.NewLine + second + Environment.NewLine, copied);
            Assert.Equal("Copied visible log entries.", viewer.Status);
        });
    }

    [Theory]
    [InlineData("Copy")]
    [InlineData("Clear")]
    [InlineData("Ctrl+C")]
    public async Task ActionsAfterRotationRequireReviewOfTheNewLog(string action)
    {
        var path = await WriteLogAsync("rotation.log", DebugLogReaderTests.Entry("Information", "previous file"));
        var logger = new FakeDebugFileLogger(path);
        await WithLogPageAsync(logger, async (page, viewer) =>
        {
            string? copied = null;
            page.CopyText = value => copied = value;
            page.LogRows.SelectedIndex = 0;
            Assert.Contains("previous file", viewer.Content);
            await WriteLogAsync("rotation.log", DebugLogReaderTests.Entry("Information", "replacement file"));
            logger.Generation++;
            if (action == "Ctrl+C")
                System.Windows.Input.ApplicationCommands.Copy.Execute(null, page.LogRows);
            else
            {
                var button = Descendants(page).OfType<Button>().Single(b => Equals(b.Content, action));
                Assert.True(button.IsEnabled);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            await viewer.PendingRead;
            await Idle();
            Assert.Null(copied);
            Assert.Equal(0, logger.ClearCalls);
            Assert.Contains("replacement file", viewer.Content);
            Assert.DoesNotContain("previous file", viewer.Content);
            Assert.Contains("Log changed", page.StatusText.Text);
            Assert.True(viewer.CanCopy);
        });
    }

    [Fact]
    public async Task CopyButtonUsesVisibleFilterAndReportsContentionAndLoggingChanges()
    {
        var path = await WriteLogAsync("copy.log", DebugLogReaderTests.Entry("Information", "hidden") + "\n" +
            DebugLogReaderTests.Entry("Error", "visible") + "\n   at Fixture.Stack()\n");
        await WithLogPageAsync(new FakeDebugFileLogger(path), async (page, viewer) =>
        {
            var copy = page.CopyLogButton;
            Assert.True(copy.IsEnabled);
            string? copied = null;
            page.CopyText = value => copied = value;
            page.LogRows.SelectedIndex = 1;
            await Idle();
            Assert.True(System.Windows.Input.ApplicationCommands.Copy.CanExecute(null, page.LogRows));
            System.Windows.Input.ApplicationCommands.Copy.Execute(null, page.LogRows);
            Assert.Equal(DebugLogReaderTests.Entry("Error", "visible") + Environment.NewLine +
                "   at Fixture.Stack()" + Environment.NewLine, copied);
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Contains("hidden", copied);
            Assert.Contains("visible", copied);
            var filter = page.LogLevelFilter;
            filter.SelectedItem = filter.Items.Cast<ComboBoxItem>().Single(i => Equals(i.Content, "Error"));
            await viewer.PendingRead; await Idle();
            ((IInvokeProvider)Peer(copy).GetPattern(PatternInterface.Invoke)!).Invoke();
            await Idle();
            Assert.Equal(viewer.Content, copied);
            Assert.Contains("visible", copied);
            Assert.Contains("Fixture.Stack()", copied);
            Assert.DoesNotContain("hidden", copied);
            Assert.Equal("Copied visible log entries.", page.StatusText.Text);
            page.CopyText = _ => throw new System.Runtime.InteropServices.COMException("busy");
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Contains("clipboard is busy", viewer.Status);
            filter.SelectedItem = filter.Items.Cast<ComboBoxItem>().Single(i => Equals(i.Content, "Critical"));
            await viewer.PendingRead; await Idle();
            Assert.False(copy.IsEnabled);
            filter.SelectedIndex = 0;
            await viewer.PendingRead; await Idle();
            Assert.True(copy.IsEnabled);
            page.FileLoggingSwitch.IsChecked = false;
            await page.PendingFileLoggingChange; await Idle();
            Assert.False(copy.IsEnabled);
            Assert.Equal("0 entries · Logging off", page.StatusText.Text);
            Assert.Contains("Enable logging below", page.EmptyLog.Text);
            page.FileLoggingSwitch.IsChecked = true;
            await page.PendingFileLoggingChange; await Idle();
            Assert.True(copy.IsEnabled);
            Assert.Contains("visible", Messages(page));
        });
    }

    public void Dispose() => _dir.Dispose();
}
