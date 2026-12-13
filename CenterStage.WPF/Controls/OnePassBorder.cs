using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pen = System.Windows.Media.Pen;

namespace CenterStage.WPF.Controls;

/// <summary>
/// Border for surfaces hosted in per-pixel transparent windows and popups. Border paints its
/// outline and fill as two separately anti-aliased shapes; at fractional scales (125%) the
/// pixel row where they meet is only partly covered, so the backdrop shows through as a ring.
/// Drawing fill and outline as one rounded rectangle leaves that row opaque. Layout is Border's.
/// </summary>
public sealed class OnePassBorder : Border
{
    protected override void OnRender(DrawingContext drawing)
    {
        var thickness = BorderThickness;
        var corners = CornerRadius;
        // Keep Border's own rendering wherever one shared contour would not reproduce it exactly:
        // nonuniform geometry, a translucent or non-solid outline (it would blend with the fill
        // beneath its inner half), or layout rounding (Border then already pixel-aligns the fill).
        var uniform = thickness.Left == thickness.Top && thickness.Left == thickness.Right && thickness.Left == thickness.Bottom &&
            corners.TopLeft == corners.TopRight && corners.TopLeft == corners.BottomRight && corners.TopLeft == corners.BottomLeft;
        if (!uniform || UseLayoutRounding ||
            BorderBrush is not SolidColorBrush { Color.A: 255 } || thickness.Left <= 0)
        {
            base.OnRender(drawing);
            return;
        }
        double stroke = thickness.Left, half = stroke / 2;
        if (RenderSize.Width <= stroke || RenderSize.Height <= stroke) { base.OnRender(drawing); return; }
        // Same centreline rectangle and radius as Border's stroke, so the silhouette is unchanged.
        var outline = new Rect(half, half, RenderSize.Width - stroke, RenderSize.Height - stroke);
        drawing.DrawRoundedRectangle(Background, new Pen(BorderBrush, stroke), outline, corners.TopLeft, corners.TopLeft);
    }
}
