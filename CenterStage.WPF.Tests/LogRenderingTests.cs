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

// Native rendering fixtures share WpfTestThread's single Application/dispatcher.
[Collection("Application resources")]
public sealed class LogRenderingTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("Light", false)]
    [InlineData("Dark", false)]
    [InlineData("HighContrast", false)]
    [InlineData("Light", true)]
    [InlineData("Dark", true)]
    [InlineData("HighContrast", true)]
    public Task ActualReaders_StartAtDeclaredTopInset_AndRetainSelectionAndScrolling(string theme, bool dialog)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, "fixture.log");
            await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "first owned line") + "\n" +
                DebugLogReaderTests.Entry("Error", "last owned line"), token);
            var resources = WpfTestResources.Create();
            resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
            var logger = new LoggerStub(path);
            FrameworkElement surface = dialog ? new CenterStage.WPF.DebugLogDialog(logger, resources) : new DebugLogsPage(logger, resources);
            var window = surface as Window ?? new Window { Content = surface };
            window.Left = -10000; window.Top = -10000; window.ShowActivated = false; window.ShowInTaskbar = false;
            window.Width = 720; window.Height = 620;
            window.SetResourceReference(Window.BackgroundProperty, "Surface.Window");
            window.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text.Primary");
            try
            {
                window.Show(); await Idle();
                var model = Assert.IsType<DebugLogViewModel>(surface.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token); await Idle();
                var field = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
                Assert.Contains("first owned line", field.Text);
                Assert.Contains("last owned line", field.Text);
                Assert.Equal(new Thickness(dialog ? 12 : 16), field.Padding);
                Assert.True(StartsAtTopInset(field));
                var originalText = field.Text;
                var originalSize = field.RenderSize;
                var originalX = field.GetRectFromCharacterIndex(0).X;

                // Restoring the original inherited value must break the real first-line check.
                field.VerticalContentAlignment = VerticalAlignment.Stretch; await Idle();
                Assert.False(StartsAtTopInset(field));
                field.VerticalContentAlignment = VerticalAlignment.Top; await Idle();
                Assert.True(StartsAtTopInset(field));
                Assert.Equal(originalSize, field.RenderSize);
                Assert.Equal(originalX, field.GetRectFromCharacterIndex(0).X);
                Assert.Equal(originalText, field.Text);

                FocusManager.SetFocusedElement(window, field);
                Assert.Same(field, FocusManager.GetFocusedElement(window));
                field.Select(originalText.IndexOf("first owned line", StringComparison.Ordinal), "first owned line".Length);
                Assert.Equal("first owned line", field.SelectedText);
                Assert.True(field.IsReadOnly);
                // Check actual Copy command availability without overwriting the user's clipboard.
                Assert.True(ApplicationCommands.Copy.CanExecute(null, field));

                var longer = string.Join('\n', Enumerable.Range(1, 60)
                    .Select(i => DebugLogReaderTests.Entry("Information", $"owned line {i:00} " + new string('x', i == 1 ? 200 : 10))));
                await File.WriteAllTextAsync(path, longer, token);
                await model.RefreshAsync(); await Idle();
                Assert.Contains("owned line 60", field.Text);
                Assert.True(StartsAtTopInset(field));
                Assert.Equal(TextWrapping.NoWrap, field.TextWrapping);
                // TextBox lays out a long read incrementally. Realize its last line
                // before testing the scroll endpoint against the final content extent.
                Assert.False(field.GetRectFromCharacterIndex(field.Text.Length - 1).IsEmpty);
                window.UpdateLayout(); await Idle();
                var scrolling = Ancestors(field).OfType<ScrollViewer>().First(view => view.ScrollableHeight > 0);
                scrolling.ScrollToBottom(); await Idle();
                Assert.True(scrolling.VerticalOffset > 0);
                Assert.InRange(Math.Abs(scrolling.VerticalOffset - scrolling.ScrollableHeight), 0, 1);
                scrolling.ScrollToTop(); await Idle();
                Assert.Equal(0, scrolling.VerticalOffset);
                var horizontal = Ancestors(field).OfType<ScrollViewer>().First(view => view.ScrollableWidth > 0);
                horizontal.ScrollToRightEnd(); await Idle();
                Assert.True(horizontal.HorizontalOffset > 0);
                horizontal.ScrollToLeftEnd(); await Idle();
                Assert.Equal(0, horizontal.HorizontalOffset);

                // Returning from a long read must not leave a stale scroll position or center short text.
                await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "short again"), token);
                await model.RefreshAsync(); await Idle();
                Assert.Contains("short again", field.Text);
                Assert.True(StartsAtTopInset(field));
                Assert.Equal(originalX, field.GetRectFromCharacterIndex(0).X);
            }
            finally { window.Close(); }
        }, token);
    }

    private static bool StartsAtTopInset(TextBox field)
    {
        var rect = field.GetRectFromCharacterIndex(0);
        return !rect.IsEmpty && Math.Abs(rect.Top - field.Padding.Top) <= 1 / VisualTreeHelper.GetDpi(field).DpiScaleY;
    }
    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    private static IEnumerable<DependencyObject> Ancestors(DependencyObject child)
    {
        for (var current = VisualTreeHelper.GetParent(child); current != null; current = VisualTreeHelper.GetParent(current)) yield return current;
    }
    private sealed class LoggerStub(string path) : IDebugFileLogger
    {
        public bool IsEnabled => true;
        public long DroppedMessageCount => 0;
        public string? LastError => null;
        public string? GetCurrentLogFilePath() => path;
        public string? EnableDebugLogging() => path;
        public void DisableDebugLogging() { }
        public DebugLogClearResult ClearLogFile() => throw new InvalidOperationException("Rendering tests must not clear logs.");
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
