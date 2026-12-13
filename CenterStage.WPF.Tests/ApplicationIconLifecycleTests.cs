using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using CenterStage.WPF.Helpers;
using CenterStage.WPF.Services;
using static CenterStage.WPF.Tests.WpfTestHost;
using Image = System.Windows.Controls.Image;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class ApplicationIconLifecycleTests
{
    [Fact]
    public Task RealLoadedImage_PublishesCompletion_AndRecyclingRejectsTheOldResult() => RunAsync(async token =>
    {
        var loader = new Loader();
        var image = new Image();
        ApplicationIcon.SetLoader(image, loader);
        ApplicationIcon.SetName(image, "first.exe");
        Assert.Empty(loader.Requests);
        await ShowInWindowAsync(image, async _ =>
        {
            Assert.True(image.IsLoaded);
            var first = ApplicationIcon.Pending(image);
            Assert.False(first.IsCompleted);
            Assert.Null(image.Source);
            ApplicationIcon.SetName(image, "second.exe");
            var second = ApplicationIcon.Pending(image);
            var expected = ApplicationIconCacheTests.Image();
            loader.Requests["second.exe"].TrySetResult(expected);
            await second.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Same(expected, image.Source);
            loader.Requests["first.exe"].TrySetResult(ApplicationIconCacheTests.Image());
            await first.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Same(expected, image.Source);
        }, 80, 80, offscreen: false, style: WindowStyle.ToolWindow);
    });

    [Fact]
    public Task ActualUnload_CancelsPublicationEvenWhenTheLoaderIgnoresCancellation() => RunAsync(async token =>
    {
        var loader = new Loader();
        var image = new Image();
        ApplicationIcon.SetLoader(image, loader);
        ApplicationIcon.SetName(image, "fixture.exe");
        await ShowInWindowAsync(image, async (_, window) =>
        {
            var pending = ApplicationIcon.Pending(image);
            window.Content = null;
            await Idle();
            Assert.False(image.IsLoaded);
            loader.Requests["fixture.exe"].TrySetResult(ApplicationIconCacheTests.Image());
            await pending.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Null(image.Source);
        }, 80, 80, offscreen: false, style: WindowStyle.ToolWindow);
    });

    [Fact]
    public Task InvalidInput_DoesNotReachTheLoaderEvenWhenTheImageIsLoaded() => RunAsync(async () =>
    {
        var loader = new Loader();
        var image = new Image();
        ApplicationIcon.SetLoader(image, loader);
        ApplicationIcon.SetName(image, @"\\untrusted.invalid\share\app.exe");
        await ShowInWindowAsync(image, _ =>
        {
            Assert.True(image.IsLoaded);
            Assert.Empty(loader.Requests);
            Assert.Null(image.Source);
        }, 80, 80);
    });

    private sealed class Loader : IApplicationIconLoader
    {
        public ConcurrentDictionary<string, TaskCompletionSource<ImageSource?>> Requests { get; } = new();
        public Task<ImageSource?> LoadAsync(string name, CancellationToken cancellation) => Requests.GetOrAdd(name,
            _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
    }
}
