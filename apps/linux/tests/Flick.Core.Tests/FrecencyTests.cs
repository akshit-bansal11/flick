namespace Flick;

public class FrecencyTests
{
    private const double Day = 86_400_000.0;

    [Fact]
    public void ADecayHalvesTheScoreEveryHalfLife()
    {
        Assert.Equal(1.0, Frecency.Decayed(1.0, 0, 0, 7), 12);
        Assert.Equal(0.5, Frecency.Decayed(1.0, 0, (long)(7 * Day), 7), 12);
        Assert.Equal(0.25, Frecency.Decayed(1.0, 0, (long)(14 * Day), 7), 12);
        Assert.Equal(2.0, Frecency.Decayed(4.0, 0, (long)(7 * Day), 7), 12);
    }

    [Fact]
    public void ANegativeAgeDoesNotGrowTheScore() =>
        Assert.Equal(3.0, Frecency.Decayed(3.0, 5_000, 1_000, 7), 12);

    [Fact]
    public void AHalfLifeUnderADayCountsAsADay() =>
        Assert.Equal(0.5, Frecency.Decayed(1.0, 0, (long)Day, 0.1), 12);

    [Fact]
    public void SquashIsBoundedAndReachesHalfAtTheSoftScore()
    {
        Assert.Equal(0f, Frecency.Squash(0));
        Assert.Equal(0.3f, Frecency.Squash(3.0), 6);
        Assert.InRange(Frecency.Squash(1_000_000), 0.599f, Frecency.FrecencyMax);
    }

    [Fact]
    public void ThePrefixChoiceBeatsAnyFrecencyNudge()
    {
        var best = Frecency.Boost(1_000_000, 0, 0, 7, prefixChoice: false);

        Assert.True(Frecency.Boost(null, 0, 0, 7, prefixChoice: true) > best);
        Assert.Equal(Frecency.PrefixBoost, Frecency.Boost(null, 0, 0, 7, prefixChoice: true));
    }

    [Fact]
    public void AnItemWithNoHistoryGetsNoBoost() =>
        Assert.Equal(0f, Frecency.Boost(null, 0, 0, 7, prefixChoice: false));

    [Fact]
    public void ABoostDecaysWithAge()
    {
        var fresh = Frecency.Boost(3.0, 0, 0, 7, prefixChoice: false);
        var old = Frecency.Boost(3.0, 0, (long)(28 * Day), 7, prefixChoice: false);

        Assert.True(fresh > old);
        Assert.Equal(Frecency.Squash(3.0 / 16), old, 6);
    }

    [Fact]
    public void ALaunchAddsOneToTheDecayedScore()
    {
        Assert.Equal(1.0, Frecency.AfterLaunch(null, 0, 123, 7), 12);
        Assert.Equal(1.5, Frecency.AfterLaunch(1.0, 0, (long)(7 * Day), 7), 12);
    }

    [Theory]
    [InlineData("windows", true)]
    [InlineData("snippets", true)]
    [InlineData("clipboard", true)]
    [InlineData("emoji", true)]
    [InlineData("devutils", true)]
    [InlineData("translate", true)]
    [InlineData("apps", false)]
    [InlineData("find", false)]
    [InlineData("Windows", false)]
    public void PrivateSourcesAreNeverLearned(string source, bool isPrivate) =>
        Assert.Equal(isPrivate, Frecency.IsPrivateSource(source));
}
