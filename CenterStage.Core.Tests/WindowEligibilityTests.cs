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
    [InlineData("#32770", 0u, 0)]
    [InlineData("ApplicationWindow", 1u, 0)]
    [InlineData("ApplicationWindow", 0u, 2)]
    [InlineData("ApplicationWindow", 0x40000u, 2)]
    public void DialogPolicy_CoversStandardModalStyleAndOwnedWindows(string name, uint style, int owner)
    {
        var service = new WindowDetectionService(_ => Normal with
        { ClassName = name, ExtendedStyle = style, Owner = new IntPtr(owner) });
        Assert.False(service.IsEligibleWindow(new IntPtr(1), allowDialogs: false));
        Assert.True(service.IsEligibleWindow(new IntPtr(1), allowDialogs: true));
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
