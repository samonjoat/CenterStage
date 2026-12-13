using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using TextBox = System.Windows.Controls.TextBox;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class LogWheelRoutingTests
{
    [Fact]
    public async Task WheelOverLogContents_KeepsToolbarAndFooterFixedForShortAndLongLogs()
    {
        using var dir = new TempDir(create: true);
        var path = dir.File("wheel.log");
        await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "short fixture"), TestContext.Current.CancellationToken);
        await ShowAsync(() => new DebugLogsPage(new FakeDebugFileLogger(path), null), async (page, window) =>
        {
            TextBox FirstMessage() => Descendants(page.LogRows).OfType<TextBox>().First(text => text.Name == "LogMessage");
            var model = Assert.IsType<DebugLogViewModel>(page.DataContext);
            await model.PendingRead; await Idle();
            var field = FirstMessage();
            var scrollers = Ancestors(field).OfType<ScrollViewer>().ToArray();
            var log = Assert.Single(scrollers);
            var toolbar = page.LogLevelFilter.TranslatePoint(new Point(), page);
            var footer = page.FileLoggingSwitch.TranslatePoint(new Point(), page);
            Assert.Equal(0, log.ScrollableHeight);
            Wheel(field); await Idle();
            Assert.Equal(0, log.VerticalOffset);

            await File.WriteAllTextAsync(path, string.Join('\n', Enumerable.Range(1, 60).Select(index =>
                DebugLogReaderTests.Entry("Information", $"long fixture {index}"))), TestContext.Current.CancellationToken);
            await model.RefreshAsync(); await Idle();
            field = FirstMessage();
            Assert.False(field.GetRectFromCharacterIndex(field.Text.Length - 1).IsEmpty);
            window.UpdateLayout(); await Idle();
            log.ScrollToTop(); await Idle();
            Assert.True(log.ScrollableHeight > 0, "Long logs must use a bounded log section, rather than expanding the whole page.");
            Wheel(field); await Idle();
            Assert.True(log.VerticalOffset > 0);
            Assert.Equal(toolbar, page.LogLevelFilter.TranslatePoint(new Point(), page));
            log.ScrollToBottom(); await Idle();
            field = FirstMessage();
            Wheel(field); await Idle();
            Assert.Equal(log.ScrollableHeight, log.VerticalOffset, 2);
            Assert.Equal(footer, page.FileLoggingSwitch.TranslatePoint(new Point(), page));
            Assert.True(field.IsReadOnly);
        }, 640, 400);
    }

    private static void Wheel(TextBox field)
    {
        var renderScope = Descendants(field).OfType<UIElement>().Single(element => element.GetType().Name == "TextBoxView");
        renderScope.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = Mouse.MouseWheelEvent });
    }
}
