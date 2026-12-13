using System.Collections;
using System.Resources;

namespace CenterStage.WPF.Tests;

public sealed class DashboardRetirementTests
{
    [Fact]
    public void CompiledApplication_RetiresOnlyTheDormantDashboardTypes()
    {
        var assembly = typeof(CenterStage.WPF.MainWindow).Assembly;
        foreach (var name in new[] { "CenterStage.WPF.DashboardWindow", "CenterStage.WPF.DashboardViewModel",
                     "CenterStage.WPF.Views.DashboardPage", "CenterStage.WPF.DebugLogDialog" })
            Assert.Null(assembly.GetType(name));
        foreach (var name in new[] { "CenterStage.WPF.MainWindow",
                     "CenterStage.WPF.Views.GeneralSettingsPage", "CenterStage.WPF.Views.ExclusionsPage",
                     "CenterStage.WPF.Views.AboutPage", "CenterStage.WPF.Views.DiagnosticsPage",
                     "CenterStage.WPF.Views.DebugLogsPage", "CenterStage.WPF.Views.StatisticsPage",
                     "CenterStage.WPF.Views.DiagnosticsOptionsPage" })
            Assert.NotNull(assembly.GetType(name));
    }

    [Fact]
    public void CompiledApplication_RetiresOnlyTheDormantDashboardResources()
    {
        var assembly = typeof(CenterStage.WPF.MainWindow).Assembly;
        using var stream = assembly.GetManifestResourceStream("CenterStage.g.resources");
        Assert.NotNull(stream);
        using var reader = new ResourceReader(stream);
        var resources = reader.Cast<DictionaryEntry>().Select(entry => Assert.IsType<string>(entry.Key))
            .ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain("dashboardwindow.baml", resources);
        Assert.DoesNotContain("views/dashboardpage.baml", resources);
        Assert.DoesNotContain("debuglogdialog.baml", resources);
        foreach (var name in new[] { "mainwindow.baml", "views/generalsettingspage.baml",
                     "views/exclusionspage.baml", "views/aboutpage.baml", "views/diagnosticspage.baml",
                     "views/debuglogspage.baml", "views/statisticspage.baml", "views/diagnosticsoptionspage.baml" })
            Assert.Contains(name, resources);
    }
}
