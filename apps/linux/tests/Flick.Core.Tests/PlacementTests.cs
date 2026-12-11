namespace Flick;

public class PlacementTests
{
    [Fact]
    public void CentresHorizontallyAndSitsAFifthDown()
    {
        var (x, y) = Placement.Top(0, 0, 1920, 1080, 1.0, 820);

        Assert.Equal(550, x);
        Assert.Equal(216, y);
    }

    [Fact]
    public void ScaleWidensTheBarInPixels()
    {
        var (x, _) = Placement.Top(0, 0, 3840, 2160, 2.0, 820);

        Assert.Equal((3840 - 1640) / 2, x);
    }

    [Fact]
    public void FollowsAWorkAreaThatDoesNotStartAtTheOrigin()
    {
        var (x, y) = Placement.Top(1920, 30, 1920, 1050, 1.0, 820);

        Assert.Equal(1920 + 550, x);
        Assert.Equal(30 + 210, y);
    }

    [Fact]
    public void NeverLeftOfTheWorkAreaWhenItIsNarrowerThanTheBar()
    {
        var (x, _) = Placement.Top(100, 0, 600, 800, 1.0, 820);

        Assert.Equal(100, x);
    }
}
