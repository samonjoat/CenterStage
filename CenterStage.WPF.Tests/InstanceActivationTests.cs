using System.Diagnostics;
using System.Windows.Threading;
using CenterStage.WPF.Services;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class InstanceActivationTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("--startup", true)]
    [InlineData("--background", true)]
    public void OnlyAnExplicitStartupFlagRequestsBackgroundLaunch(string argument, bool background) =>
        Assert.Equal(background, CenterStage.WPF.Program.IsBackgroundLaunch(argument.Length == 0 ? [] : [argument]));

    [Fact]
    public Task AnotherProcess_CanRequestAnExistingWindow_EvenBeforeItsListenerIsReady()
    {
        return WpfTestThread.Run(async () =>
        {
            var name = @"Local\CenterStage.Tests.Activation." + Guid.NewGuid().ToString("N");
            using var activation = new InstanceActivation(name);
            var executable = System.IO.Path.ChangeExtension(typeof(CenterStage.WPF.MainWindow).Assembly.Location, ".exe");
            using var requester = Process.Start(new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true,
                ArgumentList = { "--check-activation", name }
            })!;
            await requester.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, requester.ExitCode);
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var dispatcher = Dispatcher.CurrentDispatcher;
            activation.Listen(dispatcher, () => { Assert.True(dispatcher.CheckAccess()); opened.TrySetResult(); });
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task DisposingTheListener_RejectsQueuedWindowActions()
    {
        return WpfTestThread.Run(async () =>
        {
            var name = @"Local\CenterStage.Tests.Activation." + Guid.NewGuid().ToString("N");
            using var activation = new InstanceActivation(name);
            var requests = 0;
            activation.Listen(Dispatcher.CurrentDispatcher, () => requests++);
            activation.RequestOpen();
            activation.Dispose();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(0, requests);
        }, TestContext.Current.CancellationToken);
    }
}
