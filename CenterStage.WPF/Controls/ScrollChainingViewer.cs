using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CenterStage.WPF.Controls;

/// <summary>Only owns vertical wheel input while its content can move in that direction.</summary>
public sealed class ScrollChainingViewer : ScrollViewer
{
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var pixel = 1 / VisualTreeHelper.GetDpi(this).DpiScaleY;
        var canMove = e.Delta > 0 ? VerticalOffset > pixel :
            e.Delta < 0 && VerticalOffset < ScrollableHeight - pixel;
        if (canMove) base.OnMouseWheel(e);
        // Otherwise leave the routed event untouched for the containing page.
    }
}
