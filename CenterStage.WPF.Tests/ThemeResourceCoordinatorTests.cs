using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CenterStage.WPF.Services;
using MaterialDesignColors;
using MaterialDesignThemes.Wpf;
using ThemeStub = CenterStage.WPF.Tests.ThemeDispatcherSubscriptionTests.ThemeStub;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class ThemeResourceCoordinatorTests
{
    [Fact]
    public Task ContrastOverride_UsesSystemColorsAndRestoresLatestPreference_WithoutReplacingOtherResources()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var theme = new ThemeStub();
            var contrast = false;
            var application = System.Windows.Application.Current;
            var saved = application.Resources;
            var root = new ResourceDictionary();
            application.Resources = root;
            WpfTestResources.Populate(root);
            var original = root.MergedDictionaries.ToArray();
            using var coordinator = new ThemeResourceCoordinator(theme, Dispatcher.CurrentDispatcher,
                highContrast: () => contrast, subscribeSystem: false);
            coordinator.Initialize(root);
            var consumer = new Border();
            var page = new CenterStage.WPF.Views.GeneralSettingsPage();
            consumer.Child = page;
            var window = new System.Windows.Window { Content = consumer, ShowActivated = false, ShowInTaskbar = false, Width = 640, Height = 500 };
            try
            {
                window.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var toggle = Assert.IsType<System.Windows.Controls.Primitives.ToggleButton>(page.FindName("AutoCenterNewWindowsSwitch"));
                var switchStyle = toggle.Style;
                Assert.True(toggle.IsLoaded);
                Assert.True(toggle.IsVisible);
                Assert.Same(root["AppSwitch"], switchStyle);
                consumer.SetResourceReference(Border.BackgroundProperty, "Surface.Window");
                var normal = consumer.Background;
                contrast = true;
                coordinator.RequestSystemRefresh();
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.EndsWith("HighContrast.xaml", root.MergedDictionaries.Last().Source.OriginalString);
                Assert.Equal(SystemColors.WindowColor, Assert.IsType<SolidColorBrush>(consumer.Background).Color);
                Assert.Equal(SystemColors.WindowTextColor, Assert.IsType<SolidColorBrush>(root["Text.Primary"]).Color);
                Assert.Equal(SystemColors.HighlightColor, Assert.IsType<SolidColorBrush>(root["Surface.Control.Selected"]).Color);
                Assert.Equal(SystemColors.HighlightTextColor, Assert.IsType<SolidColorBrush>(root["Text.Control.Selected"]).Color);
                Assert.Equal(SystemColors.HighlightColor, Assert.IsType<SolidColorBrush>(root["MaterialDesign.Brush.Primary"]).Color);
                Assert.Equal(SystemColors.WindowColor, Assert.IsType<SolidColorBrush>(page.Background).Color);
                toggle.IsChecked = true;
                toggle.ApplyTemplate();
                Assert.Equal(HorizontalAlignment.Right, Assert.IsType<System.Windows.Shapes.Ellipse>(toggle.Template.FindName("Thumb", toggle)).HorizontalAlignment);
                Assert.Equal(SystemColors.HighlightColor, Assert.IsType<SolidColorBrush>(Assert.IsType<Border>(toggle.Template.FindName("Track", toggle)).Background).Color);
                foreach (var dictionary in original.Skip(1)) Assert.Contains(dictionary, root.MergedDictionaries);
                theme.Signal(true);
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.EndsWith("HighContrast.xaml", root.MergedDictionaries.Last().Source.OriginalString);
                contrast = false;
                coordinator.RequestSystemRefresh();
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.EndsWith("Dark.xaml", root.MergedDictionaries.First().Source.OriginalString);
                Assert.NotEqual(normal, consumer.Background);
                Assert.Same(switchStyle, toggle.Style);
                Assert.DoesNotContain(root.MergedDictionaries, dictionary => dictionary.Source?.OriginalString.EndsWith("HighContrast.xaml") == true);
                coordinator.Dispose();
                contrast = true; coordinator.RequestSystemRefresh();
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.EndsWith("Dark.xaml", root.MergedDictionaries.First().Source.OriginalString);
                }
            finally { window.Close(); application.Resources = saved; }
        }, token);
    }

    private static (ResourceDictionary Root, BundledTheme Material, ResourceDictionary Other) Resources(bool palette = true)
    {
        var root = new ResourceDictionary();
        var other = new ResourceDictionary { ["fixture"] = "preserve" };
        var material = new BundledTheme { BaseTheme = BaseTheme.Light, PrimaryColor = PrimaryColor.Grey, SecondaryColor = SecondaryColor.Lime };
        root.MergedDictionaries.Add(other);
        root.MergedDictionaries.Add(material);
        if (palette) root.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("/CenterStage;component/Themes/Light.xaml", UriKind.Relative) });
        return (root, material, other);
    }

    [Fact]
    public Task RealCompiledResourcesAndMaterialTheme_UpdateDynamicConsumersBeforeNavigationRefresh()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var theme = new ThemeStub();
            var (root, material, other) = Resources();
            using var coordinator = new ThemeResourceCoordinator(theme, Dispatcher.CurrentDispatcher);
            coordinator.Initialize(root);
            var consumer = new Border { Resources = root };
            consumer.SetResourceReference(Border.BackgroundProperty, "Surface.Window");
            var light = Assert.IsType<SolidColorBrush>(consumer.Background);
            var materialLight = material.GetTheme().Background;
            System.Windows.Media.Color? navigationObserved = null;
            using var navigation = new ThemeDispatcherSubscription(theme, Dispatcher.CurrentDispatcher,
                () => navigationObserved = Assert.IsType<SolidColorBrush>(consumer.Background).Color,
                ex => throw ex, DispatcherPriority.Render);
            theme.Signal(true);
            await Dispatcher.Yield(DispatcherPriority.Background);
            var dark = Assert.IsType<SolidColorBrush>(consumer.Background);
            Assert.NotEqual(light.Color, dark.Color);
            Assert.Equal(dark.Color, navigationObserved);
            Assert.NotEqual(materialLight, material.GetTheme().Background);
            Assert.Contains(other, root.MergedDictionaries);
            Assert.Contains(material, root.MergedDictionaries);
            Assert.Equal(3, root.MergedDictionaries.Count);
            theme.Signal(false);
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.Same(light, consumer.Background);
            Assert.Equal(materialLight, material.GetTheme().Background);
        }, token);
    }

    [Fact]
    public Task MissingInitialPalette_DoesNotRemoveAnUnrelatedDictionary_AndInitializationIsIdempotent()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(() =>
        {
            var theme = new ThemeStub();
            var (root, material, other) = Resources(palette: false);
            using var coordinator = new ThemeResourceCoordinator(theme, Dispatcher.CurrentDispatcher);
            coordinator.Initialize(root);
            coordinator.Initialize(root);
            Assert.Equal(3, root.MergedDictionaries.Count);
            Assert.Contains(material, root.MergedDictionaries);
            Assert.Contains(other, root.MergedDictionaries);
            Assert.Equal("preserve", root["fixture"]);
            Assert.Equal(1, theme.Subscribers);
            return Task.CompletedTask;
        }, token);
    }

    [Fact]
    public Task Dispose_InvalidatesQueuedPaletteChangeWithoutRebuildingResources()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(async () =>
        {
            var theme = new ThemeStub();
            var (root, material, _) = Resources();
            using var coordinator = new ThemeResourceCoordinator(theme, Dispatcher.CurrentDispatcher);
            coordinator.Initialize(root);
            var before = root.MergedDictionaries[0];
            var materialBefore = material.GetTheme().Background;
            theme.Signal(true);
            coordinator.Dispose();
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.Same(before, root.MergedDictionaries[0]);
            Assert.Equal(materialBefore, material.GetTheme().Background);
            Assert.Equal(0, theme.Subscribers);
            Assert.Throws<ObjectDisposedException>(() => coordinator.Initialize(root));
        }, token);
    }

    [Fact]
    public Task FailedInitialization_CleansSubscription_AndCanRecoverWithValidResources()
    {
        var token = TestContext.Current.CancellationToken;
        return WpfTestThread.Run(() =>
        {
            var theme = new ThemeStub();
            using var coordinator = new ThemeResourceCoordinator(theme, Dispatcher.CurrentDispatcher);
            Assert.Throws<InvalidOperationException>(() => coordinator.Initialize(new ResourceDictionary()));
            Assert.Equal(0, theme.Subscribers);
            var (root, _, _) = Resources();
            coordinator.Initialize(root);
            Assert.Equal(1, theme.Subscribers);
            Assert.IsType<SolidColorBrush>(root["Surface.Window"]);
            return Task.CompletedTask;
        }, token);
    }
}

[CollectionDefinition("Application resources", DisableParallelization = true)]
public sealed class ApplicationResourceCollection;
