using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class LogWheelRoutingTests
{
    [Fact]
    public Task WheelOverLogContents_UsesPageForShortLogs_AndChainsAtTheEndOfLongLogs()
    {
        return WpfTestThread.Run(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "wheel.log");
            await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "short fixture"));
            var page = new DiagnosticsPage(new LoggerStub(path));
            var window = new Window { Content = page, Width = 640, Height = 400, Left = -10000, Top = -10000,
                ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show(); await Idle();
                var field = Descendants(page).OfType<TextBox>().Single(text => text.Name == "LogTextBox");
                var model = Assert.IsType<DebugLogViewModel>(field.DataContext);
                await model.PendingRead; await Idle();
                var scrollers = Ancestors(field).OfType<ScrollViewer>().ToArray();
                var log = scrollers[0]; var outer = scrollers[1];
                Assert.True(outer.ScrollableHeight > 0);
                Assert.Equal(0, log.ScrollableHeight);
                Wheel(field); await Idle();
                Assert.True(outer.VerticalOffset > 0, "Short log contents must not swallow the page's wheel movement.");

                await File.WriteAllTextAsync(path, string.Join('\n', Enumerable.Range(1, 60).Select(index =>
                    DebugLogReaderTests.Entry("Information", $"long fixture {index}"))));
                await model.RefreshAsync(); await Idle();
                Assert.False(field.GetRectFromCharacterIndex(field.Text.Length - 1).IsEmpty);
                window.UpdateLayout(); await Idle();
                outer.ScrollToTop(); log.ScrollToTop(); await Idle();
                Assert.True(log.ScrollableHeight > 0, "Long logs must use a bounded log section, rather than expanding the whole page.");
                Wheel(field); await Idle();
                Assert.True(log.VerticalOffset > 0);
                Assert.Equal(0, outer.VerticalOffset);
                log.ScrollToBottom(); await Idle();
                Wheel(field); await Idle();
                Assert.True(outer.VerticalOffset > 0, "The page must receive further wheel movement at the log section's boundary.");
                Assert.True(field.IsReadOnly);
            }
            finally { window.Close(); Directory.Delete(root, true); }
        }, TestContext.Current.CancellationToken);
    }
    private static void Wheel(TextBox field)
    {
        var renderScope = Descendants(field).OfType<UIElement>().Single(element => element.GetType().Name == "TextBoxView");
        renderScope.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
        { RoutedEvent = Mouse.MouseWheelEvent });
    }
    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    private static IEnumerable<DependencyObject> Ancestors(DependencyObject child)
    {
        for (var current = VisualTreeHelper.GetParent(child); current != null; current = VisualTreeHelper.GetParent(current)) yield return current;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        { var child = VisualTreeHelper.GetChild(parent, i); yield return child; foreach (var nested in Descendants(child)) yield return nested; }
    }
    private sealed class LoggerStub(string path) : IDebugFileLogger
    {
        public bool IsEnabled => true;
        public long DroppedMessageCount => 0;
        public string? LastError => null;
        public string? GetCurrentLogFilePath() => path;
        public string? EnableDebugLogging() => path;
        public void DisableDebugLogging() { }
        public DebugLogClearResult ClearLogFile() => throw new InvalidOperationException("Wheel tests never clear files.");
    }
}
