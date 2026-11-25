using CenterStage.Core.Services;

namespace CenterStage.Core.Tests;

public sealed class WindowEligibilityTests
{
    private static WindowEligibilityFacts Normal => new(true, false, false, 0, IntPtr.Zero, "ApplicationWindow", "fixture.exe");

    [Fact]
    public void BorderlessAndUwpWindows_MustPassTheSameVisibilityAndCloakingSafetyRules()
    {
        var facts = Normal;
        var service = new WindowDetectionService(_ => facts);
        Assert.True(service.IsEligibleWindow(new IntPtr(1)));
        facts = Normal with { ClassName = "Windows.UI.Core.CoreWindow", Cloaked = true };
        Assert.False(service.IsEligibleWindow(new IntPtr(1)));
        facts = facts with { Cloaked = false, Visible = false };
        Assert.False(service.IsEligibleWindow(new IntPtr(1)));
        facts = facts with { Visible = true };
        Assert.True(service.IsEligibleWindow(new IntPtr(1)));
    }

    [Theory]
    [InlineData(0x80u)]
    [InlineData(0x40080u)] // APPWINDOW must not override a tool-window safety exclusion.
    [InlineData(0x08000000u)]
    [InlineData(0x08040000u)]
    public void ToolAndNonactivatingWindows_AreRejectedEvenWithAppWindowStyle(uint style)
    {
        var service = new WindowDetectionService(_ => Normal with { ExtendedStyle = style });
        Assert.False(service.IsEligibleWindow(new IntPtr(1), allowDialogs: true));
    }

    [Fact]
    public void ChildAndUnknownCloakingState_CannotPassEligibility()
    {
        Assert.False(new WindowDetectionService(_ => Normal with { Child = true }).IsEligibleWindow(new IntPtr(1)));
        Assert.False(new WindowDetectionService(_ => Normal with { Cloaked = null }).IsEligibleWindow(new IntPtr(1)));
        Assert.False(new WindowDetectionService(_ => null).IsEligibleWindow(new IntPtr(1)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StandardPopupMenu_IsNeverAnApplicationWindow_EvenWhenDialogsAreAllowed(bool allowDialogs)
    {
        var service = new WindowDetectionService(_ => Normal with
        { ClassName = "#32768" });
        Assert.False(service.IsEligibleWindow(new IntPtr(1), allowDialogs));
    }

    [Theory]
    [InlineData(0x808u)] // Menu without drop shadow.
    [InlineData(0x20808u)] // Menu with drop shadow, as observed in AirType.
    public void WindowsFormsDropDown_IsRejectedWithoutDependingOnItsProcessOrClassSuffix(uint classStyle)
    {
        var service = new WindowDetectionService(_ => Normal with
        {
            ClassName = "WindowsForms10.Window.20808.app.0.fixture_r3_ad1",
            Style = 0x80000000, ClassStyle = classStyle
        });
        Assert.False(service.IsEligibleWindow(new IntPtr(1), allowDialogs: true));
    }

    [Theory]
    [InlineData("WindowsForms10.Window.8.app.0.fixture", 0x80000000u, 8u, 0u)]
    [InlineData("WindowsForms10.Window.20808.app.0.fixture", 0x80000000u, 0x20808u, 0x40000u)]
    [InlineData("WindowsForms10.Window.20808.app.0.fixture", 0x80000000u, 0x20808u, 1u)]
    [InlineData("WindowsForms10.Window.20808.app.0.fixture", 0x80C00000u, 0x20808u, 0u)]
    [InlineData("WindowsForms10.Window.20808.app.0.fixture", 0x80040000u, 0x20808u, 0u)]
    [InlineData("CustomBorderlessApplication", 0x80000000u, 0x20808u, 0u)]
    public void MenuSafeguard_PreservesOrdinaryBorderlessTaskbarAndDialogWindows(
        string name, uint style, uint classStyle, uint extendedStyle)
    {
        var service = new WindowDetectionService(_ => Normal with
        { ClassName = name, Style = style, ClassStyle = classStyle, ExtendedStyle = extendedStyle });
        Assert.True(service.IsEligibleWindow(new IntPtr(1), allowDialogs: true));
    }

    [Theory]
    [InlineData("#32770", 0u)]
    [InlineData("ApplicationWindow", 1u)]
    public void UnownedDialogWindows_RetainTheirExistingAppPolicy(string name, uint style)
    {
        var service = new WindowDetectionService(_ => Normal with
        { ClassName = name, ExtendedStyle = style });
        Assert.False(service.IsEligibleWindow(new IntPtr(1), allowDialogs: false));
        Assert.True(service.IsEligibleWindow(new IntPtr(1), allowDialogs: true));
    }

    [Theory]
    [InlineData("ApplicationWindow", 0u)]
    [InlineData("ApplicationWindow", 0x40000u)]
    [InlineData("#32770", 0u)]
    public void OwnedWindows_AreIneligibleWithEitherDialogSetting(string name, uint style)
    {
        var service = new WindowDetectionService(_ => Normal with
        { ClassName = name, ExtendedStyle = style, Owner = new IntPtr(2) });
        Assert.False(service.IsEligibleWindow(new IntPtr(1), allowDialogs: false));
        Assert.False(service.IsEligibleWindow(new IntPtr(1), allowDialogs: true));
    }

    [Fact]
    public void ShellPolicy_PreservesFileExplorer_WhileRejectingDesktopTaskbarAndSearch()
    {
        var facts = Normal with { ProcessName = "explorer.exe", ClassName = "CabinetWClass" };
        var service = new WindowDetectionService(_ => facts);
        Assert.True(service.IsEligibleWindow(new IntPtr(1)));
        foreach (var name in new[] { "Progman", "WorkerW", "Shell_TrayWnd", "XamlExplorerHostIslandWindow" })
        {
            facts = facts with { ClassName = name };
            Assert.False(service.IsEligibleWindow(new IntPtr(1)));
        }
        facts = Normal with { ProcessName = "SearchHost.EXE" };
        Assert.False(service.IsEligibleWindow(new IntPtr(1)));
    }
}
