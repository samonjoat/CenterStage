using System.Drawing;
using Forms = System.Windows.Forms;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class TrayMenuRenderingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CheckedAndHoveredTrayMenuPaint_RemainsMonochrome(bool dark)
    {
        return WpfTestThread.Run(() =>
        {
            using var menu = new Forms.ContextMenuStrip();
            var item = new Forms.ToolStripMenuItem("Enabled") { Checked = true };
            menu.Items.Add(item);
            CenterStage.WPF.SystemTrayManager.ApplyContextMenuTheme(menu, dark);
            menu.CreateControl(); menu.PerformLayout();
            foreach (var hovered in new[] { false, true })
            {
                if (hovered) item.Select();
                Assert.Equal(hovered, item.Selected);
                using var bitmap = new Bitmap(32, 24);
                using var graphics = Graphics.FromImage(bitmap);
                graphics.Clear(menu.BackColor);
                menu.Renderer.DrawItemCheck(new Forms.ToolStripItemImageRenderEventArgs(graphics, item, new Rectangle(4, 4, 16, 16)));
                var colored = 0;
                var visibleMark = 0;
                for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++)
                {
                    var color = bitmap.GetPixel(x, y);
                    if (Math.Max(color.R, Math.Max(color.G, color.B)) - Math.Min(color.R, Math.Min(color.G, color.B)) > 2) colored++;
                    if (color.ToArgb() != menu.BackColor.ToArgb()) visibleMark++;
                }
                Assert.Equal(0, colored);
                Assert.True(visibleMark > 5, "The checked state must remain visible; an empty surface is not a repair.");
            }
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ContrastMenuCheck_UsesWindowsForegroundForSelection(bool selected)
    {
        return WpfTestThread.Run(() =>
        {
            using var menu = new Forms.ContextMenuStrip();
            var item = new Forms.ToolStripMenuItem("Enabled") { Checked = true };
            menu.Items.Add(item);
            CenterStage.WPF.SystemTrayManager.ApplyContextMenuTheme(menu, false, true);
            menu.CreateControl();
            menu.PerformLayout();
            if (selected) item.Select();
            Assert.Equal(selected, item.Selected);

            var background = selected ? SystemColors.Highlight : SystemColors.Menu;
            var foreground = selected ? SystemColors.HighlightText : SystemColors.MenuText;
            using var bitmap = new Bitmap(48, 48);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(background);
            var slot = new Rectangle(8, 8, 32, 32);
            menu.Renderer.DrawItemCheck(new Forms.ToolStripItemImageRenderEventArgs(graphics, item, slot));

            // Allow anti-aliased edges without depending on the exact shape of the mark.
            var solidInk = 0;
            for (int y = slot.Top; y < slot.Bottom; y++)
                for (int x = slot.Left; x < slot.Right; x++)
                    if (bitmap.GetPixel(x, y).ToArgb() == foreground.ToArgb()) solidInk++;
            Assert.True(solidInk > 5, "The check must use the Windows foreground for this menu state.");
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task MenuPaletteSwitching_PaintsBackgroundHoverAndReadableDisabledText(bool dark, bool contrast)
    {
        return WpfTestThread.Run(() =>
        {
            using var menu = new Forms.ContextMenuStrip();
            var item = new Forms.ToolStripMenuItem("Open Settings");
            menu.Items.Add(item); menu.AutoSize = false; menu.Size = new Size(240, 64);
            menu.CreateControl(); menu.PerformLayout();
            foreach (var mode in new[] { !dark, dark })
            {
                CenterStage.WPF.SystemTrayManager.ApplyContextMenuTheme(menu, mode, contrast);
                var expected = contrast ? SystemColors.Menu : mode ? Color.FromArgb(30, 30, 30) : Color.White;
                Assert.Equal(expected.ToArgb(), menu.BackColor.ToArgb());
                using var bitmap = new Bitmap(Math.Max(64, menu.Width), Math.Max(32, menu.Height));
                // A control-specified BackColor is painted by the control, not by
                // the renderer callback alone. Exercise the composed native control.
                menu.DrawToBitmap(bitmap, new Rectangle(Point.Empty, menu.Size));
                Assert.Equal(expected.ToArgb(), bitmap.GetPixel(5, 5).ToArgb());
                using var graphics = Graphics.FromImage(bitmap);
                item.Select(); Assert.True(item.Selected);
                menu.Renderer.DrawMenuItemBackground(new Forms.ToolStripItemRenderEventArgs(graphics, item));
                var hovered = contrast ? SystemColors.Highlight : mode ? Color.FromArgb(60, 60, 60) : Color.FromArgb(244, 244, 244);
                Assert.Equal(hovered.ToArgb(), bitmap.GetPixel(item.Width / 2, item.Height / 2).ToArgb());
                var text = new Forms.ToolStripItemTextRenderEventArgs(graphics, item, item.Text,
                    new Rectangle(0, 0, item.Width, item.Height), Color.Magenta, item.Font, Forms.TextFormatFlags.Left);
                menu.Renderer.DrawItemText(text);
                var foreground = contrast ? SystemColors.HighlightText : mode ? Color.FromArgb(247, 247, 247) : Color.FromArgb(17, 17, 17);
                Assert.Equal(foreground.ToArgb(), text.TextColor.ToArgb());
                item.Enabled = false;
                menu.Renderer.DrawItemText(text);
                Assert.Equal((contrast ? SystemColors.GrayText : Color.FromArgb(128, 128, 128)).ToArgb(), text.TextColor.ToArgb());
                item.Enabled = true;
            }
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
    }
}
