using System.Drawing;
using CenterStage.Core.Services;

namespace CenterStage.Core.Tests;

public sealed class WindowGeometryTests
{
    [Theory]
    [InlineData(0, 0, 1920, 1040, 800, 600, 560, 220)]
    [InlineData(0, 0, 1920, 1040, 2400, 1400, 0, 0)]
    [InlineData(-1920, -300, 1920, 1040, 2400, 1400, -1920, -300)]
    [InlineData(-1920, 40, 1920, 1040, 800, 600, -1360, 260)]
    [InlineData(0, -1080, 1920, 1040, 801, 601, 559, -861)]
    [InlineData(40, 80, 1000, 700, 1200, 300, 40, 280)]
    [InlineData(40, 80, 1000, 700, 400, 900, 340, 80)]
    [InlineData(0, 0, 1920, 1040, 1920, 1040, 0, 0)]
    public void Center_RespectsWorkAreaAndKeepsOversizedWindowControlsReachable(
        int x, int y, int width, int height, int windowWidth, int windowHeight, int expectedX, int expectedY)
    {
        Assert.Equal(new Point(expectedX, expectedY), WindowGeometry.CalculateCenter(
            new Size(windowWidth, windowHeight), new Rectangle(x, y, width, height)));
    }

    [Fact]
    public void VisibleOrigin_IsTranslatedToOuterOrigin_WithAsymmetricFrameMargins()
    {
        var frame = new WindowFrameBounds(new Rectangle(92, 83, 816, 625), new Rectangle(100, 100, 800, 600));
        Assert.Equal(new Point(192, 133), frame.GetOuterOrigin(new Point(200, 150)));
    }

    [Fact]
    public void PhysicalBounds_AreNotScaledAgain_LogicalHelperConvertsOnlyOnce()
    {
        Assert.Equal(new Point(360, 70), WindowGeometry.CalculateCenterWithDpi(
            new Size(800, 600), new Rectangle(0, 0, 1920, 1040), 1.5f));
        Assert.Equal(new Point(360, 70), WindowGeometry.CalculateCenter(
            new Size(1200, 900), new Rectangle(0, 0, 1920, 1040)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void InvalidDpi_IsRejected(float scale) => Assert.Throws<ArgumentException>(() =>
        WindowGeometry.CalculateCenterWithDpi(new Size(800, 600), new Rectangle(0, 0, 1920, 1040), scale));

    [Fact]
    public void InvalidWindowBounds_AreRejected_AndZeroHandleReturnsNoFrame()
    {
        Assert.Throws<ArgumentException>(() => WindowGeometry.CalculateCenter(Size.Empty, new Rectangle(0, 0, 1920, 1040)));
        Assert.Throws<ArgumentException>(() => WindowGeometry.CalculateCenter(new Size(800, 600), Rectangle.Empty));
        Assert.Null(new WindowBoundsService().GetWindowFrameBounds(IntPtr.Zero));
    }
}
