using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CenterStage.WPF.Services;

/// <summary>One decoded, frozen source for app-owned window/title/About branding.</summary>
public static class AppBranding
{
    public const string GitHubProfile = "https://github.com/samonjoat";
    public static Uri GitHubUri { get; } = new(GitHubProfile);
    private static readonly Lazy<ImageSource> MainIcon = new(Load);
    public static ImageSource Icon => MainIcon.Value;

    private static ImageSource Load()
    {
        var resource = System.Windows.Application.GetResourceStream(
            new Uri("/CenterStage;component/Resources/main-app-icon.ico", UriKind.Relative))
            ?? throw new System.IO.FileNotFoundException("The CenterStage app icon was not found.");
        using var stream = resource.Stream;
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var image = decoder.Frames.OrderByDescending(frame => frame.PixelWidth * frame.PixelHeight).First();
        image.Freeze();
        return image;
    }
}
