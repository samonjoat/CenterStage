using System.Drawing;
using System.IO;

namespace CenterStage.WPF.Services;

internal static class TrayIconFactory
{
    /// <summary>Returns a caller-owned icon independent of temporary streams or borrowed native wrappers.</summary>
    public static Icon Load(string resourcePath, string? baseDirectory = null)
    {
        var file = Path.Combine(baseDirectory ?? AppContext.BaseDirectory, resourcePath);
        if (File.Exists(file)) return new Icon(file);
        var resource = System.Windows.Application.GetResourceStream(new Uri("/CenterStage;component/" + resourcePath, UriKind.Relative))
            ?? throw new FileNotFoundException("Tray icon resource was not found.", resourcePath);
        using var stream = resource.Stream;
        using var loaded = new Icon(stream);
        return (Icon)loaded.Clone();
    }

    public static Icon Fallback(bool enabled)
    {
        using var bitmap = new Bitmap(16, 16);
        using var graphics = Graphics.FromImage(bitmap);
        using var brush = new SolidBrush(enabled ? Color.White : Color.Gray);
        graphics.FillEllipse(brush, 2, 2, 12, 12);
        using var outline = new Pen(Color.Black, 1);
        graphics.DrawEllipse(outline, 2.5f, 2.5f, 11, 11);
        using var handle = new OwnedIconHandle(bitmap.GetHicon());
        using var borrowed = Icon.FromHandle(handle.DangerousGetHandle());
        return (Icon)borrowed.Clone();
    }
}
