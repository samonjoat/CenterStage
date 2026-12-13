using System.Windows;
using System.Windows.Controls;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class SidebarLayoutTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AboutAndDiagnostics_StayAtTheBottom_WhenFixedWindowSizeChangesAreAttempted(bool collapsed) =>
        WithMainWindowAsync(async (window, _) =>
        {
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
        }, prepare: s => s.UpdateSettings(v => v.IsSidebarCollapsed = collapsed));
}
