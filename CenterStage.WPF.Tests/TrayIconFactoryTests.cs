using System.Drawing;
using System.IO;
using CenterStage.WPF.Services;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class TrayIconFactoryTests
{
    [Theory]
    [InlineData("Resources/app-icon-active.ico")]
    [InlineData("Resources/app-icon-inactive.ico")]
    public Task EmbeddedTrayIcons_LoadWithoutSidecarFiles_AndSurviveStreamDisposal(string resource)
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(() =>
        {
            var missingDirectory = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
            using var icon = TrayIconFactory.Load(resource, missingDirectory);
            using var bitmap = icon.ToBitmap();
            Assert.True(bitmap.Width > 0);
            Assert.True(bitmap.Height > 0);
            Assert.NotEqual(IntPtr.Zero, icon.Handle);
            return Task.CompletedTask;
        }, token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FallbackClone_RemainsUsableAfterBorrowedHandleAndDrawingResourcesAreReleased(bool enabled)
    {
        using var icon = TrayIconFactory.Fallback(enabled);
        using var bitmap = icon.ToBitmap();
        Assert.Equal(16, bitmap.Width);
        Assert.Equal(16, bitmap.Height);
        var expected = enabled ? Color.White : Color.Gray;
        var center = bitmap.GetPixel(8, 8);
        Assert.Equal(expected.ToArgb(), center.ToArgb());
    }
}
