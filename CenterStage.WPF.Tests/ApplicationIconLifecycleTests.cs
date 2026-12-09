using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.WPF.Helpers;
using CenterStage.WPF.Services;
using Image = System.Windows.Controls.Image;
using Window = System.Windows.Window;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class ApplicationIconLifecycleTests
{
    [Fact]
    public Task RealLoadedImage_PublishesCompletion_AndRecyclingRejectsTheOldResult()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var loader = new Loader();
            var image = new Image();
            ApplicationIcon.SetLoader(image, loader);
            ApplicationIcon.SetName(image, "first.exe");
            Assert.Empty(loader.Requests);
            var window = Host(image);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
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
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact]
    public Task ActualUnload_CancelsPublicationEvenWhenTheLoaderIgnoresCancellation()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var loader = new Loader();
            var image = new Image();
            ApplicationIcon.SetLoader(image, loader);
            ApplicationIcon.SetName(image, "fixture.exe");
            var window = Host(image);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var pending = ApplicationIcon.Pending(image);
                window.Content = null;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(image.IsLoaded);
                loader.Requests["fixture.exe"].TrySetResult(ApplicationIconCacheTests.Image());
                await pending.WaitAsync(TimeSpan.FromSeconds(5), token);
                Assert.Null(image.Source);
            }
            finally { window.Close(); }
        }, token);
    }

    [Fact]
    public Task InvalidInput_DoesNotReachTheLoaderEvenWhenTheImageIsLoaded()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var loader = new Loader();
            var image = new Image();
            ApplicationIcon.SetLoader(image, loader);
            ApplicationIcon.SetName(image, @"\\untrusted.invalid\share\app.exe");
            var window = Host(image);
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(image.IsLoaded);
                Assert.Empty(loader.Requests);
                Assert.Null(image.Source);
            }
            finally { window.Close(); }
        }, token);
    }

    private static Window Host(Image image) => new()
    {
        Content = image, Width = 80, Height = 80, Left = 100, Top = 100,
        ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow
    };
    private sealed class Loader : IApplicationIconLoader
    {
        public ConcurrentDictionary<string, TaskCompletionSource<ImageSource?>> Requests { get; } = new();
        public Task<ImageSource?> LoadAsync(string name, CancellationToken cancellation) => Requests.GetOrAdd(name,
            _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
    }
}
