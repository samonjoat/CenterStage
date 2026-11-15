using System.Windows;
using MaterialDesignColors;
using MaterialDesignThemes.Wpf;

namespace CenterStage.WPF.Tests;

internal static class WpfTestResources
{
    public static ResourceDictionary Create()
    {
        var root = new ResourceDictionary();
        Populate(root);
        return root;
    }
    public static void Populate(ResourceDictionary root)
    {
        root.MergedDictionaries.Add(Load("/CenterStage;component/Themes/Light.xaml"));
        root.MergedDictionaries.Add(new CustomColorTheme
        { BaseTheme = BaseTheme.Light, PrimaryColor = System.Windows.Media.Colors.Black, SecondaryColor = System.Windows.Media.Colors.Black });
        root.MergedDictionaries.Add(Load("/MaterialDesignThemes.Wpf;component/Themes/MaterialDesign3.Defaults.xaml"));
        root.MergedDictionaries.Add(Load("/CenterStage;component/Themes/Typography.xaml"));
        root.MergedDictionaries.Add(Load("/CenterStage;component/Themes/Controls.xaml"));
    }
    private static ResourceDictionary Load(string source) => new() { Source = new Uri(source, UriKind.Relative) };
}
