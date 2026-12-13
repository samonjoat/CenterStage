using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CenterStage.Core;
using CenterStage.Core.Models;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class PrecisionTabsRenderingTests
{
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public Task PopulatedTabsKeepTheirActionsAndLabelsVisible(string theme) => WithMainWindowAsync(async (window, _) =>
    {
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"/CenterStage;component/Themes/{theme}.xaml", UriKind.Relative) });
        var model = Assert.IsType<SettingsViewModel>(window.DataContext);
        var general = Assert.IsType<GeneralSettingsPage>(window.PageContent.Content);
        await Idle();
        Assert.Equal(0, general.GeneralScroll.ScrollableHeight);
        Assert.Equal(2, Descendants(general).OfType<System.Windows.Shapes.Line>().Count(line => line.StrokeDashArray.Count > 0));
        Assert.Equal(theme != "HighContrast", Descendants(general).OfType<Border>().Any(b => b.Effect is System.Windows.Media.Effects.DropShadowEffect && b.ActualWidth == 62));
        var themeBottom = general.ThemeModeSystem.TranslatePoint(new Point(0, general.ThemeModeSystem.ActualHeight), general).Y;
        var previewBottom = general.TryShortcutButton.TranslatePoint(new Point(0, general.TryShortcutButton.ActualHeight), general).Y;
        Assert.InRange(Math.Abs(themeBottom - previewBottom), 0, 6);
        Capture("General");
        model.IsEnabled = false;
        await Idle();
        Assert.True(window.PausedPill.IsVisible);
        Assert.Equal(0, general.GeneralScroll.ScrollableHeight);
        Capture("Paused");
        model.IsEnabled = true;
        foreach (var name in new[] { "notepad.exe", "explorer.exe", "msedge.exe" }) model.AddExclusion(name);
        window.ExclusionsNavButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Idle();
        var exclusions = Assert.IsType<ExclusionsPage>(window.PageContent.Content);
        Assert.Equal("3 rules", exclusions.RuleCountText.Text);
        exclusions.ExclusionListBox.SelectedIndex = 1;
        await Idle();
        Assert.True(exclusions.RemoveButton.IsEnabled);
        Capture("Exclusions");

        window.StatisticsNavButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Idle();
        var statsPage = Assert.IsType<StatisticsPage>(window.PageContent.Content);
        var stats = Assert.IsType<StatisticsViewModel>(statsPage.DataContext);
        var snapshot = new CenteringStatistics
        {
            TotalCenteringAttempts = 153, SuccessfulCenterings = 151, FailedCenterings = 2,
            ManualCenteredWindows = 62, AutoCenteredWindows = 89, LastCenteringTime = DateTime.UtcNow,
            AverageResponseTime = TimeSpan.FromMilliseconds(12),
            ApplicationCounts = { ["explorer.exe"] = 48, ["notepad.exe"] = 36, ["msedge.exe"] = 28,
                ["code.exe"] = 22, ["WindowsTerminal.exe"] = 10, ["mspaint.exe"] = 7 }
        };
        for (var hour = 0; hour <= DateTime.Now.Hour; hour++)
            for (var n = 0; n < (hour * 7 + 3) % 13; n++)
                snapshot.CenteringEvents.Add(new CenteringEvent { Timestamp = DateTime.Today.AddHours(hour).ToUniversalTime(), WasSuccessful = true });
        stats.UpdateStats(snapshot);
        await stats.PendingTimelineUpdate;
        await Idle();
        Assert.True(statsPage.ResetButton.IsEnabled);
        Assert.Contains(Descendants(statsPage).OfType<TextBlock>(), b => b.Text == "62 / 89" && b.IsVisible);
        Assert.Contains(Descendants(statsPage).OfType<MaterialDesignThemes.Wpf.PackIcon>(), i => i.Kind == MaterialDesignThemes.Wpf.PackIconKind.Download);
        Capture("Statistics");

        using var dir = new TempDir(create: true);
        var path = dir.File("sample.log");
        File.WriteAllLines(path, new[] { DebugLogReaderTests.Entry("Information", "Settings loaded"),
            DebugLogReaderTests.Entry("Debug", "Checked active window bounds on Display 1"),
            DebugLogReaderTests.Entry("Warning", "Display layout changed. Updating work area."),
            DebugLogReaderTests.Entry("Error", "Skipped a window that closed before centering."),
            DebugLogReaderTests.Entry("Information", "Centered notepad.exe · manual · 11 ms") });
        var logs = new DebugLogsPage(new FakeDebugFileLogger(path), null);
        window.NavigateToPage(logs, window.LogsNavButton);
        await Idle();
        await Assert.IsType<DebugLogViewModel>(logs.DataContext).PendingRead;
        await Idle();
        Assert.Equal(5, logs.LogRows.Items.Count);
        Assert.Equal(2, Descendants(logs).OfType<MaterialDesignThemes.Wpf.PackIcon>().Count(i =>
            i.Kind is MaterialDesignThemes.Wpf.PackIconKind.ContentCopy or MaterialDesignThemes.Wpf.PackIconKind.FolderOutline));
        Capture("Logs");
        window.AboutNavButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Idle();
        var about = Assert.IsType<AboutPage>(window.PageContent.Content);
        Assert.Equal(0, about.AboutScroll.ScrollableHeight);
        Capture("About");

        void Capture(string name)
        {
            var root = (FrameworkElement)window.Content;
            if (Environment.GetEnvironmentVariable("CENTERSTAGE_TEST_RENDERS") is not { } folder) return;
            var bitmap = new RenderTargetBitmap(544, 372, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(folder, theme + "-" + name + ".png"));
            encoder.Save(output);
        }
    });
}
