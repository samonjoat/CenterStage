using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;

namespace CenterStage.WPF.Tests;

// Native rendering fixtures share WpfTestThread's single Application/dispatcher.
[Collection("Application resources")]
public sealed class LogRenderingTests
{
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task ActualReaders_StartAtDeclaredTopInset_AndRetainSelectionAndScrolling(string theme) => RunAsync(async token =>
    {
        using var dir = new TempDir(create: true);
        var path = dir.File("fixture.log");
        await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "first owned line") + "\n" +
            DebugLogReaderTests.Entry("Error", "last owned line"), token);
        var resources = WpfTestResources.Create();
        resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
        var surface = new DebugLogsPage(new FakeDebugFileLogger(path), resources);
        var window = CreateWindow(surface, 544, 303, style: WindowStyle.None);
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
            Assert.Equal(new Thickness(10), field.Padding);
            Assert.True(StartsAtTopInset(field));
            var originalText = field.Text;
            var originalSize = field.RenderSize;
            var originalX = field.GetRectFromCharacterIndex(0).X;

            // The compact template owns the content host. Moving that host must fail the first-line check.
            Assert.Equal(VerticalAlignment.Top, field.VerticalContentAlignment);
            var host = Assert.IsType<ScrollViewer>(field.Template.FindName("PART_ContentHost", field));
            var inset = host.Margin;
            host.Margin = new Thickness(inset.Left, inset.Top + 8, inset.Right, inset.Bottom); await Idle();
            Assert.False(StartsAtTopInset(field));
            host.Margin = inset; await Idle();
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
    });

    private static bool StartsAtTopInset(TextBox field)
    {
        var rect = field.GetRectFromCharacterIndex(0);
        return !rect.IsEmpty && Math.Abs(rect.Top - field.Padding.Top) <= 1 / VisualTreeHelper.GetDpi(field).DpiScaleY;
    }
}
