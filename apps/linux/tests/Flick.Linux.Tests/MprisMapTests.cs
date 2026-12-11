using Flick.Platform;

namespace Flick;

public class MprisMapTests
{
    private static readonly string[] Artists = ["A", " ", "B"];

    [Fact]
    public void ThePlayingPlayerIsPickedFirstThenAPausedOneThenTheFirst()
    {
        Assert.Equal("b", MprisMap.Pick([("a", "Paused"), ("b", "Playing"), ("c", "Playing")]));
        Assert.Equal("b", MprisMap.Pick([("a", "Stopped"), ("b", "Paused"), ("c", "Paused")]));
        Assert.Equal("a", MprisMap.Pick([("a", "Stopped"), ("b", "Stopped")]));
        Assert.Null(MprisMap.Pick([]));
    }

    [Fact]
    public void EveryCommandHasItsMprisMethod()
    {
        Assert.Equal("PlayPause", MprisMap.MethodFor(MediaCmd.PlayPause));
        Assert.Equal("Play", MprisMap.MethodFor(MediaCmd.Play));
        Assert.Equal("Pause", MprisMap.MethodFor(MediaCmd.Pause));
        Assert.Equal("Next", MprisMap.MethodFor(MediaCmd.Next));
        Assert.Equal("Previous", MprisMap.MethodFor(MediaCmd.Previous));
        Assert.Equal("Stop", MprisMap.MethodFor(MediaCmd.Stop));
    }

    [Fact]
    public void TheTrackJoinsAnArrayOfArtists()
    {
        var track = MprisMap.ToNowPlaying("Playing", new Dictionary<string, object?> { ["xesam:title"] = " Song ", ["xesam:artist"] = Artists });

        Assert.Equal(new NowPlaying("Song", "A, B", PlaybackState.Playing), track);
    }

    [Fact]
    public void ALoneArtistStringIsKept()
    {
        var track = MprisMap.ToNowPlaying("Paused", new Dictionary<string, object?> { ["xesam:title"] = "Song", ["xesam:artist"] = "Band" });

        Assert.Equal(new NowPlaying("Song", "Band", PlaybackState.Paused), track);
    }

    [Fact]
    public void MissingFieldsGetPlainDefaults()
    {
        Assert.Equal(new NowPlaying("Unknown track", string.Empty, PlaybackState.Stopped), MprisMap.ToNowPlaying("Stopped", new Dictionary<string, object?>()));
        Assert.Equal(PlaybackState.Stopped, MprisMap.ToNowPlaying("anything", new Dictionary<string, object?> { ["xesam:title"] = 5L }).State);
    }

    [Theory]
    [InlineData("yes", true)]
    [InlineData("challenge", false)]
    [InlineData("no", false)]
    [InlineData("na", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyYesAllowsAPowerAction(string? answer, bool expected) => Assert.Equal(expected, Logind.Allowed(answer));
}
