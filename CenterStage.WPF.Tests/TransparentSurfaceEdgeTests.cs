using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;

namespace CenterStage.WPF.Tests;

// Surfaces hosted in per-pixel transparent windows/popups show whatever lies behind
// them through any partially covered pixel. At 125% a 1-DIP outline covers 1.25 device
// pixels; the ring where outline and fill meet must still be fully opaque.
[Collection("Application resources")]
public sealed class TransparentSurfaceEdgeTests
{
    private const double Dpi = 120;

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var surface in new[] { "Dialog", "Notification", "Dropdown", "ToolTip" })
            foreach (var theme in new[] { "Light", "Dark", "HighContrast" })
                data.Add(surface, theme);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public Task OutlineAndFillLeaveNoSeeThroughRingAt125Percent(string surface, string theme) => RunAsync(() =>
    {
        var host = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        // Styles come from the test Application's compiled resources, as in the app; the
        // palette is overridden per theme.
        host.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
        var (rendered, frame) = Mount(surface, host);
        var root = rendered.Parent is null ? rendered : host;
        root.Measure(new Size(600, 400));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
        Assert.True(frame.BorderThickness.Left > 0 && frame.CornerRadius.TopLeft > 0,
            $"surface lost its outline or radius: {frame.BorderThickness} / {frame.CornerRadius} / {frame.Name}");

        var actual = Alpha(rendered);
        var reference = Alpha(PlainBorderLike(frame, host));
        Assert.Equal(reference.Length, actual.Length);

        // The accepted silhouette (fully transparent corner pixels) is unchanged.
        var silhouetteDiffs = actual.Select((a, i) => (a == 0) != (reference[i] == 0)).Count(d => d);
        Assert.Equal(0, silhouetteDiffs);

        int w = PixelSize(rendered.ActualWidth), h = PixelSize(rendered.ActualHeight);
        // Mid-edge pixels one device pixel inside the outer edge: the outline/fill junction.
        var junction = new[] { (1, h / 2), (w - 2, h / 2), (w / 2, 1), (w / 2, h - 2) }
            .Select(p => actual[p.Item2 * w + p.Item1]).ToArray();
        Assert.All(junction, alpha => Assert.Equal(255, alpha));
    });

    private static (FrameworkElement Rendered, Border Frame) Mount(string surface, Grid host)
    {
        switch (surface)
        {
            case "Dialog":
            {
                var dialog = new AppDialog("Reset statistics?", "This clears all centering history.");
                var card = dialog.Card; dialog.Content = null;
                card.Width = 364; card.Height = 160;
                host.Children.Add(card);
                return (card, card);
            }
            case "Notification":
            {
                var notice = new NotificationWindow();
                var card = notice.Card; notice.Content = null;
                card.Width = 304; card.Height = 100;
                host.Children.Add(card);
                return (card, card);
            }
            case "Dropdown":
            {
                var combo = new ComboBox { Width = 200 };
                host.Children.Add(combo);
                combo.ApplyTemplate();
                var popup = Assert.IsType<Popup>(combo.Template.FindName("PART_Popup", combo));
                var border = Assert.IsAssignableFrom<Border>(popup.Child);
                popup.Child = null;
                host.Children.Remove(combo);
                border.Width = 200; border.Height = 120;
                host.Children.Add(border);
                return (border, border);
            }
            default:
            {
                // A ToolTip cannot have a parent; render it as its own root with the same resources.
                var tip = new ToolTip { Content = "Center the active window", Width = 160, Height = 40 };
                tip.Resources.MergedDictionaries.Add(host.Resources);
                tip.Style = (Style)tip.FindResource(typeof(ToolTip));
                tip.ApplyTemplate();
                return (tip, Assert.IsAssignableFrom<Border>(VisualTreeHelper.GetChild(tip, 0)));
            }
        }
    }

    private static Border PlainBorderLike(Border frame, Grid host)
    {
        var plain = new Border
        {
            Width = frame.ActualWidth, Height = frame.ActualHeight,
            CornerRadius = frame.CornerRadius, BorderThickness = frame.BorderThickness,
            Background = frame.Background, BorderBrush = frame.BorderBrush,
        };
        host.Children.Clear();
        host.Children.Add(plain);
        host.Measure(new Size(600, 400));
        host.Arrange(new Rect(host.DesiredSize));
        host.UpdateLayout();
        return plain;
    }

    private static int PixelSize(double dips) => (int)Math.Ceiling(dips * Dpi / 96);

    private static byte[] Alpha(FrameworkElement element)
    {
        int w = PixelSize(element.ActualWidth), h = PixelSize(element.ActualHeight);
        var bitmap = new RenderTargetBitmap(w, h, Dpi, Dpi, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var pixels = new byte[w * h * 4];
        bitmap.CopyPixels(pixels, w * 4, 0);
        return Enumerable.Range(0, w * h).Select(i => pixels[i * 4 + 3]).ToArray();
    }
}
