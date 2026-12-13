using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;

namespace CenterStage.WPF.Tests;

// Native rendering fixtures share WpfTestThread's single Application/dispatcher.
[Collection("Application resources")]
public sealed class ExclusionRenderingTests
{
    [Fact]
    public Task ExclusionSearch_FiltersWithoutChangingSavedRules() => WithSettingsPageAsync<ExclusionsPage>(async (page, model, settings) =>
    {
        string[] expected = ["editor.exe", "player.exe"];
        foreach (var name in expected) model.AddExclusion(name);
        await Idle();
        var search = Assert.IsType<TextBox>(page.FindName("SearchTextBox"));
        var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
        Assert.Equal(expected, list.Items.Cast<string>().Order());
        Assert.Equal("2 rules", page.RuleCountText.Text);
        Assert.False(page.RemoveButton.IsEnabled);
        Assert.Equal("Select an app to remove", page.RemoveHintText.Text);
        search.Text = "  DiT  "; await Idle();
        Assert.Equal("1 of 2 rules", page.RuleCountText.Text);
        list.SelectedIndex = 0; await Idle();
        Assert.True(page.RemoveButton.IsEnabled);
        Assert.Equal("Press Remove or Del key", page.RemoveHintText.Text);
        Assert.Equal("editor.exe", Assert.Single(list.Items.Cast<string>()));
        AssertSavedRules();
        search.Clear(); await Idle();
        Assert.Equal(expected, list.Items.Cast<string>().Order());
        AssertSavedRules();

        void AssertSavedRules()
        {
            using var reopened = new CenterStage.Core.Settings.SettingsService(settings.SettingsPath);
            Assert.Equal(expected, reopened.LoadSettings().GetExcludedApplications().Order());
        }
    }, configurePage: page => page.Resources.MergedDictionaries.Add(WpfTestResources.Create()));

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task SelectionKeepsItsColorsWhenFocusLeavesTheList(string theme) =>
        WithSettingsPageAsync<ExclusionsPage>(async (page, _, _) =>
        {
            var list = page.ExclusionListBox;
            list.SelectedIndex = 0;
            var row = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(0));
            foreach (var active in new[] { true, false })
            {
                Assert.True(active ? row.Focus() : page.SearchTextBox.Focus());
                await Idle();
                Assert.Equal(active, Selector.GetIsSelectionActive(row));
                Assert.True(row.IsSelected);
                Assert.Equal(Assert.IsType<SolidColorBrush>(page.FindResource("Surface.ListSelected")).Color,
                    Assert.IsType<SolidColorBrush>(row.Background).Color);
                Assert.Equal(Assert.IsType<SolidColorBrush>(page.FindResource("Text.ListSelected")).Color,
                    Assert.IsType<SolidColorBrush>(row.Foreground).Color);
            }
        }, prepare: s => s.UpdateSettings(v => v.ExcludedApplications.Add("editor.exe")),
        configurePage: page => page.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) }), showActivated: true);

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task RoundedOutline_RemainsVisibleWithEmptyAndSelectedContents_AfterWidthChanges(string theme) => RunAsync(async () =>
    {
        var page = new ExclusionsPage();
        page.Resources.MergedDictionaries.Add(WpfTestResources.Create());
        page.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
        var window = CreateWindow(page, 544, 303, style: WindowStyle.None);
        window.ResizeMode = ResizeMode.NoResize;
        window.SetResourceReference(Window.BackgroundProperty, "Surface.Window");
        try
        {
            window.Show(); await Idle();
                var list = Assert.IsType<ListBox>(page.FindName("ExclusionListBox"));
                var frame = Assert.IsType<Border>(page.FindName("ExclusionListFrame"));
                Assert.Equal(new CornerRadius(6), frame.CornerRadius);
                Assert.Equal(new Thickness(1), frame.BorderThickness);
                var top = page.SearchTextBox.TranslatePoint(new Point(0, page.SearchTextBox.ActualHeight), page).Y;
                var bottom = page.RemoveButton.TranslatePoint(new Point(), page).Y;
                Assert.Equal(top + 8, frame.TranslatePoint(new Point(), page).Y, 5);
                Assert.Equal(bottom - top - 16, frame.ActualHeight, 5);
                Assert.Equal(page.ActualHeight - 14, bottom + page.RemoveButton.ActualHeight, 5);
                Assert.Equal(new Thickness(4), frame.Padding);
                foreach (var width in new[] { 544d, 640d, 560d, 720d })
                {
                    window.Width = width; await Idle();
                    list.ItemsSource = Array.Empty<string>(); await Idle();
                    Assert.Equal(0, await OverpaintedOutlineSamples(page, frame, list));

                    list.ItemsSource = Enumerable.Range(1, 10).Select(i => $"rendering-fixture-{i:00}.exe").ToArray();
                    list.SelectedIndex = 0; await Idle();
                    Assert.Equal(0, await OverpaintedOutlineSamples(page, frame, list));
                    var item = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(0));
                    Assert.True(item.IsSelected);
                    Assert.Equal(30, item.ActualHeight);
                    Assert.Equal(new Thickness(0, 0, 0, 3), item.Margin);
                    Assert.Equal(new Thickness(0), item.BorderThickness);
                    Assert.Equal(new Thickness(0), Assert.IsType<Border>(VisualTreeHelper.GetChild(item, 0)).BorderThickness);
                    var selected = Assert.IsType<SolidColorBrush>(item.Background).Color;
                    var foreground = Assert.IsType<SolidColorBrush>(item.Foreground).Color;
                    Assert.Equal(Assert.IsType<SolidColorBrush>(page.FindResource("Surface.ListSelected")).Color, selected);
                    Assert.Equal(Assert.IsType<SolidColorBrush>(page.FindResource("Text.ListSelected")).Color, foreground);
                    if (theme == "HighContrast")
                    {
                        Assert.Equal(SystemColors.HighlightColor, selected);
                        Assert.Equal(SystemColors.HighlightTextColor, foreground);
                    }
                    else Assert.True(EnhancedThemeSystemTests.Contrast(foreground, selected) >= 11);
                    Assert.NotNull(item.FocusVisualStyle);
                    var rowBounds = item.TransformToAncestor(list).TransformBounds(new Rect(item.RenderSize));
                    var rowCenter = new Point(rowBounds.Left + rowBounds.Width / 2, rowBounds.Top + rowBounds.Height / 2);
                    var rowHit = Assert.IsAssignableFrom<DependencyObject>(list.InputHitTest(rowCenter));
                    Assert.Same(item, Ancestors(rowHit).Prepend(rowHit).OfType<ListBoxItem>().FirstOrDefault());

                    // Include the entire inset in the fault: removing only the clip still leaves four pixels of protection.
                    var clip = Assert.IsType<RectangleGeometry>(list.Clip);
                    Assert.Equal(new Rect(list.RenderSize), clip.Rect);
                    Assert.Equal(5, clip.RadiusX);
                    var fill = list.Background;
                    list.Background = Brushes.Magenta;
                    frame.Padding = new Thickness(0);
                    await Idle();
                    list.Clip = null;
                    Assert.True(await OverpaintedOutlineSamples(page, frame, list) > 0);
                    list.Background = fill;
                    frame.Padding = new Thickness(4);
                    await Idle();
                    Assert.Equal(0, await OverpaintedOutlineSamples(page, frame, list));

                    list.ScrollIntoView(list.Items[^1]); await Idle();
                    var last = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(9));
                    // Selection belongs to the item-data peer exposed by the list,
                    // rather than the realized container's visual-only peer.
                    var listPeer = Peer(list);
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
                    Assert.Same(scrollbar, Ancestors(scrollHit).Prepend(scrollHit).OfType<ScrollBar>().FirstOrDefault());
                    Assert.True(Assert.IsType<RectangleGeometry>(list.Clip).FillContains(scrollCenter));
                    Assert.Equal(frame.ActualHeight - 10, list.ActualHeight);
                    Assert.Equal(frame.ActualWidth - 10, list.ActualWidth, 5);
                }
                // Clipping the list must not alter the neighbouring editors' accepted insets.
                foreach (var name in new[] { "SearchTextBox", "ExclusionTextBox" })
                {
                    var field = Assert.IsType<TextBox>(page.FindName(name));
                    field.Text = "notepad.exe"; await Idle();
                    Assert.Equal(name == "SearchTextBox" ? 30 : 11, field.GetRectFromCharacterIndex(0).X, 5);
                    Assert.Equal(28, field.ActualHeight);
                }
        }
        finally { window.Close(); }
    });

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
}
