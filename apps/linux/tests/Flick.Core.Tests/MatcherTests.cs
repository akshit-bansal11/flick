using System.Diagnostics;
using System.Globalization;

namespace Flick;

[Collection(BenchCollection.Name)]
public class MatcherTests
{
    private static List<string> Names(MatchIndex index, string[] haystacks, string query, int k, bool paths = false) =>
        [.. new FuzzyMatcher(paths).TopK(query, index, k).Select(h => haystacks[h.Index])];

    private static List<string> Match(string[] haystacks, string query, int k = 10, bool paths = false) =>
        Names(new MatchIndex(haystacks, paths), haystacks, query, k, paths);

    [Fact]
    public void AnEmptyQueryMatchesNothing()
    {
        Assert.Empty(new FuzzyMatcher().TopK(string.Empty, new MatchIndex(["Code"]), 5));
        Assert.Empty(new FuzzyMatcher().TopK("   ", new MatchIndex(["Code"]), 5));
    }

    [Fact]
    public void ZeroHitsWantedGivesNone() =>
        Assert.Empty(new FuzzyMatcher().TopK("code", new MatchIndex(["Code"]), 0));

    [Fact]
    public void NoHaystacksGiveNoHits() =>
        Assert.Empty(new FuzzyMatcher().TopK("code", new MatchIndex([]), 5));

    [Fact]
    public void ResultsAreSortedAndCapped()
    {
        string[] names = ["Terminal", "Code", "Codec Tool", "Notepad", "Visual Studio Code"];
        var index = new MatchIndex(names);

        var hits = new FuzzyMatcher().TopK("code", index, 2);

        Assert.Equal(2, hits.Count);
        Assert.True(hits[0].Score >= hits[1].Score);
        Assert.DoesNotContain(hits, h => h.Index is 0 or 3);
        Assert.Equal(1, hits[0].Index);
    }

    [Fact]
    public void APrefixMatchBeatsALaterWordMatch() =>
        Assert.Equal(["Codec Tool", "Visual Studio Code"], Match(["Visual Studio Code", "Codec Tool"], "code", 2));

    [Fact]
    public void EveryQueryCharacterMustAppearInOrder()
    {
        Assert.Empty(Match(["Firefox", "Files"], "fxz"));
        Assert.Empty(Match(["Firefox"], "xif"));
        Assert.Equal(["Firefox"], Match(["Firefox", "Files"], "frx"));
    }

    [Fact]
    public void ConsecutiveCharactersBeatScatteredOnes() =>
        Assert.Equal(["spotix", "sxpxoxtxi"], Match(["sxpxoxtxi", "spotix"], "spoti"));

    [Fact]
    public void AWordBoundaryBeatsTheMiddleOfAWord() =>
        Assert.Equal(["Dark Mode", "Abdominal Kit"], Match(["Abdominal Kit", "Dark Mode"], "dm"));

    [Fact]
    public void CamelCaseHumpsCount() =>
        Assert.Equal("VisualStudio", Match(["Visualstudio", "VisualStudio"], "vs")[0]);

    [Fact]
    public void SmartCaseIsCaseSensitiveOnlyWithACapital()
    {
        Assert.Equal(["Code", "code"], Match(["Code", "code"], "code").Order(StringComparer.Ordinal));
        Assert.Equal(["Code"], Match(["Code", "code"], "Code"));
        Assert.Empty(Match(["code"], "Code"));
    }

    [Fact]
    public void SeveralWordsMustAllMatchInAnyOrder()
    {
        string[] names = ["Visual Studio Code", "Visual Basic", "Studio Monitor"];

        Assert.Equal(["Visual Studio Code"], Match(names, "vis code"));
        Assert.Equal(["Visual Studio Code"], Match(names, "code vis"));
    }

    [Fact]
    public void TiesGoToTheLowerIndex()
    {
        var hits = new FuzzyMatcher().TopK("abc", new MatchIndex(["abc", "abc", "abc"]), 3);

        Assert.Equal([0, 1, 2], hits.Select(h => h.Index));
    }

    [Fact]
    public void CodePointsOutsideTheBasicPlaneMatchAsOneCharacter()
    {
        Assert.Equal(["\U0001F600 smile"], Match(["\U0001F600 smile", "smirk"], "\U0001F600s"));
        Assert.Equal(["naïve"], Match(["naïve"], "naï"));
    }

    [Fact]
    public void PerfectScoreBoundsEveryHit()
    {
        string[] names = ["inlay-2.0.0", "windows media player legacy", "visual studio code", "code", "spotify"];
        var index = new MatchIndex(names);
        var matcher = new FuzzyMatcher();

        Assert.Equal(0, matcher.PerfectScore(string.Empty));
        foreach (var query in new[] { "inlay", "code", "spot", "media", "vis code" })
        {
            var perfect = matcher.PerfectScore(query);
            Assert.True(perfect > 0, query);
            foreach (var hit in matcher.TopK(query, index, 5))
            {
                Assert.True(hit.Score <= perfect, $"{query}: {hit.Score} > {perfect}");
            }
        }
    }

    [Fact]
    public void AMatcherCanBeReusedAcrossIndexesOfDifferentLengths()
    {
        var matcher = new FuzzyMatcher();

        Assert.Single(matcher.TopK("lon", new MatchIndex(["a very long haystack name with lon in it"]), 3));
        Assert.Single(matcher.TopK("ab", new MatchIndex(["ab"]), 3));
        Assert.Single(matcher.TopK("lon", new MatchIndex(["a very long haystack name with lon in it"]), 3));
    }

    [Fact]
    public void PathModePrefersAFileNameStart()
    {
        string[] paths = ["/home/me/domain/x.txt", "/home/me/src/main.rs"];

        Assert.Equal("/home/me/src/main.rs", Match(paths, "main", paths: true)[0]);
    }

    [Fact]
    public void LookupOfTwoThousandNamesIsFastEnough()
    {
        var names = Enumerable.Range(0, 2000)
            .Select(i => string.Create(CultureInfo.InvariantCulture, $"Application {i % 97} Suite {Words[i % Words.Length]} {Words[(i * 7) % Words.Length]} {i}"))
            .ToArray();
        var index = new MatchIndex(names);
        var matcher = new FuzzyMatcher();
        string[] queries = ["a", "ap", "app", "appl su", "stu", "code", "vis", "zzz", "calc 1", "sync"];
        for (var i = 0; i < 50; i++)
        {
            _ = matcher.TopK(queries[i % queries.Length], index, 8);
        }

        var times = new List<double>();
        for (var run = 0; run < 5; run++)
        {
            foreach (var query in queries)
            {
                var start = Stopwatch.GetTimestamp();
                _ = matcher.TopK(query, index, 8);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        times.Sort();
        var p95 = times[(int)(times.Count * 0.95)];
        TestContext.Current.SendDiagnosticMessage(string.Create(CultureInfo.InvariantCulture, $"match bench: 2000 names, {times.Count} lookups, p95 {p95:F3} ms (budget 2 ms), max {times[^1]:F3} ms"));
        // The budget is 2 ms; a shared CI runner is noisy, so only a gross regression fails here and the printed number is the evidence.
        Assert.True(p95 < 25, $"p95 {p95} ms");
    }

    private static readonly string[] Words = ["studio", "code", "visual", "sync", "player", "editor", "terminal", "calc", "notes", "browser", "mail", "photo"];
}
