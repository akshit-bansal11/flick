using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>Recent files in Open: the xbel reader on a literal file, the feature's order, cap, word match and stop, and the Open dedupe.</summary>
public class RecentTests
{
    private const string Literal = """
        <?xml version="1.0" encoding="UTF-8"?>
        <xbel version="1.0"
              xmlns:bookmark="http://www.freedesktop.org/standards/desktop-bookmarks"
              xmlns:mime="http://www.freedesktop.org/standards/shared-mime-info">
          <bookmark href="file:///home/u/Documents/old%20notes.txt" added="2026-01-01T10:00:00Z" modified="2026-01-01T10:00:00Z" visited="2026-01-01T10:00:00Z">
            <info><metadata owner="http://freedesktop.org"><mime:mime-type type="text/plain"/></metadata></info>
          </bookmark>
          <bookmark href="file:///home/u/Documents/report.pdf" added="2026-03-01T10:00:00.123456Z" modified="2026-03-02T10:00:00Z" visited="2026-03-01T10:00:00Z"/>
          <bookmark href="https://example.com/page" added="2026-12-01T10:00:00Z" modified="2026-12-01T10:00:00Z" visited="2026-12-01T10:00:00Z"/>
          <bookmark href="file://otherhost/share/x.txt" added="2026-12-01T10:00:00Z" modified="2026-12-01T10:00:00Z" visited="2026-12-01T10:00:00Z"/>
          <bookmark href="file:///home/u/Pictures/cat.png" added="2026-02-01T10:00:00Z" modified="2026-02-01T10:00:00Z" visited="2026-06-01T10:00:00Z"/>
        </xbel>
        """;

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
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

    private static Input Req(string text) => new("/" + text, text, SearchMode.Find, 1);

    private static FeatureCtx Ctx() => new(new ConfigBox(new AppConfig()), null, new NullSink(), new TaskScope());

    // An xbel listing the files, newest first: the first gets the latest time.
    private static string XbelOf(IReadOnlyList<string> paths)
    {
        var rows = paths.Select((path, i) => string.Create(
            CultureInfo.InvariantCulture,
            $"<bookmark href=\"{new Uri(path).AbsoluteUri}\" added=\"2026-01-01T00:00:00Z\" modified=\"{new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(-i):yyyy-MM-ddTHH:mm:ssZ}\" visited=\"2026-01-01T00:00:00Z\"/>"));
        return "<?xml version=\"1.0\"?><xbel version=\"1.0\">" + string.Concat(rows) + "</xbel>";
    }

    private static async Task<RecentFeature> Prepared(string xbel, string text)
    {
        var feature = new RecentFeature(xbel, new FakeLauncher());
        feature.Start(Ctx());
        await feature.Prepare(Req(text), TestContext.Current.CancellationToken);
        return feature;
    }

    [Fact]
    public void TheLiteralFileGivesLocalFilesNewestFirst()
    {
        var entries = Xbel.Parse(Literal, RecentFeature.Keep);
        Assert.Equal(["/home/u/Pictures/cat.png", "/home/u/Documents/report.pdf", "/home/u/Documents/old notes.txt"], entries.Select(entry => entry.Path));
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero), entries[0].Used);
        Assert.Single(Xbel.Parse(Literal, 1));
    }

    [Fact]
    public void BrokenOrEmptyTextKeepsWhatWasRead()
    {
        Assert.Empty(Xbel.Parse(string.Empty, RecentFeature.Keep));
        Assert.Empty(Xbel.Parse("not xml", RecentFeature.Keep));
        var cut = Literal[..Literal.IndexOf("https://", StringComparison.Ordinal)];
        Assert.Equal(2, Xbel.Parse(cut, RecentFeature.Keep).Count);
        Assert.Null(Xbel.LocalPath("relative/path"));
        Assert.Null(Xbel.LocalPath(null));
    }

    [Fact]
    public void PickTakesTheThreeNewestMatchingEveryWord()
    {
        string[] paths = ["/d/Plan B.txt", "/d/plan a.txt", "/d/other.txt", "/d/plan c.md", "/d/plan d.md"];
        List<RecentEntry> list = [.. paths.Select(path => new RecentEntry(path))];
        Assert.Equal([0, 1, 3], RecentFeature.Pick(list, "PLAN"));
        Assert.Equal([3, 4], RecentFeature.Pick(list, "plan md"));
        Assert.Empty(RecentFeature.Pick(list, "  "));
        list[0].State = RecentFeature.Seen.Missing;
        Assert.Equal([1, 3, 4], RecentFeature.Pick(list, "plan"));
    }

    [Fact]
    public async Task RowsComeNewestFirstAheadOfFilesAndGoneFilesAreSkipped()
    {
        using var temp = new TempFolder();
        string[] names = ["notes one.txt", "notes gone.txt", "notes two.txt", "notes three.txt", "notes four.txt"];
        foreach (var name in names.Where(name => name != "notes gone.txt"))
        {
            await File.WriteAllTextAsync(temp.File(name), "x", TestContext.Current.CancellationToken);
        }

        Directory.CreateDirectory(temp.File("notes dir"));
        var xbel = temp.File("recently-used.xbel");
        await File.WriteAllTextAsync(xbel, XbelOf([temp.File("notes dir"), .. names.Select(temp.File)]), TestContext.Current.CancellationToken);

        var feature = await Prepared(xbel, "notes");
        var rows = feature.Query(Req("notes"));
        Assert.Equal(["notes dir", "notes one.txt", "notes two.txt"], rows.Select(row => row.Title));
        Assert.Equal(ItemKind.Folder, rows[0].Kind);
        Assert.Equal("file:" + temp.File("notes one.txt"), rows[1].Id);
        Assert.Equal(temp.Root, rows[1].Subtitle);
        Assert.True(rows[0].Score > rows[1].Score && rows[1].Score > rows[2].Score && rows[2].Score > 1f);
        Assert.Empty(feature.Query(Req(string.Empty)));
    }

    [Fact]
    public async Task AChangedFileIsReadAgainAndStopEmptiesTheCache()
    {
        using var temp = new TempFolder();
        var file = temp.File("a.txt");
        await File.WriteAllTextAsync(file, "x", TestContext.Current.CancellationToken);
        var xbel = temp.File("recently-used.xbel");
        await File.WriteAllTextAsync(xbel, XbelOf([file]), TestContext.Current.CancellationToken);
        var feature = await Prepared(xbel, "a");
        Assert.Equal(1, feature.Count);

        var other = temp.File("b.txt");
        await File.WriteAllTextAsync(other, "x", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(xbel, XbelOf([other, file]), TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(xbel, DateTime.UtcNow.AddMinutes(1));
        await feature.Prepare(Req("b"), TestContext.Current.CancellationToken);
        Assert.Equal(2, feature.Count);

        feature.Stop();
        Assert.Equal(0, feature.Count);
        Assert.Empty(feature.Query(Req("b")));
    }

    [Fact]
    public async Task NoFileMeansNoRows()
    {
        using var temp = new TempFolder();
        var feature = await Prepared(temp.File("missing.xbel"), "a");
        Assert.Equal(0, feature.Count);
        Assert.Empty(feature.Query(Req("a")));
    }

    [Fact]
    public async Task EnterOpensAndCtrlEnterShowsTheFolder()
    {
        using var temp = new TempFolder();
        var file = temp.File("a.txt");
        await File.WriteAllTextAsync(file, "x", TestContext.Current.CancellationToken);
        var launcher = new FakeLauncher();
        var feature = new RecentFeature(temp.File("none.xbel"), launcher);
        var item = new Item("file:" + file, ItemKind.File, "a.txt", "recent") { Payload = new JsonObject { ["path"] = file } };
        var token = TestContext.Current.CancellationToken;
        Assert.IsType<Outcome.HideLauncher>(await feature.Execute(item, new FeatureAction(ActionKind.Primary), token));
        Assert.IsType<Outcome.HideLauncher>(await feature.Execute(item, new FeatureAction(ActionKind.Location), token));
        Assert.Equal(["xdg-open", file], launcher.Started[0]);
        Assert.Equal(["xdg-open", temp.Root], launcher.Started[1]);
    }

    [Fact]
    public void OpenDropsAFileHitThatARecentRowShows()
    {
        var recent = new Item("file:/d/a.txt", ItemKind.File, "a.txt", "recent");
        var twice = new Item("file:/d/a.txt", ItemKind.File, "a.txt", "files");
        var other = new Item("file:/d/b.txt", ItemKind.File, "b.txt", "files");
        var cased = new Item("file:/d/A.txt", ItemKind.File, "A.txt", "files");
        Assert.Equal([recent, other, cased], RecentFeature.WithoutRepeats([recent, twice, other, cased]));
        List<Item> plain = [twice, other];
        Assert.Same(plain, RecentFeature.WithoutRepeats(plain));
    }

    [Fact]
    public void Metadata()
    {
        var feature = new RecentFeature("/nowhere.xbel", new FakeLauncher());
        Assert.Equal("recent", feature.Id);
        Assert.Equal(SearchMode.Find, Assert.Single(feature.Modes));
        Assert.True(feature.DefaultEnabled);
        Assert.Contains("recent", Mode.Find.Search().Sources);
    }
}

/// <summary>The 0.5 ms <c>query()</c> budget of recent files over 300 entries, measured alone (see <see cref="Benches"/>).</summary>
[Collection(Benches.Name)]
public class RecentBenchTests
{
    [Fact]
    public async Task RecentQuerySpeed()
    {
        using var temp = new TempFolder();
        var lines = Enumerable.Range(0, RecentFeature.Keep).Select(i => string.Create(
            CultureInfo.InvariantCulture,
            $"<bookmark href=\"file:///home/u/Documents/project%20file%20{i}.txt\" added=\"2026-01-01T00:00:00Z\" modified=\"2026-01-01T00:{i / 60:00}:{i % 60:00}Z\" visited=\"2026-01-01T00:00:00Z\"/>"));
        var xbel = temp.File("recently-used.xbel");
        await File.WriteAllTextAsync(xbel, "<xbel version=\"1.0\">" + string.Concat(lines) + "</xbel>", TestContext.Current.CancellationToken);
        var feature = new RecentFeature(xbel, new RecentBenchLauncher());
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new RecentBenchSink(), new TaskScope()));

        // "zzz" matches nothing, so every entry is compared; "file 29" shows rows (they stay unseen: the files do not exist).
        Input[] inputs = [new("/zzz", "zzz", SearchMode.Find, 1), new("/project 29", "project 29", SearchMode.Find, 2)];
        await feature.Prepare(inputs[0], TestContext.Current.CancellationToken);
        Assert.Equal(RecentFeature.Keep, feature.Count);
        foreach (var input in inputs)
        {
            _ = feature.Query(input);
        }

        var times = new List<double>();
        for (var run = 0; run < 200; run++)
        {
            foreach (var input in inputs)
            {
                var start = Stopwatch.GetTimestamp();
                _ = feature.Query(input);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        times.Sort();
        var p95 = times[(int)(times.Count * 0.95)];
        TestContext.Current.SendDiagnosticMessage(string.Create(CultureInfo.InvariantCulture, $"recent bench: {times.Count} queries, p95 {p95:F3} ms (budget 0.5 ms), max {times[^1]:F3} ms"));
#if DEBUG
        Assert.True(p95 < 10, $"p95 {p95} ms");
#else
        Assert.True(p95 < 0.5, $"p95 {p95} ms");
#endif
    }

    private sealed class RecentBenchLauncher : IProcessLauncher
    {
        public string? Start(IReadOnlyList<string> argv, string? workingDirectory) => null;
    }

    private sealed class RecentBenchSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }
}
