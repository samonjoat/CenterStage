using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace CenterStage.WPF.Tests;

public sealed class ThemeResourceDictionaryTests
{
    private static readonly IReadOnlyList<string> RequiredKeys = new[]
    {
        "Tone.900",
        "Tone.050",
        "BtnBg",
        "BtnFg",
        "BtnBorder",
        "BtnHover",
        "BtnPressed",
        "BtnFocus",
        "BtnDisabledFg",
        "BtnDisabledBg",
        "BtnDangerBg",
        "BtnDangerFocus",
        "Surface.Control.Idle",
        "Surface.Control.Hover",
        "Surface.Control.Pressed",
        "Surface.Control.Selected",
        "Surface.Control.Disabled",
        "Text.Control.Selected",
        "Border.Default",
        "Text.Primary"
    };

    [Theory]
    [InlineData("CenterStage.WPF/Themes/Light.xaml")]
    [InlineData("CenterStage.WPF/Themes/Dark.xaml")]
    public void ThemeDictionary_ContainsRequiredKeys(string relativePath)
    {
        var keys = LoadKeys(relativePath);

        foreach (var key in RequiredKeys)
        {
            Assert.Contains(key, keys);
        }
    }

    private static ISet<string> LoadKeys(string relativePath)
    {
        var fullPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, relativePath));
        var document = XDocument.Load(fullPath);
        XNamespace xamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        return document
            .Descendants()
            .Select(node => node.Attribute(xamlNs + "Key")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToHashSet(StringComparer.Ordinal);
    }
}
