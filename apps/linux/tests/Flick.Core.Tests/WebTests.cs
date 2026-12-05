using System.Text.Json.Nodes;
using Tomlyn.Model;

namespace Flick;

public class WebTests
{
    private sealed class FakeLauncher(string? error = null) : IProcessLauncher
    {
        public List<string[]> Started { get; } = [];

        public string? Start(IReadOnlyList<string> argv, string? workingDirectory)
        {
            Started.Add([.. argv]);
            return error;
        }
    }

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    private static Input Req(string text, SearchMode mode = SearchMode.Command) => new(text, text, mode, 1);

    private static string Url(IReadOnlyList<Item> items) => items[0].Payload?["url"]?.GetValue<string>() ?? string.Empty;

    private static WebFeature Started(AppConfig config, FakeLauncher? launcher = null)
    {
        var feature = new WebFeature(launcher ?? new FakeLauncher());
        feature.Start(new FeatureCtx(new ConfigBox(config), null, new NullSink(), new TaskScope()));
        return feature;
    }

    private static AppConfig WithShortcuts(params (string Keyword, string Title, string Url)[] rows)
    {
        var config = new AppConfig();
        var list = new TomlTableArray();
        foreach (var (keyword, title, url) in rows)
        {
            list.Add(new TomlTable { ["keyword"] = keyword, ["title"] = title, ["url"] = url });
        }

        config.Features["web"] = new TomlTable { ["enabled"] = true, ["shortcuts"] = list };
        return config;
    }

    [Fact]
    public void TheFallbackItemEncodesAndSkipsBlankText()
    {
        var item = WebShortcuts.Defaults.FallbackItem(" a b&c ");

        Assert.NotNull(item);
        Assert.Equal("web:fallback", item.Id);
        Assert.Equal("web", item.Source);
        Assert.Equal(ActionKind.Primary, Assert.Single(item.Actions));
        Assert.Equal("https://www.google.com/search?q=a%20b%26c", item.Payload?["url"]?.GetValue<string>());
        Assert.Null(WebShortcuts.Defaults.FallbackItem("   "));
        Assert.Null(WebShortcuts.FromRows([]).FallbackItem("x"));
    }

    [Fact]
    public void TheSixDefaultsComeInOrder() =>
        Assert.Equal(["g", "yt", "gh", "amz", "maps", "wiki"], WebShortcuts.Defaults.All.Select(s => s.Keyword));

    [Fact]
    public void AKeywordOfFourOrMoreCharactersToleratesATypo()
    {
        Assert.Equal("web:maps", WebShortcuts.Defaults.Query(Req("mpas cats"))[0].Id);
        Assert.Empty(WebShortcuts.Defaults.Query(Req("gg cats")));
    }

    [Fact]
    public void ReservedAndNonAsciiCharactersAreEncoded()
    {
        var items = WebShortcuts.Defaults.Query(Req("g a b&c=d/é"));

        Assert.Equal("https://www.google.com/search?q=a%20b%26c%3Dd%2F%C3%A9", Url(items));
        Assert.Equal("Search Google for “a b&c=d/é”", items[0].Title);
        Assert.Equal("www.google.com", items[0].Subtitle);
    }

    [Fact]
    public void AnUnknownKeywordOrAnotherModeFindsNothing()
    {
        Assert.Empty(WebShortcuts.Defaults.Query(Req("zz hello")));
        Assert.Empty(WebShortcuts.Defaults.Query(Req("yt lofi", SearchMode.Find)));
    }

    [Fact]
    public void ABareKeywordIsAHintWithNoAction()
    {
        var items = WebShortcuts.Defaults.Query(Req("yt "));

        Assert.Single(items);
        Assert.Empty(items[0].Actions);
    }

    [Fact]
    public void AShortcutFromTheOptionsReplacesTheDefaults()
    {
        var feature = Started(WithShortcuts(("DD", "Duck", "https://duckduckgo.com/?q={q}")));

        Assert.Equal("https://duckduckgo.com/?q=rust", Url(feature.Query(Req("dd rust"))));
        Assert.Empty(feature.Query(Req("g rust")));
        Assert.Equal("Duck", feature.FallbackTitle);
    }

    [Fact]
    public void TheDefaultConfigNamesTheColumnNameAndStillReads()
    {
        var feature = Started(new AppConfig());

        Assert.Equal("Search Amazon.in for “x”", feature.Query(Req("amz x"))[0].Title);
        Assert.Equal("Google", feature.FallbackTitle);
    }

    [Fact]
    public void AnUppercaseSchemeIsStoredLowercase() =>
        Assert.Equal("https://Duck.com/?Q=x", Url(Started(WithShortcuts(("d", string.Empty, "HTTPS://Duck.com/?Q={q}"))).Query(Req("d x"))));

    [Theory]
    [InlineData("", "https://x/{q}")]
    [InlineData("a b", "https://x/{q}")]
    [InlineData("a", "ftp://x/{q}")]
    [InlineData("a", "https://x/")]
    public void InvalidOptionsAreRejected(string keyword, string url) =>
        Assert.Throws<FeatureException>(() => Started(WithShortcuts((keyword, string.Empty, url))));

    [Fact]
    public void ARepeatedKeywordIsRejectedWhateverItsCase() =>
        Assert.Throws<FeatureException>(() => Started(WithShortcuts(("a", string.Empty, "https://x/{q}"), ("A", string.Empty, "https://y/{q}"))));

    [Fact]
    public async Task ExecuteOpensTheLinkWithoutAShell()
    {
        var launcher = new FakeLauncher();
        var feature = Started(new AppConfig(), launcher);

        var outcome = await feature.Execute(feature.Query(Req("g a b"))[0], new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken);

        Assert.IsType<Outcome.HideLauncher>(outcome);
        Assert.Equal("xdg-open https://www.google.com/search?q=a%20b", string.Join(' ', Assert.Single(launcher.Started)));
    }

    [Fact]
    public async Task AHintRowOpensNothing()
    {
        var launcher = new FakeLauncher();
        var feature = Started(new AppConfig(), launcher);

        await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(feature.Query(Req("yt "))[0], new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken));
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task AFailedOpenNeverQuotesTheSearchText()
    {
        var feature = Started(new AppConfig(), new FakeLauncher("xdg-open could not be started"));

        var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(feature.Query(Req("g my secret"))[0], new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken));

        Assert.DoesNotContain("secret", error.Message, StringComparison.Ordinal);
    }
}
