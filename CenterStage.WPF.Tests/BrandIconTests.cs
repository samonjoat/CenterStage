using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CenterStage.WPF.Services;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class BrandIconTests
{
    [Fact]
    public Task CompiledExecutable_ExposesTheRoundedBrandIconToWindows()
    {
        return WpfTestThread.Run(() =>
        {
            var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(root);
            try
            {
                var executable = System.IO.Path.Combine(root, "CenterStage.exe");
                System.IO.File.Copy(System.IO.Path.ChangeExtension(typeof(CenterStage.WPF.MainWindow).Assembly.Location, ".exe"), executable);
                using var actual = System.Drawing.Icon.ExtractAssociatedIcon(executable)!;
                using var actualPixels = actual.ToBitmap();
                var resource = System.Windows.Application.GetResourceStream(new Uri("/CenterStage;component/Resources/main-app-icon.ico", UriKind.Relative))!;
                using var stream = resource.Stream;
                var referenceFile = System.IO.Path.Combine(root, "Reference.ico");
                using (var output = System.IO.File.Create(referenceFile)) stream.CopyTo(output);
                // Use the same shell extraction path for the asset and executable.
                // At 125%, the shell returns 40px while Icon(stream).Handle is 32px.
                using var expected = System.Drawing.Icon.ExtractAssociatedIcon(referenceFile)!;
                using var expectedPixels = expected.ToBitmap();
                Assert.Equal(expectedPixels.Size, actualPixels.Size);
                Assert.Equal(0, actualPixels.GetPixel(0, 0).A);
                // Shell extraction can resample at the current monitor DPI. Use
                // flat artwork regions, not a differently sampled glyph edge.
                foreach (var point in new[] { (actualPixels.Width / 2, 0), (actualPixels.Width / 2, actualPixels.Height / 2), (1, actualPixels.Height / 2) })
                    Assert.Equal(expectedPixels.GetPixel(point.Item1, point.Item2).ToArgb(), actualPixels.GetPixel(point.Item1, point.Item2).ToArgb());
            }
            finally { System.IO.Directory.Delete(root, true); }
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("main-app-icon", "centerstage-dark")]
    [InlineData("app-icon-active", "centerstage-dark")]
    [InlineData("app-icon-inactive", "centerstage-inactive")]
    public Task EveryEmbeddedIconSize_MatchesTheApprovedBracket_AndRetainsSoftTransparentCorners(string name, string approvedName)
    {
        return WpfTestThread.Run(() =>
        {
            var resource = System.Windows.Application.GetResourceStream(new Uri($"/CenterStage;component/Resources/{name}.ico", UriKind.Relative))!;
            using var stream = resource.Stream;
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            using var originalStream = System.IO.File.OpenRead(System.IO.Path.Combine(AppContext.BaseDirectory, "BrandAssets", approvedName + ".ico"));
            var original = BitmapDecoder.Create(originalStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            Assert.Equal(original.Frames.Count, decoder.Frames.Count);
            for (int index = 0; index < decoder.Frames.Count; index++)
            {
                var frame = decoder.Frames[index];
                // WIC can reorder DIB and PNG ICO frames differently; size is the
                // identity that must be preserved, rather than decoder enumeration.
                var sourceFrame = Assert.Single(original.Frames, candidate => candidate.PixelWidth == frame.PixelWidth && candidate.PixelHeight == frame.PixelHeight);
                var image = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
                image.CopyPixels(pixels, image.PixelWidth * 4, 0);
                var source = new FormatConvertedBitmap(sourceFrame, PixelFormats.Bgra32, null, 0);
                var before = new byte[pixels.Length]; source.CopyPixels(before, image.PixelWidth * 4, 0);
                if (image.PixelWidth == 16)
                {
                    // Independent native-size design points: a dark opening,
                    // separate centered square, and the left bracket stroke.
                    var gap = (4 * 16 + 8) * 4;
                    Assert.Equal(new byte[] { 17, 17, 17, 255 }, pixels[gap..(gap + 4)]);
                    byte ink = approvedName == "centerstage-inactive" ? (byte)160 : (byte)247;
                    foreach (var point in new[] { (8, 8), (3, 8) })
                    {
                        int offset = (point.Item2 * 16 + point.Item1) * 4;
                        Assert.Equal(new[] { ink, ink, ink, (byte)255 }, pixels[offset..(offset + 4)]);
                    }
                }
                Assert.Equal(before, pixels);
                byte Alpha(int x, int y) => pixels[(y * image.PixelWidth + x) * 4 + 3];
                Assert.Equal(0, Alpha(0, 0));
                Assert.Equal(0, Alpha(image.PixelWidth - 1, 0));
                Assert.Equal(0, Alpha(0, image.PixelHeight - 1));
                Assert.Equal(0, Alpha(image.PixelWidth - 1, image.PixelHeight - 1));
                Assert.Equal(255, Alpha(image.PixelWidth / 2, image.PixelHeight / 2));
                Assert.Equal(255, Alpha(image.PixelWidth / 2, 0));
                var softEdge = false;
                for (int y = 0; y < image.PixelHeight / 4; y++) for (int x = 0; x < image.PixelWidth / 4; x++)
                    softEdge |= Alpha(x, y) is > 0 and < 255;
                Assert.True(softEdge, "Rounded icon edges need coverage, not only a hard corner cutout.");
            }
            using var native = TrayIconFactory.Load($"Resources/{name}.ico");
            using var bitmap = native.ToBitmap();
            using var approvedNative = new System.Drawing.Icon(System.IO.Path.Combine(AppContext.BaseDirectory, "BrandAssets", approvedName + ".ico"));
            using var approvedPixels = approvedNative.ToBitmap();
            Assert.Equal(approvedPixels.Size, bitmap.Size);
            for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++)
                Assert.Equal(approvedPixels.GetPixel(x, y).ToArgb(), bitmap.GetPixel(x, y).ToArgb());
            Assert.Equal(0, bitmap.GetPixel(0, 0).A);
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
    }
}
