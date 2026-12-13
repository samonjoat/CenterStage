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
            TextBox[] Messages() => Descendants(surface.LogRows).OfType<TextBox>()
                .Where(box => box.Name == "LogMessage").ToArray();
            var field = Messages().First();
            Assert.Equal("first owned line", field.Text);
            Assert.Equal("last owned line", Messages().Last().Text);
            Assert.True(StartsAtTopInset(field, surface));
            var originalX = field.TranslatePoint(new Point(), surface.LogRows).X;
            var originalSize = field.RenderSize;
            Assert.Equal(VerticalAlignment.Top, field.VerticalContentAlignment);
            var host = Assert.IsType<ScrollViewer>(field.Template.FindName("PART_ContentHost", field));
            host.Margin = new Thickness(0, 8, 0, 0); await Idle();
            Assert.False(StartsAtTopInset(field, surface));
            host.Margin = new Thickness(0); await Idle();
            Assert.True(StartsAtTopInset(field, surface));
            Assert.Equal(originalSize, field.RenderSize);
            Assert.Equal(originalX, field.TranslatePoint(new Point(), surface.LogRows).X);
            Assert.Equal("first owned line", field.Text);

            FocusManager.SetFocusedElement(window, field);
            Assert.Same(field, FocusManager.GetFocusedElement(window));
            field.Select(0, "first owned line".Length);
            Assert.Equal("first owned line", field.SelectedText);
            Assert.True(field.IsReadOnly);
            Assert.True(ApplicationCommands.Copy.CanExecute(null, field));

            var longer = string.Join('\n', Enumerable.Range(1, 60)
                .Select(i => DebugLogReaderTests.Entry("Information", $"owned line {i:00} " + new string('x', i == 1 ? 200 : 10))));
            await File.WriteAllTextAsync(path, longer, token);
            await model.RefreshAsync(); await Idle();
            field = Messages().First();
            Assert.True(StartsAtTopInset(field, surface));
            Assert.Equal(TextWrapping.Wrap, field.TextWrapping);
            Assert.True(field.LineCount > 1);
            var scrolling = Ancestors(field).OfType<ScrollViewer>().First(view => view.ScrollableHeight > 0);
            Assert.Equal(0, scrolling.ScrollableWidth);
            scrolling.ScrollToBottom(); await Idle();
            Assert.True(scrolling.VerticalOffset > 0);
            Assert.InRange(Math.Abs(scrolling.VerticalOffset - scrolling.ScrollableHeight), 0, 1);
            Assert.Contains(Messages(), box => box.Text.StartsWith("owned line 60", StringComparison.Ordinal));
            scrolling.ScrollToTop(); await Idle();
            Assert.Equal(0, scrolling.VerticalOffset);

            await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "short again"), token);
            await model.RefreshAsync(); await Idle();
            field = Assert.Single(Messages());
            Assert.Equal("short again", field.Text);
            Assert.True(StartsAtTopInset(field, surface));
            Assert.Equal(originalX, field.TranslatePoint(new Point(), surface.LogRows).X);
        }
        finally { window.Close(); }
    });

    private static bool StartsAtTopInset(TextBox field, DebugLogsPage page)
    {
        var rect = field.GetRectFromCharacterIndex(0);
        if (rect.IsEmpty) return false;
        var start = field.TranslatePoint(rect.TopLeft, page.LogRows);
        return Math.Abs(start.Y - 5) <= 1 / VisualTreeHelper.GetDpi(field).DpiScaleY;
    }
}
