using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CenterStage.Core.Native;
using Drawing = System.Drawing;

namespace CenterStage.WPF.Views;

internal partial class NotificationWindow : Window
{
    private Drawing.Rectangle _workArea;
    private HwndSource? _source;

    internal NotificationWindow()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(Place);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _source = (HwndSource)PresentationSource.FromVisual(this);
        _source.AddHook(MouseActivation);
    }

    private static IntPtr MouseActivation(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x21) return IntPtr.Zero;
        handled = true;
        return new IntPtr(3); // WM_MOUSEACTIVATE: MA_NOACTIVATE still delivers the dismiss click.
    }

    internal void Display(string heading, string description, Drawing.Rectangle area)
    {
        _workArea = area;
        Heading.Text = heading;
        Description.Text = description;
        var opening = !IsVisible;
        if (opening) { Opacity = 0; Show(); }
        UpdateLayout();
        Place();
        if (!opening) return;
        Opacity = 1;
        if (SystemParameters.ClientAreaAnimation)
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120))
                { FillBehavior = FillBehavior.Stop });
    }

    internal static Drawing.Point Corner(Drawing.Rectangle area, Drawing.Size size, double scale)
    {
        var inset = (int)Math.Round(14 * scale);
        return new(Math.Max(area.Left, area.Right - size.Width - inset),
            Math.Max(area.Top, area.Bottom - size.Height - inset));
    }

    private void Place()
    {
        if (_source is not { IsDisposed: false } source || _workArea.IsEmpty ||
            NativeMethods.GetOuterBounds(source.Handle) is not { } bounds) return;
        var point = Corner(_workArea, bounds.Size, VisualTreeHelper.GetDpi(this).DpiScaleX);
        if (bounds.Location != point)
            SetWindowPos(source.Handle, IntPtr.Zero, point.X, point.Y, 0, 0, 0x0015); // No resize, reorder or activation.
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    private void Dismiss(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _source?.RemoveHook(MouseActivation);
        _source = null;
        base.OnClosed(e);
    }
}
