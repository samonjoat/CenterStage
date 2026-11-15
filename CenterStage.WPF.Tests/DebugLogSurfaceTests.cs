using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Window = System.Windows.Window;

namespace CenterStage.WPF.Tests;

public sealed class DebugLogSurfaceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualPageAndDialog_LoadLazily_FilterWholeEntries_AndReleaseTheirModels(bool dialog)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, "fixture.log");
            await File.WriteAllTextAsync(path, DebugLogReaderTests.Entry("Information", "information marker") + "\n" +
                DebugLogReaderTests.Entry("Error", "error marker") + "\n   at Fixture.Stack()\n", token);
            var logger = new LoggerStub(path);
            FrameworkElement surface = dialog ? new CenterStage.WPF.DebugLogDialog(logger, WpfTestResources.Create()) :
                new DebugLogsPage(logger, WpfTestResources.Create());
            Assert.Equal(0, logger.PathReads);
            var window = surface as Window ?? new Window { Content = surface };
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowStyle = WindowStyle.ToolWindow;
            window.Width = 600; window.Height = 400;
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var model = Assert.IsType<DebugLogViewModel>(surface.DataContext);
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.Background);
                var text = Assert.IsType<TextBox>(surface.FindName("LogTextBox"));
                Assert.Contains("information marker", text.Text);
                var filter = Assert.IsType<ComboBox>(surface.FindName("LogLevelFilter"));
                filter.SelectedItem = filter.Items.Cast<ComboBoxItem>().Single(item => Equals(item.Content, "Error"));
                await model.PendingRead.WaitAsync(TimeSpan.FromSeconds(5), token);
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.Contains("error marker", text.Text);
                Assert.Contains("Fixture.Stack()", text.Text);
                Assert.DoesNotContain("information marker", text.Text);
                if (dialog) window.Close();
                else window.Content = null;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(model.CanRefresh);
                Assert.Null(surface.DataContext);
            }
            finally { window.Close(); }
        }, token);
    }

    private sealed class LoggerStub(string path) : IDebugFileLogger
    {
        public int PathReads;
        public bool IsEnabled => true;
        public long DroppedMessageCount => 0;
        public string? LastError => null;
        public string? GetCurrentLogFilePath() { PathReads++; return path; }
        public string? EnableDebugLogging() => path;
        public void DisableDebugLogging() { }
        public DebugLogClearResult ClearLogFile() => throw new InvalidOperationException("Surface tests must not invoke destructive commands.");
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
