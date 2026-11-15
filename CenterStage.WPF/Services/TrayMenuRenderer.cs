using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CenterStage.WPF.Services;

/// <summary>Native menu layout/input with an explicit palette for every painted menu state.</summary>
internal sealed class TrayMenuRenderer : ToolStripProfessionalRenderer
{
    private readonly bool _dark, _contrast;
    internal Color BackgroundColor => _contrast ? SystemColors.Menu : _dark ? Color.FromArgb(30, 30, 30) : Color.White;
    internal Color ForegroundColor => _contrast ? SystemColors.MenuText : _dark ? Color.FromArgb(247, 247, 247) : Color.FromArgb(17, 17, 17);

    public TrayMenuRenderer(bool dark, bool contrast) : base(new MenuColors(dark, contrast))
    { _dark = dark; _contrast = contrast; }

    private Color TextColor(ToolStripItem item) => !item.Enabled
        ? _contrast ? SystemColors.GrayText : Color.FromArgb(128, 128, 128)
        : _contrast && (item.Selected || item.Pressed) ? SystemColors.HighlightText : ForegroundColor;

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    { e.TextColor = TextColor(e.Item); base.OnRenderItemText(e); }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    { if (e.Item != null) e.ArrowColor = TextColor(e.Item); base.OnRenderArrow(e); }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        // The stock renderer bypasses its color table when WinForms visual styles
        // are not enabled (including a WPF host). Keep this menu's fill explicit.
        var active = e.Item.Enabled && (e.Item.Selected || e.Item.Pressed);
        var color = active ? e.Item.Pressed ? ColorTable.MenuItemPressedGradientBegin : ColorTable.MenuItemSelected : BackgroundColor;
        using var brush = new SolidBrush(color);
        e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(BackgroundColor);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(ColorTable.SeparatorDark);
        e.Graphics.DrawLine(pen, 8, e.Item.Height / 2, Math.Max(8, e.Item.Width - 8), e.Item.Height / 2);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        // Keep the standard menu check target/slot; draw its mark using the same
        // readable text role instead of a stock Office-colored check background.
        var state = e.Graphics.Save();
        try
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(TextColor(e.Item), Math.Max(1.5f, e.ImageRectangle.Width / 8f));
            var r = e.ImageRectangle;
            e.Graphics.DrawLines(pen, new[] {
                new PointF(r.Left + r.Width * .2f, r.Top + r.Height * .5f),
                new PointF(r.Left + r.Width * .43f, r.Top + r.Height * .73f),
                new PointF(r.Left + r.Width * .8f, r.Top + r.Height * .25f) });
        }
        finally { e.Graphics.Restore(state); }
    }

    private sealed class MenuColors(bool dark, bool contrast) : ProfessionalColorTable
    {
        private Color Background => contrast ? SystemColors.Menu : dark ? Color.FromArgb(30, 30, 30) : Color.White;
        private Color Selected => contrast ? SystemColors.Highlight : dark ? Color.FromArgb(60, 60, 60) : Color.FromArgb(244, 244, 244);
        private Color Pressed => contrast ? SystemColors.Highlight : dark ? Color.FromArgb(45, 45, 45) : Color.FromArgb(230, 230, 230);
        private Color Outline => contrast ? SystemColors.MenuText : dark ? Color.FromArgb(90, 90, 90) : Color.FromArgb(204, 204, 204);
        public override Color ToolStripDropDownBackground => Background;
        public override Color ImageMarginGradientBegin => Background;
        public override Color ImageMarginGradientMiddle => Background;
        public override Color ImageMarginGradientEnd => Background;
        public override Color ImageMarginRevealedGradientBegin => Background;
        public override Color ImageMarginRevealedGradientMiddle => Background;
        public override Color ImageMarginRevealedGradientEnd => Background;
        public override Color MenuItemSelected => Selected;
        public override Color MenuItemSelectedGradientBegin => Selected;
        public override Color MenuItemSelectedGradientEnd => Selected;
        public override Color MenuItemPressedGradientBegin => Pressed;
        public override Color MenuItemPressedGradientMiddle => Pressed;
        public override Color MenuItemPressedGradientEnd => Pressed;
        public override Color MenuItemBorder => Selected;
        public override Color MenuBorder => Outline;
        public override Color SeparatorDark => Outline;
        public override Color SeparatorLight => Background;
        public override Color CheckBackground => Background;
        public override Color CheckSelectedBackground => Selected;
        public override Color CheckPressedBackground => Pressed;
    }
}
