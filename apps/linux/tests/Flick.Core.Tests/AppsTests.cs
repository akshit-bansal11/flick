using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Flick;

[Collection(Benches.Name)]
public class AppsTests
{
    private sealed class FakeCatalog(params DesktopApp[] apps) : IAppCatalog
    {
        public string CurrentStamp { get; set; } = "a";

        public string Stamp() => CurrentStamp;

        public IReadOnlyList<DesktopApp> Load(string stamp) => apps;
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

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    private static DesktopApp App(string name, string exec = "run", string? icon = null) =>
        new(name.ToLowerInvariant().Replace(' ', '-') + ".desktop", name, exec, "/usr/share/applications/" + name + ".desktop") { Icon = icon };

    private static Input Req(string text, SearchMode mode = SearchMode.Find) => new(text, text, mode, 1);

    private static async Task<(AppsFeature Feature, FakeLauncher Launcher)> Started(FakeCatalog catalog, Func<string, bool>? onPath = null)
    {
        var launcher = new FakeLauncher();
        var feature = new AppsFeature(catalog, launcher, onPath ?? (_ => false));
        var ctx = new FeatureCtx(new ConfigBox(new AppConfig()), null, new NullSink(), new TaskScope());
        feature.Start(ctx);

        // The index is built on a background task: wait for the first answer.
        for (var wait = 0; wait < 400 && feature.Query(Req(string.Empty)).Count == 0; wait++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        return (feature, launcher);
    }

    [Fact]
    public void FuzzyMatchOrdersByNameLengthOnTies()
    {
        var index = new AppIndex([App("Spotify"), App("Visual Studio Code"), App("Spot"), App("Calculator")]);

        var hits = index.Search("spo", 5);

        Assert.Equal(["Spot", "Spotify"], hits.Select(h => h.App.Name));
        Assert.All(hits, h => Assert.InRange(h.Score, 0f, AppIndex.CeilScore));
    }

    [Fact]
    public void AnInitialismFindsTheApp() =>
        Assert.Equal("Visual Studio Code", new AppIndex([App("Visual Studio Code"), App("Spotify")]).Search("vsc", 3)[0].App.Name);

    [Fact]
    public void OneWrongLetterIsToleratedFromFourCharacters()
    {
        var index = new AppIndex([App("Spotify"), App("Calculator")]);

        Assert.Equal(["Spotify"], index.Search("spotifu", 3).Select(h => h.App.Name));
        Assert.Empty(index.Search("spx", 3));
    }

    [Fact]
    public void BlankTextMatchesNothing() => Assert.Empty(new AppIndex([App("Spotify")]).Search("  ", 3));

    [Fact]
    public void TheCacheRoundTripsOnlyForItsStamp()
    {
        var apps = new[] { App("Spotify", "spotify %U", "spotify-client") with { Terminal = true, WorkingDirectory = "/tmp" } };

        var text = AppCache.Write("s1", apps);

        Assert.Equal(apps, AppCache.Read(text, "s1"));
        Assert.Null(AppCache.Read(text, "s2"));
        Assert.Null(AppCache.Read("{ not json", "s1"));
    }

    [Fact]
    public async Task QueryListsAppsWithIconsAndActions()
    {
        var (feature, _) = await Started(new FakeCatalog(App("Spotify", icon: "spotify-client"), App("Calc")));

        var item = Assert.Single(feature.Query(Req("spot", SearchMode.Command)));

        Assert.Equal("app:spotify.desktop", item.Id);
        Assert.Equal(new IconRef.Named("spotify-client"), item.Icon);
        Assert.Equal([ActionKind.Primary, ActionKind.Location], item.Actions);
        Assert.Empty(feature.Query(Req(string.Empty, SearchMode.Command)));
        Assert.Equal(2, feature.Query(Req(string.Empty)).Count);
    }

    [Fact]
    public async Task EnterLaunchesTheAppWithAnArgumentList()
    {
        var (feature, launcher) = await Started(new FakeCatalog(App("Spotify", "spotify --uri \"a b\" %U")));
        var item = feature.Query(Req("spot"))[0];

        var outcome = await feature.Execute(item, new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken);

        Assert.IsType<Outcome.HideLauncher>(outcome);
        Assert.Equal(["spotify", "--uri", "a b"], Assert.Single(launcher.Started));
    }

    [Fact]
    public async Task AnUnlistedFieldCodeIsLoggedAndTheLaunchGoesAhead()
    {
        var launcher = new FakeLauncher();
        List<string> log = [];
        var feature = new AppsFeature(new FakeCatalog(App("Spotify", "spotify %x")), launcher, _ => false, log.Add);
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new NullSink(), new TaskScope()));
        for (var wait = 0; wait < 400 && feature.Query(Req(string.Empty)).Count == 0; wait++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        await feature.Execute(feature.Query(Req("spot"))[0], new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken);

        Assert.Equal(["spotify"], Assert.Single(launcher.Started));
        Assert.Contains("%x", Assert.Single(log), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATerminalAppWithoutATerminalDoesNothingAndSaysWhy()
    {
        var (feature, launcher) = await Started(new FakeCatalog(App("Htop") with { Terminal = true }));
        var item = feature.Query(Req("htop"))[0];

        var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(item, new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken));

        Assert.Equal("This app needs a terminal", error.Message);
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task RevealOpensTheFolderOfTheEntry()
    {
        var (feature, launcher) = await Started(new FakeCatalog(App("Spotify")));
        var item = feature.Query(Req("spot"))[0];

        await feature.Execute(item, new FeatureAction(ActionKind.Location), TestContext.Current.CancellationToken);

        Assert.Equal(["xdg-open", "/usr/share/applications"], Assert.Single(launcher.Started));
    }

    [Fact]
    public async Task StopDropsTheIndex()
    {
        var (feature, _) = await Started(new FakeCatalog(App("Spotify")));

        feature.Stop();

        Assert.Empty(feature.Query(Req("spot")));
    }

    [Fact]
    public void MatchBenchOverTwoThousandApps()
    {
        var words = new[] { "studio", "code", "visual", "sync", "player", "editor", "terminal", "calc", "notes", "browser", "mail", "photo" };
        var apps = Enumerable.Range(0, 2000).Select(i => App($"{words[i % words.Length]} {words[(i / 7) % words.Length]} {i}"));
        var index = new AppIndex(apps);
        var queries = new[] { "vsc", "term", "pho", "mailb", "studio c", "notes" };
        var times = new List<double>();
        foreach (var query in queries)
        {
            // Warm-up: the first call of each path pays for JIT, which a running launcher has long paid.
            _ = index.Search(query, 24);
        }

        for (var run = 0; run < 20; run++)
        {
            foreach (var query in queries)
            {
                var start = Stopwatch.GetTimestamp();
                _ = index.Search(query, 24);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        times.Sort();
        var p95 = times[(int)(times.Count * 0.95)];
        TestContext.Current.SendDiagnosticMessage(string.Create(CultureInfo.InvariantCulture, $"apps bench: 2000 apps, {times.Count} lookups, p95 {p95:F3} ms (budget 2 ms), max {times[^1]:F3} ms"));

        // The budget is 2 ms and holds in Release (CI runs the tests with -c Release); a Debug run is only checked for a gross regression.
#if DEBUG
        Assert.True(p95 < 25, $"p95 {p95} ms");
#else
        Assert.True(p95 < 2, $"p95 {p95} ms");
#endif
    }

    [Fact]
    public void AFiveThousandCharacterPasteAnswersWithinBudgetAndTheNextQueryStillMatches()
    {
        // The Linux E2E pasted this into the bar: scoring the whole paste against itself for the score ceiling cost the square of its
        // length on every keystroke, and the searches queued behind it starved every later one.
        var index = new AppIndex([App("Spotify"), App("Visual Studio Code"), App("Spot"), App("Calculator")]);
        var paste = string.Concat(Enumerable.Repeat("lorem ipsum ", 420))[..5000];
        _ = index.Search(paste, 24);

        // The fastest run is the code's own cost; a shared CI machine can stall any single one. A query that
        // scores the whole paste again is slow in every run, so it still fails.
        var fastest = double.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            var start = Stopwatch.GetTimestamp();
            Assert.Empty(index.Search(paste, 24));
            fastest = Math.Min(fastest, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

#if DEBUG
        Assert.True(fastest < 25, $"fastest {fastest} ms");
#else
        Assert.True(fastest < 2, $"fastest {fastest} ms");
#endif
        Assert.Equal("Spot", index.Search("spot", 5)[0].App.Name);
    }

    [Fact]
    public void ALongQueryKeepsEveryHitWithinTheCeiling()
    {
        var index = new AppIndex([App("Visual Studio Code"), App("Code")]);
        var query = string.Concat(Enumerable.Repeat("code ", 100)).Trim();

        var hits = index.Search(query, 5);

        Assert.NotEmpty(hits);
        Assert.All(hits, h => Assert.InRange(h.Score, 0f, AppIndex.CeilScore));
    }
}
