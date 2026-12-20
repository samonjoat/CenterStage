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
        Assert.Equal("Exclusions", Peer(page).GetName());
        Assert.Equal(AutomationHeadingLevel.Level1, Peer(page).GetHeadingLevel());
        var heading = Assert.Single(labels, label => label.Text == "Excluded apps");
        Assert.Equal(AutomationHeadingLevel.Level2, new TextBlockAutomationPeer(heading).GetHeadingLevel());
        Assert.Contains(labels, label => label.Text ==
            "Excluded apps are skipped during automatic centering. Manual shortcut behavior follows your General setting.");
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
    public Task SearchFindsTheNamesUsedInStatisticsWithoutCombiningRules() => WithPage(async (page, model) =>
    {
        model.AddExclusion("code");
        model.AddExclusion("pwsh");
        model.AddExclusion("powershell");
        await Idle();

        page.SearchTextBox.Text = "  VISUAL studio  ";
        await Idle();
        Assert.Equal("code.exe", Assert.Single(page.ExclusionListBox.Items.Cast<string>()));
        Assert.Equal("1 of 3 rules", page.RuleCountText.Text);

        page.SearchTextBox.Text = "PowerShell";
        await Idle();
        Assert.Equal(new[] { "powershell.exe", "pwsh.exe" }, page.ExclusionListBox.Items.Cast<string>().Order());
        Assert.Equal("2 of 3 rules", page.RuleCountText.Text);

        page.SearchTextBox.Text = "pwsh.exe";
        await Idle();
        Assert.Equal("pwsh.exe", Assert.Single(page.ExclusionListBox.Items.Cast<string>()));
        Assert.Equal(3, model.ExcludedApplications.Count);
    });

    [Fact]
    public Task RemovingOneOfTwoSearchMatchesKeepsTheVisibleCountAccurate() => WithPage(async (page, model) =>
    {
        model.AddExclusion("editor");
        model.AddExclusion("editorpro");
        page.SearchTextBox.Text = "EDIT";
        await Idle();
        Assert.Equal("2 of 2 rules", page.RuleCountText.Text);

        model.RemoveExclusion("editor");
        await Idle();
        Assert.Equal("editorpro.exe", Assert.Single(page.ExclusionListBox.Items.Cast<string>()));
        Assert.Equal("1 of 1 rule", page.RuleCountText.Text);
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
    public Task RefreshStopsOfferingStaleAppsBeforeTheNewListArrives() => WithPage(async (page, _) =>
    {
        var picker = page.RunningAppsComboBox;
        await WaitForItems(picker, "editor.exe");
        Assert.True(picker.IsEnabled);
        page.ExclusionTextBox.Text = "draft";
        page.RunningAppsProvider = () => ["writer"];
        var updated = WaitForItems(picker, "writer.exe");
        page.RefreshRunningAppsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        // Capture the state before the dispatcher can publish the replacement list.
        var offeredOldList = picker.IsEnabled;
        var prompt = page.RunningAppsPrompt.Text;
        var help = Peer(page.RefreshRunningAppsButton).GetHelpText();
        await updated;
        Assert.False(offeredOldList);
        Assert.Equal("Loading apps…", prompt);
        Assert.Equal("Loading running applications", help);
        Assert.True(picker.IsEnabled);
        Assert.Equal("Pick a running app…", page.RunningAppsPrompt.Text);
        Assert.Equal("draft", page.ExclusionTextBox.Text);
    }, () => ["editor"]);

    [Theory]
    [InlineData(false, "No apps to add")]
    [InlineData(true, "Load failed. Refresh")]
    public Task DisabledPickerExplainsWhyAndRestoresPromptOnRefresh(bool failed, string message) =>
        WithPage(async (page, _) =>
        {
            var picker = page.RunningAppsComboBox;
            await WaitForItems(picker, "editor.exe");
            var prompt = Assert.Single(Assert.IsType<Grid>(picker.Parent).Children.OfType<TextBlock>());
            page.RunningAppsProvider = () => failed ? throw new InvalidOperationException("fixture") : [];
            var updated = WaitForItems(picker);
            page.RefreshRunningAppsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await updated;
            Assert.False(picker.IsEnabled);
            Assert.True(prompt.IsVisible);
            Assert.Equal(message, prompt.Text);
            Assert.Equal(picker.ToolTip, Peer(page.RefreshRunningAppsButton).GetHelpText());

            page.RunningAppsProvider = () => ["editor"];
            updated = WaitForItems(picker, "editor.exe");
            page.RefreshRunningAppsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("Loading apps…", prompt.Text);
            Assert.Equal("Loading running applications", picker.ToolTip);
            Assert.Equal(picker.ToolTip, Peer(page.RefreshRunningAppsButton).GetHelpText());
            await updated;
            Assert.True(picker.IsEnabled);
            Assert.Equal("Pick a running app…", prompt.Text);
            Assert.Equal("Refresh list of open applications", Peer(page.RefreshRunningAppsButton).GetHelpText());
        }, () => ["editor"]);

    [Fact]
    public Task PickerFiltersDuplicatesAndExistingRulesAndRefreshesAfterChanges() => WithPage(async (page, model) =>
    {
        var picker = page.RunningAppsComboBox;
        await WaitForItems(picker, "editor.exe", "music.exe", "player.exe");
        var updated = WaitForItems(picker, "editor.exe", "player.exe");
        model.AddExclusion("music");
        await updated;
        Assert.Equal("music.exe", Assert.Single(model.ExcludedApplications));
        updated = WaitForItems(picker, "editor.exe");
        picker.SelectedItem = "player.exe";
        Assert.Contains("player.exe", model.ExcludedApplications);
        Assert.Equal(2, model.ExcludedApplications.Count);
        Assert.Equal(-1, picker.SelectedIndex);
        Assert.False(page.AddButton.IsEnabled);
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
    public Task PickerResetsOnSaveFailureAndRetryPreservesTheManualDraft() =>
        WithSettingsPageAsync<ExclusionsPage>(async (page, model, settings) =>
        {
            var picker = page.RunningAppsComboBox;
            await WaitForItems(picker, "paint.exe", "writer.exe");
            page.ExclusionTextBox.Text = "draft";
            page.SearchTextBox.Text = "no match";
            using (System.IO.File.Open(settings.SettingsPath, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
            {
                picker.SelectedItem = "paint.exe";
                await Idle();
                Assert.Equal(-1, picker.SelectedIndex);
                Assert.Empty(model.ExcludedApplications);
                Assert.False(string.IsNullOrEmpty(model.SaveError));
                Assert.Equal("draft", page.ExclusionTextBox.Text);
                Assert.Equal("no match", page.SearchTextBox.Text);
            }
            picker.SelectedItem = "paint.exe";
            Assert.Empty(page.SearchTextBox.Text);
            Assert.Equal("paint.exe", page.ExclusionListBox.SelectedItem);
            Assert.Equal("draft", page.ExclusionTextBox.Text);
            Assert.Equal(-1, picker.SelectedIndex);
            // Before the asynchronous picker refresh, a second selection is already a duplicate.
            picker.SelectedItem = "paint.exe";
            Assert.Equal(-1, picker.SelectedIndex);
            Assert.Equal("paint.exe is already excluded.", page.ValidationHintText.Text);
            await WaitForItems(picker, "writer.exe");
            using var reopened = new Core.Settings.SettingsService(settings.SettingsPath);
            Assert.Equal("paint.exe", Assert.Single(reopened.LoadSettings().GetExcludedApplications()));
            Assert.True(string.IsNullOrEmpty(model.SaveError));
            page.SearchTextBox.Text = "other";
            Assert.True(page.ClearSearchButton.IsVisible);
            page.ClearSearchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(page.SearchTextBox.Text);
            Assert.False(page.ClearSearchButton.IsVisible);
            Assert.Equal("paint.exe", Assert.Single(page.ExclusionListBox.Items.Cast<string>()));
        }, prepare: s => s.UpdateSettings(v => v.IsEnabled = false),
        configurePage: page => page.RunningAppsProvider = () => ["paint", "writer"]);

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
