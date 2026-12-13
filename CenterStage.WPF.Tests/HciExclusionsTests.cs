using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using CenterStage.WPF.ViewModels;
using CenterStage.WPF.Views;
using static CenterStage.WPF.Tests.WpfTestHost;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;

namespace CenterStage.WPF.Tests;

[Collection("Application resources")]
public sealed class HciExclusionsTests
{
    private static Task WithPage(Func<ExclusionsPage, SettingsViewModel, Task> check, Func<IReadOnlyList<string>>? provider = null) =>
        WithSettingsPageAsync<ExclusionsPage>((page, model, _) => check(page, model),
            configurePage: page => page.RunningAppsProvider = provider ?? (() => []), width: 720, height: 560);

    [Fact]
    public Task PageDescribesPolicyAndOnlyShowsSaveStatusWhenNeeded() => WithPage(async (page, model) =>
    {
        var labels = Descendants(page).OfType<TextBlock>().ToList();
        var heading = Assert.Single(labels, label => label.Text == "Exclusions");
        Assert.Equal(AutomationHeadingLevel.Level1, new TextBlockAutomationPeer(heading).GetHeadingLevel());
        Assert.Contains(labels, label => label.Text ==
            "Applications skipped when 'Automatically center new windows' is on. Manual shortcuts are also blocked unless allowed in General.");
        var status = Assert.Single(labels, label => AutomationProperties.GetHelpText(label) == "Exclusion save status");
        Assert.Equal(Visibility.Collapsed, status.Visibility);
        model.AddExclusion(@"C:\folder\editor.exe");
        await Idle();
        Assert.True(status.IsVisible);
        Assert.Contains("executable names", status.Text);
        model.AddExclusion("editor");
        await Idle();
        Assert.Equal(Visibility.Collapsed, status.Visibility);
    });

    [Fact]
    public Task ListExplainsEmptyRulesAndSearchResults() => WithPage(async (page, model) =>
    {
        var empty = page.EmptyStateText;
        Assert.True(empty.IsVisible);
        Assert.Equal("No excluded applications yet.", empty.Text);
        page.SearchTextBox.Text = "paint";
        model.AddExclusion("editor");
        await Idle();
        Assert.True(empty.IsVisible);
        Assert.Equal("No exclusions match your search.", empty.Text);
        page.SearchTextBox.Text = "EDIT";
        await Idle();
        Assert.Equal(Visibility.Collapsed, empty.Visibility);
        model.RemoveExclusion("editor");
        await Idle();
        Assert.True(empty.IsVisible);
        Assert.Equal("No excluded applications yet.", empty.Text);
    });

    [Fact]
    public Task TypingExplainsUnavailableAddAndClearsHintWhenCorrected() => WithPage(async (page, model) =>
    {
        model.AddExclusion("editor");
        page.ExclusionTextBox.Text = " EDITOR ";
        Assert.False(page.AddButton.IsEnabled);
        Assert.Equal("editor.exe is already excluded.", page.ValidationHintText.Text);
        foreach (var invalid in new[] { @"C:\apps\tool.exe", "*.exe" })
        {
            page.ExclusionTextBox.Text = invalid;
            Assert.False(page.AddButton.IsEnabled);
            Assert.True(page.ValidationHintText.IsVisible);
            Assert.Equal("Enter an executable name only, such as notepad.exe (no folder paths or wildcards).", page.ValidationHintText.Text);
        }
        page.ExclusionTextBox.Text = "other";
        Assert.True(page.AddButton.IsEnabled);
        Assert.Equal(Visibility.Collapsed, page.ValidationHintText.Visibility);
        page.ExclusionTextBox.Clear();
        Assert.False(page.AddButton.IsEnabled);
        Assert.Equal(Visibility.Collapsed, page.ValidationHintText.Visibility);
        await Idle();
    });

    [Fact]
    public Task PickerFiltersDuplicatesAndExistingRulesAndRefreshesAfterChanges() => WithPage(async (page, model) =>
    {
        var picker = page.RunningAppsComboBox;
        await WaitForItems(picker, "editor.exe", "music.exe", "player.exe");
        var updated = WaitForItems(picker, "editor.exe", "player.exe");
        model.AddExclusion("music");
        await updated;
        picker.SelectedItem = "player.exe";
        Assert.Equal("player.exe", page.ExclusionTextBox.Text);
        Assert.True(page.AddButton.IsEnabled);
        Assert.Equal("music.exe", Assert.Single(model.ExcludedApplications));
        updated = WaitForItems(picker, "editor.exe");
        page.AddButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await updated;
        Assert.Empty(page.ExclusionTextBox.Text);
        page.RunningAppsProvider = () => [];
        updated = WaitForItems(picker);
        page.RefreshRunningAppsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await updated;
        Assert.False(picker.IsEnabled);
        Assert.Equal("No other running applications found", picker.ToolTip);
        page.ExclusionTextBox.Text = "manual";
        Assert.True(page.AddButton.IsEnabled);
        page.RunningAppsProvider = () => ["other"];
        updated = WaitForItems(picker, "other.exe");
        page.RefreshRunningAppsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await updated;
        Assert.True(picker.IsEnabled);
        Assert.Equal("manual", page.ExclusionTextBox.Text);
        page.RunningAppsProvider = () => throw new InvalidOperationException("Fixture unavailable");
        updated = WaitForItems(picker);
        page.RefreshRunningAppsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await updated;
        Assert.False(picker.IsEnabled);
        Assert.True(page.AddButton.IsEnabled);
        Assert.Equal("manual", page.ExclusionTextBox.Text);
    }, () => ["PLAYER", "player.exe", "music", "Editor", "*.exe"]);

    [Fact]
    public Task EditorsHaveHoverAndKeyboardFocusBorders() => WithPage(async (page, _) =>
    {
        foreach (var field in new[] { page.SearchTextBox, page.ExclusionTextBox })
        {
            var triggers = field.Template.Triggers.OfType<Trigger>().ToList();
            foreach (var property in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty })
            {
                var trigger = Assert.Single(triggers, item => item.Property == property && Equals(item.Value, true));
                Assert.Contains(trigger.Setters.OfType<Setter>(), setter =>
                    setter.TargetName == "Bd" && setter.Property == Border.BorderBrushProperty);
            }
            var focus = Assert.Single(triggers, item => item.Property == UIElement.IsKeyboardFocusedProperty);
            Assert.Contains(focus.Setters.OfType<Setter>(), setter => setter.TargetName == "Bd" &&
                setter.Property == Border.BorderThicknessProperty && Equals(setter.Value, new Thickness(2)));
        }
        await Idle();
    });

    private static async Task WaitForItems(ComboBox picker, params string[] expected)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var items = (INotifyCollectionChanged)picker.Items;
        void Changed(object? sender, NotifyCollectionChangedEventArgs args)
        {
            if (picker.Items.Cast<string>().SequenceEqual(expected)) ready.TrySetResult();
        }
        items.CollectionChanged += Changed;
        try
        {
            if (!picker.Items.Cast<string>().SequenceEqual(expected))
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken);
            await Idle();
        }
        finally { items.CollectionChanged -= Changed; }
    }
}
