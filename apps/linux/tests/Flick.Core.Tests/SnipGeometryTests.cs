namespace Flick;

/// <summary><c>crates/snip/src/geometry.rs</c> tests and <c>apps/desktop/src/snip/geometry.test.ts</c>, ported (as the Mac tests are).</summary>
public class SnipGeometryTests
{
    private static readonly SnipSize Screen = new(1920, 1080);
    private static readonly SnipSize Card = new(440, 220);
    private static readonly SnipSize Small = new(1000, 600);

    private static SnipPixelRect? Pixels(double x, double y, double w, double h, double scale, int width, int height) =>
        SnipGeometry.SelectionToPixels(new SnipRect(x, y, w, h), scale, width, height);

    [Fact]
    public void PixelsAreTheSelectionAtScaleOne() => Assert.Equal(new SnipPixelRect(10, 20, 100, 50), Pixels(10, 20, 100, 50, 1, 1000, 500));

    [Fact]
    public void PixelsScaleOnHiDpi() => Assert.Equal(new SnipPixelRect(20, 40, 200, 100), Pixels(10, 20, 100, 50, 2, 2000, 1000));

    [Fact]
    public void PixelsAreClampedToTheImage() => Assert.Equal(new SnipPixelRect(0, 50, 100, 50), Pixels(-20, 50, 320, 350, 1, 100, 100));

    [Fact]
    public void ASideUnderFourPixelsIsNoSelection()
    {
        Assert.Null(Pixels(10, 10, 3, 80, 1, 100, 100));
        Assert.Null(Pixels(10, 10, 80, 3, 1, 100, 100));
    }

    [Fact]
    public void AFractionalScaleRoundsTheEdges() => Assert.Equal(new SnipPixelRect(15, 15, 60, 60), Pixels(10, 10, 40, 40, 1.5, 300, 300));

    [Fact]
    public void ABadScaleIsNoSelection()
    {
        foreach (var scale in new[] { 0, -1, double.NaN, double.PositiveInfinity })
        {
            Assert.Null(Pixels(0, 0, 50, 50, scale, 100, 100));
        }
    }

    [Fact]
    public void ASelectionDraggedBackwardsStillCounts() => Assert.Equal(new SnipPixelRect(10, 20, 100, 50), Pixels(110, 70, -100, -50, 1, 1000, 500));

    [Fact]
    public void ThePixelUnderAPointFloors()
    {
        Assert.Equal<(int X, int Y)?>((21, 6), SnipGeometry.PixelAt(new SnipPoint(10.7, 3.2), 2));
        Assert.Null(SnipGeometry.PixelAt(new SnipPoint(-1, 0), 2));
    }

    [Fact]
    public void TheCardGoesBelowWhenItFits() =>
        Assert.Equal(new SnipPoint(100, 208), SnipGeometry.CardPosition(new SnipRect(100, 100, 200, 100), Card, Screen));

    [Fact]
    public void TheCardGoesAboveWhenBelowDoesNotFit() =>
        Assert.Equal(new SnipPoint(100, 672), SnipGeometry.CardPosition(new SnipRect(100, 900, 200, 100), Card, Screen));

    [Fact]
    public void TheCardIsClampedAtTheRightEdgeAndTheTop()
    {
        Assert.Equal(new SnipPoint(1480, 0), SnipGeometry.CardPosition(new SnipRect(1800, 10, 100, 1060), Card, Screen));
        Assert.Equal(new SnipPoint(1480, 0), SnipGeometry.CardPosition(new SnipRect(1800, 20, 100, 1040), Card, Screen));
    }

    [Fact]
    public void ADragStaysOnTheScreen() =>
        Assert.Equal(new SnipRect(0, 0, 50, 50), SnipGeometry.RectBetween(new SnipPoint(50, 50), new SnipPoint(-40, -10), Small));

    [Fact]
    public void CentredMovedAndResized()
    {
        var centre = SnipGeometry.Centred(Small);
        Assert.Equal(new SnipRect(250, 150, 500, 300), centre);
        Assert.Equal(0, SnipGeometry.Moved(centre, -5000, 0, Small).X);
        Assert.Equal(new SnipRect(250, 150, 750, 4), SnipGeometry.Resized(centre, 5000, -5000, Small));
    }

    [Fact]
    public void TheLoupeFlipsNearTheEdges()
    {
        Assert.Equal(new SnipPoint(124, 124), SnipGeometry.LoupePosition(new SnipPoint(100, 100), Small));
        Assert.Equal(new SnipPoint(806, 382), SnipGeometry.LoupePosition(new SnipPoint(990, 590), Small));
    }

    [Fact]
    public void WindowsAreClippedToTheMonitorAndScaled()
    {
        SnipPixelRect[] frames = [new(1900, 100, 400, 200), new(-50, -50, 250, 150), new(3000, 0, 100, 100)];
        var windows = SnipGeometry.WindowsOnScreen(frames, (0, 0), 1920, 1080, 2);
        SnipRect[] expected = [new(950, 50, 10, 100), new(0, 0, 100, 50)];
        Assert.Equal(expected, windows);
        Assert.Equal(1, SnipGeometry.WindowAt(windows, new SnipPoint(10, 10)));
        Assert.Null(SnipGeometry.WindowAt(windows, new SnipPoint(100, 10)));
    }
}
