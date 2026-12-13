using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class AppDialogTests
{
    [Theory]
    [InlineData("Light", "Escape")]
    [InlineData("Dark", "Cancel")]
    [InlineData("HighContrast", "Accept")]
    public Task ConfirmationIsOwnedAndDefaultsToCancel(string theme, string action) =>
        WithMainWindowAsync(async (window, _) =>
        {
            var dialog = new AppDialog("Reset statistics?",
                "This clears all centering history and application counts for this Windows account, across every period.",
                "Reset statistics", "This cannot be undone.");
            dialog.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
            var check = window.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    Assert.Same(window, dialog.Owner);
                    Assert.True(window.DialogShade.IsVisible);
                    Assert.True(dialog.CancelAction.IsKeyboardFocused);
                    Assert.False(dialog.PrimaryAction.IsDefault);
                    Assert.True(dialog.PrimaryAction.ActualWidth > 80);
                    Assert.Equal("Reset statistics", Peer(dialog.PrimaryAction).GetName());
                    Assert.Equal(((SolidColorBrush)dialog.FindResource("Surface.Card")).Color,
                        ((SolidColorBrush)dialog.Card.Background).Color);
                    Capture(dialog.Card, theme + "-Reset");
                    if (action == "Escape") Assert.True(KeyDown(dialog.CancelAction, Key.Escape));
                    else (action == "Accept" ? dialog.PrimaryAction : dialog.CancelAction)
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            var accepted = dialog.Present(window);
            await check;
            Assert.Equal(action == "Accept", accepted);
            Assert.False(window.DialogShade.IsVisible);
        }, showActivated: true);

    [Fact]
    public async Task ClearButtonAsksBeforeRemovingEvenFilteredEntries()
    {
        using var dir = new TempDir(create: true);
        var path = dir.File("fixture.log");
        File.WriteAllText(path, DebugLogReaderTests.Entry("Information", "sample"));
        var logger = new FakeDebugFileLogger(path);
        await WithLogPageAsync(logger, async (page, _) =>
        {
            var check = page.Dispatcher.InvokeAsync(() =>
            {
                var dialog = Assert.Single(Window.GetWindow(page).OwnedWindows.OfType<AppDialog>());
                try
                {
                    Assert.Equal("Clear diagnostic log?", dialog.Title);
                    Assert.Contains("hidden by your filter", dialog.Body.Text);
                    Capture(dialog.Card, "Light-Clear");
                }
                finally { dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            var clear = LogicalChildren(page).OfType<Button>().Single(b => Equals(b.Content, "Clear"));
            clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await check;
            Assert.Equal(0, logger.ClearCalls);
            Assert.Contains("sample", File.ReadAllText(path));
        });
    }

    internal static void Capture(FrameworkElement root, string name)
    {
        if (Environment.GetEnvironmentVariable("CENTERSTAGE_TEST_RENDERS") is not { } folder) return;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(output);
    }
}
