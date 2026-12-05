namespace Flick;

public class MediaTests
{
    private sealed class FakeBackend(bool session) : IMediaBackend
    {
        public List<MediaCmd> Sent { get; } = [];

        public Task<bool> Control(MediaCmd command, CancellationToken cancellationToken)
        {
            Sent.Add(command);
            return Task.FromResult(session);
        }

        public Task<NowPlaying?> Current(CancellationToken cancellationToken) =>
            Task.FromResult<NowPlaying?>(session ? new NowPlaying("Song", "Band", PlaybackState.Playing) : null);
    }

    private sealed class FakeLauncher : IProcessLauncher
    {
        public List<string[]> Started { get; } = [];

        public string? Start(IReadOnlyList<string> argv, string? workingDirectory)
        {
            Started.Add([.. argv]);
            return null;
        }
    }

    private static Input Req(string text) => new(text, text, SearchMode.Command, 1);

    private static FeatureAction Primary() => new(ActionKind.Primary);

    [Fact]
    public void FuzzyVerbsAreRetriedAsTheVerb()
    {
        Assert.Equal(new MediaAsk.Send(MediaCmd.Pause), MediaFeature.Parse("pasue"));
        Assert.Equal(new MediaAsk.Send(MediaCmd.Play), MediaFeature.Parse("plya"));
    }

    [Theory]
    [InlineData("play", "Play")]
    [InlineData(" PAUSE ", "Pause")]
    [InlineData("next", "Next")]
    [InlineData("prev", "Previous")]
    [InlineData("Previous", "Previous")]
    [InlineData("stop", "Stop")]
    public void ParseReadsTheVerbs(string text, string expected) =>
        Assert.Equal(new MediaAsk.Send(Enum.Parse<MediaCmd>(expected)), MediaFeature.Parse(text));

    [Theory]
    [InlineData("np")]
    [InlineData("now playing")]
    public void ParseReadsNowPlaying(string text) => Assert.IsType<MediaAsk.Track>(MediaFeature.Parse(text));

    [Fact]
    public void ParseReadsPlayOnAService()
    {
        Assert.Equal(new MediaAsk.OnSpotify("Daft Punk"), MediaFeature.Parse("play Daft Punk on Spotify"));
        Assert.Equal(new MediaAsk.OnYouTube("lofi"), MediaFeature.Parse("PLAY lofi on youtube"));
    }

    [Theory]
    [InlineData("play on spotify")]
    [InlineData("play lofi")]
    [InlineData("player")]
    [InlineData("pla")]
    [InlineData("")]
    [InlineData("like")]
    [InlineData("devices")]
    public void ParseRejectsTheRest(string text) => Assert.Null(MediaFeature.Parse(text));

    [Fact]
    public void QueryBuildsLinkRows()
    {
        var feature = new MediaFeature(new FakeBackend(true), new FakeLauncher());

        var rows = feature.Query(Req("play a&b on spotify"));

        Assert.Equal("Search Spotify for a&b", rows[0].Title);
        Assert.Equal("spotify:search:a%26b", rows[0].Payload?["url"]?.GetValue<string>());
        Assert.Equal("https://www.youtube.com/results?search_query=caf%C3%A9", feature.Query(Req("play café on youtube"))[0].Payload?["url"]?.GetValue<string>());
    }

    [Fact]
    public async Task ExecuteSendsTheCommandAndSaysWhenNoPlayerIsActive()
    {
        var backend = new FakeBackend(true);
        var feature = new MediaFeature(backend, new FakeLauncher());
        var item = feature.Query(Req("next"))[0];

        Assert.IsType<Outcome.HideLauncher>(await feature.Execute(item, Primary(), TestContext.Current.CancellationToken));
        Assert.Equal(MediaCmd.Next, Assert.Single(backend.Sent));

        var none = new MediaFeature(new FakeBackend(false), new FakeLauncher());
        var error = await Assert.ThrowsAsync<FeatureException>(() => none.Execute(item, Primary(), TestContext.Current.CancellationToken));
        Assert.Contains("No media player", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExecuteOpensALinkAndShowsTheCurrentTrack()
    {
        var launcher = new FakeLauncher();
        var feature = new MediaFeature(new FakeBackend(true), launcher);

        await feature.Execute(feature.Query(Req("play x y on youtube"))[0], Primary(), TestContext.Current.CancellationToken);
        Assert.Equal("xdg-open https://www.youtube.com/results?search_query=x%20y", string.Join(' ', Assert.Single(launcher.Started)));

        var shown = await feature.Execute(feature.Query(Req("now playing"))[0], Primary(), TestContext.Current.CancellationToken);
        var rows = Assert.IsType<Outcome.ShowItems>(shown).Items;
        Assert.Equal("Song", rows[0].Title);
        Assert.Equal("Band · Playing", rows[0].Subtitle);
        Assert.Empty(rows[0].Actions);
    }

    [Fact]
    public async Task ALinkThatIsNotWebOrSpotifyIsRefused()
    {
        var launcher = new FakeLauncher();
        var feature = new MediaFeature(new FakeBackend(true), launcher);
        var item = new Item("media:x", ItemKind.Media, "x", "media") { Payload = new System.Text.Json.Nodes.JsonObject { ["url"] = "file:///etc/passwd" } };

        await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(item, Primary(), TestContext.Current.CancellationToken));
        Assert.Empty(launcher.Started);
    }
}
