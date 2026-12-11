using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CenterStage.WPF.Views;

namespace CenterStage.WPF.Tests;

// Native rendering fixtures share WpfTestThread's single Application/dispatcher.
[Collection("Application resources")]
public sealed class ExclusionRenderingTests
{
    [Fact]
    public Task ExclusionSearch_FiltersWithoutChangingSavedRules()
    {
        return WpfTestThread.Run(async () =>
        {
            var directory = System.IO.Directory.CreateTempSubdirectory("CenterStage.Tests.");
            var path = System.IO.Path.Combine(directory.FullName, "settings.json");
            try
            {
                using var settings = new CenterStage.Core.Settings.SettingsService(path);
                using var theme = new CenterStage.Core.Services.ThemeService(settings, () => false, false);
                using var model = new CenterStage.WPF.ViewModels.SettingsViewModel(settings.LoadSettings(), settings, theme);
                string[] expected = ["editor.exe", "player.exe"];
                foreach (var name in expected) model.AddExclusion(name);
                var page = new ExclusionsPage { DataContext = model };
                page.Resources.MergedDictionaries.Add(WpfTestResources.Create());
                var window = new Window { Content = page, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show(); await Idle();
                    var search = Assert.IsType<TextBox>(page.FindName("SearchTextBox"));
                    var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
                    Assert.Equal(expected, list.Items.Cast<string>().Order());
                    search.Text = "  DiT  "; await Idle();
                    Assert.Equal("editor.exe", Assert.Single(list.Items.Cast<string>()));
                    AssertSavedRules();
                    search.Clear(); await Idle();
                    Assert.Equal(expected, list.Items.Cast<string>().Order());
                    AssertSavedRules();
                }
                finally { window.Close(); }

                void AssertSavedRules()
                {
                    using var reopened = new CenterStage.Core.Settings.SettingsService(path);
                    Assert.Equal(expected, reopened.LoadSettings().GetExcludedApplications().Order());
                }
            }
            finally { directory.Delete(true); }
        }, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task RoundedOutline_RemainsVisibleWithEmptyAndSelectedContents_AfterWidthChanges(string theme)
    {
        return WpfTestThread.Run(async () =>
        {
            var page = new ExclusionsPage();
            page.Resources.MergedDictionaries.Add(WpfTestResources.Create());
            page.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
            var window = new Window { Content = page, Width = 640, Height = 620, Left = -10000, Top = -10000,
                ShowActivated = false, ShowInTaskbar = false };
            window.SetResourceReference(Window.BackgroundProperty, "Surface.Window");
            try
            {
                window.Show(); await Idle();
                var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
                var frame = Assert.IsType<Border>(page.FindName("ExclusionListFrame"));
                Assert.Equal(new CornerRadius(6), frame.CornerRadius);
                Assert.Equal(new Thickness(1), frame.BorderThickness);
                Assert.Equal(180, frame.ActualHeight);
                foreach (var width in new[] { 640d, 560d, 720d })
                {
                    window.Width = width; await Idle();
                    list.ItemsSource = Array.Empty<string>(); await Idle();
                    Assert.Equal(0, await OverpaintedOutlineSamples(page, frame, list));

                    list.ItemsSource = Enumerable.Range(1, 10).Select(i => $"rendering-fixture-{i:00}.exe").ToArray();
                    list.SelectedIndex = 0; await Idle();
                    Assert.Equal(0, await OverpaintedOutlineSamples(page, frame, list));
                    var item = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(0));
                    Assert.True(item.IsSelected);
                    Assert.NotNull(item.FocusVisualStyle);
                    var rowBounds = item.TransformToAncestor(list).TransformBounds(new Rect(item.RenderSize));
                    var rowCenter = new Point(rowBounds.Left + rowBounds.Width / 2, rowBounds.Top + rowBounds.Height / 2);
                    var rowHit = Assert.IsAssignableFrom<DependencyObject>(list.InputHitTest(rowCenter));
                    Assert.Same(item, Ancestors(rowHit).OfType<ListBoxItem>().FirstOrDefault());

                    // The original uncontained paint must fail the same visible-outline check.
                    var clip = list.Clip;
                    list.Clip = null;
                    Assert.True(await OverpaintedOutlineSamples(page, frame, list) > 0);
                    list.Clip = clip;

                    list.ScrollIntoView(list.Items[^1]); await Idle();
                    var last = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(9));
                    // Selection belongs to the item-data peer exposed by the list,
                    // rather than the realized container's visual-only peer.
                    var listPeer = FrameworkElementAutomationPeer.CreatePeerForElement(list)!;
                    // The list peer caches its children between rounds. Each round replaces ItemsSource with
                    // new, equal strings, so a cached item peer can outlive its weakly held data item and
                    // report an empty name (seen on the GitHub runner). Read the list's current children.
                    listPeer.ResetChildrenCache();
                    var children = listPeer.GetChildren() ?? new List<AutomationPeer>();
                    var matches = children.Where(child => child.GetName() == (string)list.Items[9]).ToList();
                    if (matches.Count != 1)
                    {
                        // Diagnostics only: the failure below stands regardless of what a fresh read shows.
                        var cached = string.Join(", ", children.Select(child => child is ItemAutomationPeer itemPeer
                            ? $"'{child.GetName()}' item {(itemPeer.Item is null ? "gone" : "alive")}" : child.GetType().Name));
                        var realized = string.Join(", ", Enumerable.Range(0, list.Items.Count).Where(i => list.ItemContainerGenerator.ContainerFromIndex(i) != null));
                        listPeer.ResetChildrenCache();
                        var fresh = listPeer.GetChildren() ?? new List<AutomationPeer>();
                        Assert.Fail($"Expected exactly one automation child named '{list.Items[9]}' at width {width}, found {matches.Count}. " +
                            $"ClientsAreListening={AutomationInteropProvider.ClientsAreListening}; cached children ({children.Count}): {cached}; " +
                            $"realized indexes: {realized}; fresh read after ResetChildrenCache ({fresh.Count}): " +
                            string.Join(", ", fresh.Select(child => $"'{child.GetName()}'")));
                    }
                    var peer = matches[0];
                    Assert.IsAssignableFrom<ISelectionItemProvider>(peer.GetPattern(PatternInterface.SelectionItem)).Select();
                    await Idle();
                    Assert.Equal(9, list.SelectedIndex);
                    Assert.True(last.IsSelected);
                    Assert.Equal(0, await OverpaintedOutlineSamples(page, frame, list));
                    var scrollbar = Descendants(list).OfType<ScrollBar>().Single(bar => bar.Orientation == Orientation.Vertical && bar.IsVisible);
                    var scrollBounds = scrollbar.TransformToAncestor(list).TransformBounds(new Rect(scrollbar.RenderSize));
                    var scrollCenter = new Point(scrollBounds.Left + scrollBounds.Width / 2, scrollBounds.Top + scrollBounds.Height / 2);
                    var scrollHit = Assert.IsAssignableFrom<DependencyObject>(list.InputHitTest(scrollCenter));
                    Assert.Same(scrollbar, Ancestors(scrollHit).OfType<ScrollBar>().FirstOrDefault());
                    Assert.True(list.Clip.FillContains(scrollCenter));
                    Assert.Equal(178, list.ActualHeight);
                    Assert.Equal(frame.ActualWidth - 2, list.ActualWidth, 5);
                }
                // Clipping the list must not alter the neighbouring editors' accepted insets.
                foreach (var name in new[] { "SearchTextBox", "ExclusionTextBox" })
                {
                    var field = Assert.IsType<TextBox>(page.FindName(name));
                    field.Text = "notepad.exe"; await Idle();
                    Assert.Equal(11, field.GetRectFromCharacterIndex(0).X, 5);
                    Assert.Equal(36, field.ActualHeight);
                }
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);
    }

    private static async Task<int> OverpaintedOutlineSamples(FrameworkElement root, Border frame, ListBox list)
    {
        list.Visibility = Visibility.Hidden; await Idle();
        var reference = Render(root);
        list.Visibility = Visibility.Visible; await Idle();
        var actual = Render(root);
        var origin = frame.TranslatePoint(new Point(), root);
        var scale = VisualTreeHelper.GetDpi(root).DpiScaleX;
        int count = 0;
        // These points lie on the existing curved outline, outside its content contour.
        // The reference is the actual unchanged frame with its child hidden, not a second
        // invocation of the production clipping code or a snapshot approved by this test.
        foreach (var point in new[] { new Point(2, 2), new Point(frame.ActualWidth - 2, 2),
            new Point(2, frame.ActualHeight - 2), new Point(frame.ActualWidth - 2, frame.ActualHeight - 2) })
        {
            double dx = (origin.X + point.X) * scale, dy = (origin.Y + point.Y) * scale;
            int x = point.X > frame.ActualWidth / 2 ? (int)Math.Floor(dx) : (int)Math.Ceiling(dx) - 1;
            int y = point.Y > frame.ActualHeight / 2 ? (int)Math.Floor(dy) : (int)Math.Ceiling(dy) - 1;
            var expected = Pixel(reference, x, y); var observed = Pixel(actual, x, y);
            if (expected.Zip(observed).Any(pair => Math.Abs(pair.First - pair.Second) > 2)) count++;
        }
        return count;
    }

    private static RenderTargetBitmap Render(FrameworkElement root)
    {
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(root); return bitmap;
    }
    private static byte[] Pixel(BitmapSource bitmap, int x, int y)
    {
        var pixel = new byte[4]; bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0); return pixel;
    }
    private static async Task Idle() => await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    private static IEnumerable<DependencyObject> Ancestors(DependencyObject child)
    {
        for (DependencyObject? current = child; current != null; current = VisualTreeHelper.GetParent(current)) yield return current;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i); yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
