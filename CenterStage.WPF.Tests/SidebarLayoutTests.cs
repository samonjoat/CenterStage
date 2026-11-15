using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class SidebarLayoutTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AboutAndDiagnostics_StayAtTheBottom_WhenFixedWindowSizeChangesAreAttempted(bool collapsed)
    {
        return WpfTestThread.Run(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
            try
            {
                using var settings = new SettingsService(Path.Combine(root, "settings.json"));
                settings.UpdateSettings(value => value.IsSidebarCollapsed = collapsed);
                using var theme = new ThemeService(settings, () => false, false);
                var window = new CenterStage.WPF.MainWindow(settings, theme)
                { Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show(); await Idle();
                    foreach (var size in new[] { new Size(720, 560), new Size(560, 400), new Size(720, 700) })
                    {
                        window.Width = size.Width; window.Height = size.Height; await Idle();
                        Assert.Equal(720, window.ActualWidth); Assert.Equal(560, window.ActualHeight);
                        var surface = (FrameworkElement)window.Content;
                        var about = (Button)window.FindName("AboutNavButton");
                        var diagnostics = (Button)window.FindName("DiagnosticsNavButton");
                        var exclusions = (Button)window.FindName("ExclusionsNavButton");
                        var a = about.TransformToAncestor(surface).TransformBounds(new Rect(about.RenderSize));
                        var d = diagnostics.TransformToAncestor(surface).TransformBounds(new Rect(diagnostics.RenderSize));
                        var e = exclusions.TransformToAncestor(surface).TransformBounds(new Rect(exclusions.RenderSize));
                        Assert.InRange(surface.ActualHeight - d.Bottom, 0, 12);
                        Assert.Equal(a.Bottom, d.Top, 5);
                        Assert.True(a.Top >= e.Bottom + 8);
                        Assert.Same(about.Parent, diagnostics.Parent);
                        Assert.NotSame(about.Parent, exclusions.Parent);
                        Assert.Equal(48, about.ActualHeight);
                        Assert.Equal(48, diagnostics.ActualHeight);
                    }
                }
                finally { window.Close(); }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }, TestContext.Current.CancellationToken);
    }
    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
}
