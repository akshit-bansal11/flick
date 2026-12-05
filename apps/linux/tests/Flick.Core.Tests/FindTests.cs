using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Flick;

[Collection(BenchCollection.Name)]
public class FindTests
{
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

    private sealed class CountingWatch : IDisposable
    {
        public int Disposed { get; private set; }

        public void Dispose() => Disposed++;
    }

    private static string Make(TempFolder folder, string relative, string? text = null)
    {
        var path = Path.Combine(folder.Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (text is not null)
        {
            File.WriteAllText(path, text);
        }

        return path;
    }

    private static List<FileRoot> RootsOf(TempFolder folder) => [new(0, folder.Root, "Temp")];

    private static FileStore Scan(TempFolder folder) =>
        FileScanner.Scan(RootsOf(folder), new SkipMatcher(SkipMatcher.Builtin), () => false) ?? throw new InvalidOperationException("cancelled");

    private static Input Req(string text) => new(text, text, SearchMode.Find, 1);

    // user-dirs.dirs

    [Fact]
    public void UserDirsAreReadWithHomeExpandedAndDisabledOnesLeftOut()
    {
        const string text = "# comment\nXDG_DESKTOP_DIR=\"$HOME/Desktop\"\nXDG_DOWNLOAD_DIR=\"$HOME/Herunterladen\"\nXDG_MUSIC_DIR=\"$HOME/\"\nXDG_VIDEOS_DIR=\"/data/videos/\"\nXDG_PICTURES_DIR=relative\nGARBAGE=1\n";

        var dirs = FindRoots.ParseUserDirs(text, "/home/me");

        Assert.Equal("/home/me/Desktop", dirs["DESKTOP"]);
        Assert.Equal("/home/me/Herunterladen", dirs["DOWNLOAD"]);
        Assert.Equal("/data/videos", dirs["VIDEOS"]);
        Assert.False(dirs.ContainsKey("MUSIC"));
        Assert.False(dirs.ContainsKey("PICTURES"));
        Assert.Equal(3, dirs.Count);
    }

    [Fact]
    public void RootsFollowUserDirsThenTheHomeFolderAndDropMissingAndNestedFolders()
    {
        using TempFolder home = new();
        Make(home, "Desktop/x.txt", "x");
        Make(home, "Dokumente/y.txt", "y");
        Make(home, "Dokumente/inner/z.txt", "z");
        Make(home, "Music/a.mp3", "a");
        Make(home, "extra/b.txt", "b");
        var config = new FindModeConfig { Roots = ["Desktop", "Documents", "Music", "Videos"], ExtraRoots = ["~/extra", "$HOME/Dokumente/inner", "relative"] };
        var userDirs = new Dictionary<string, string> { ["DOCUMENTS"] = Path.Combine(home.Root, "Dokumente") };

        var roots = FindRoots.Resolve(config, home.Root, userDirs);

        Assert.Equal(["Desktop", "Documents", "Music", "extra"], roots.Select(r => r.Label));
        Assert.Equal([0, 1, 2, 3], roots.Select(r => (int)r.Id));
        Assert.Equal(Path.Combine(home.Root, "Dokumente"), roots[1].Path);
    }

    // Skip rules

    [Theory]
    [InlineData("/w/node_modules", true)]
    [InlineData("/w/NODE_MODULES", true)]
    [InlineData("/w/node_modules2", false)]
    [InlineData("/w/target/debug/deps", true)]
    [InlineData("/w/target/release/incremental", true)]
    [InlineData("/w/target/release", false)]
    [InlineData("/w/target/debug/deps/more", false)]
    [InlineData("/w/deps", false)]
    [InlineData("/w/x/lib/python3/site-packages", true)]
    [InlineData("/mnt/games", true)]
    [InlineData("/mnt/games/halo", true)]
    [InlineData("/mnt/gamesx", false)]
    [InlineData("/w/MyCache2", true)]
    [InlineData("/w/cash", false)]
    public void SkipEntriesMatchOnFolderBoundaries(string path, bool excluded)
    {
        var skip = new SkipMatcher([.. SkipMatcher.Builtin, "/mnt/games", "*cache*", @"C:\Windows", "", "*", @"a\\b"]);

        Assert.Equal(excluded, skip.ExcludesDir(path));
    }

    [Fact]
    public void AnAdversarialPatternIsFast()
    {
        var skip = new SkipMatcher(["*a" + string.Concat(Enumerable.Repeat("*a", 120)) + "b"]);
        var path = "/w/" + new string('a', 250);
        var start = Stopwatch.GetTimestamp();

        for (var i = 0; i < 1000; i++)
        {
            Assert.False(skip.ExcludesDir(path));
        }

        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5));
        Assert.True(SkipMatcher.Glob("*a*a*a*b", "xaxaxab"));
        Assert.False(SkipMatcher.Glob("*a*a*a*b", "aaaa"));
        Assert.False(SkipMatcher.Glob("*ab*b", "ab"));
    }

    // Scan

    [Fact]
    public void AScanIndexesFilesAndFoldersAndLeavesOutHiddenSkippedAndLinked()
    {
        using TempFolder folder = new();
        Make(folder, "docs/report.txt", "r");
        Make(folder, "docs/.secret.txt", "s");
        Make(folder, ".git/config", "c");
        Make(folder, "app/node_modules/dep/index.js", "j");
        Make(folder, "app/target/debug/deps/lib.rlib", "l");
        Make(folder, "app/src/main.rs", "m");
        Make(folder, "other/real.txt", "o");
        Directory.CreateSymbolicLink(Path.Combine(folder.Root, "loop"), folder.Root);

        var store = Scan(folder);
        var paths = Enumerable.Range(1, store.Count - 1).Select(i => store.PathOf(i)[(folder.Root.Length + 1)..]).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(
            ["app", "app/src", "app/src/main.rs", "app/target", "app/target/debug", "docs", "docs/report.txt", "loop", "other", "other/real.txt"],
            paths);
        Assert.Equal(folder.Root, store.Name(0));
        Assert.True(store.IsDir(0));
        Assert.Null(store.Parent(0));
    }

    [Fact]
    public void ACancelledScanReturnsNothing()
    {
        using TempFolder folder = new();
        Make(folder, "a.txt", "a");

        Assert.Null(FileScanner.Scan(RootsOf(folder), new SkipMatcher([]), () => true));
    }

    // Search

    [Fact]
    public void FindRanksNamesAndShowsTheFolder()
    {
        using TempFolder folder = new();
        Make(folder, "docs/budget.xlsx", "b");
        Make(folder, "docs/budget-2024-final.xlsx", "b");
        Make(folder, "photos/holiday.png", "p");
        var index = new FileIndex();
        index.Replace(Scan(folder));

        var hits = index.Find("budget", 10, TestContext.Current.CancellationToken);

        Assert.Equal(["budget.xlsx", "budget-2024-final.xlsx"], hits.Select(h => h.Name));
        Assert.All(hits, h => Assert.Equal(Path.Combine(folder.Root, "docs"), h.Parent));
        Assert.Empty(index.Find("zzzz", 10, TestContext.Current.CancellationToken));
        Assert.Empty(index.Find("   ", 10, TestContext.Current.CancellationToken));
        Assert.Equal("holiday.png", Assert.Single(index.Find("hol png", 10, TestContext.Current.CancellationToken)).Name);
    }

    [Fact]
    public void ChangesLayerOverTheStoreUntilTheNextScan()
    {
        using TempFolder folder = new();
        Make(folder, "keep/alpha.txt", "a");
        Make(folder, "gone/alpha-old.txt", "g");
        var index = new FileIndex();
        index.Replace(Scan(folder));
        var added = Path.Combine(folder.Root, "new/alpha-new.txt");

        index.Apply([new FileChange.Upsert(added, false), new FileChange.Remove(Path.Combine(folder.Root, "gone"))]);
        var names = index.Find("alpha", 10, TestContext.Current.CancellationToken).Select(h => h.Name).ToList();

        Assert.Equal(["alpha.txt", "alpha-new.txt"], names);
        Assert.Equal(3, index.PendingChanges);

        index.Apply([new FileChange.Remove(Path.Combine(folder.Root, "new"))]);
        Assert.Equal(["alpha.txt"], index.Find("alpha", 10, TestContext.Current.CancellationToken).Select(h => h.Name));

        index.Replace(Scan(folder));
        Assert.Equal(0, index.PendingChanges);
        Assert.Equal(2, index.Find("alpha", 10, TestContext.Current.CancellationToken).Count);
    }

    [Fact]
    public void ChangeReadsTheDiskForOneWatcherEvent()
    {
        using TempFolder folder = new();
        var file = Make(folder, "docs/a.txt", "a");
        Make(folder, "app/node_modules/x/b.js", "b");
        Make(folder, ".hidden/c.txt", "c");
        var roots = RootsOf(folder);
        var skip = new SkipMatcher(SkipMatcher.Builtin);

        Assert.Equal(new FileChange.Upsert(file, false), FindFeature.Change(file, roots, skip));
        Assert.Equal(new FileChange.Upsert(Path.Combine(folder.Root, "docs"), true), FindFeature.Change(Path.Combine(folder.Root, "docs"), roots, skip));
        Assert.Equal(new FileChange.Remove(Path.Combine(folder.Root, "docs/gone.txt")), FindFeature.Change(Path.Combine(folder.Root, "docs/gone.txt"), roots, skip));
        Assert.Null(FindFeature.Change(Path.Combine(folder.Root, "app/node_modules/x/b.js"), roots, skip));
        Assert.Null(FindFeature.Change(Path.Combine(folder.Root, ".hidden/c.txt"), roots, skip));
        Assert.Null(FindFeature.Change(folder.Root, roots, skip));
        Assert.Null(FindFeature.Change("/elsewhere/file", roots, skip));
    }

    // The feature

    private static FeatureCtx Context(AppConfig config) => new(new ConfigBox(config), null, new NullSink(), new TaskScope());

    private static async Task WaitFor(Func<bool> done)
    {
        for (var wait = 0; wait < 2000 && !done(); wait++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        Assert.True(done(), "timed out");
    }

    [Fact]
    public async Task TheFeatureScansMatchesOpensAndStopsCleanly()
    {
        using TempFolder home = new();
        Make(home, "Documents/invoice-march.pdf", "i");
        var watch = new CountingWatch();
        var launcher = new FakeLauncher();
        var feature = new FindFeature(launcher, new FindEnvironment(home.Root, () => new Dictionary<string, string>(), (_, _) => watch, TimeSpan.FromHours(1)));
        var ctx = Context(new AppConfig());

        feature.Start(ctx);
        await WaitFor(() => feature.Index.Count > 0);
        await feature.Prepare(Req("invoice"), TestContext.Current.CancellationToken);
        var item = Assert.Single(feature.Query(Req("invoice")));

        Assert.Equal("invoice-march.pdf", item.Title);
        Assert.Equal(Path.Combine(home.Root, "Documents"), item.Subtitle);
        Assert.Equal("files", item.Source);
        Assert.InRange(item.Score, 0.01f, AppIndex.CeilScore);
        Assert.Empty(feature.Query(Req("other")));
        Assert.Empty(feature.Query(new Input("invoice", "invoice", SearchMode.Command, 1)));

        await feature.Execute(item, new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken);
        await feature.Execute(item, new FeatureAction(ActionKind.Location), TestContext.Current.CancellationToken);
        Assert.Equal(["xdg-open", Path.Combine(home.Root, "Documents/invoice-march.pdf")], launcher.Started[0]);
        Assert.Equal(["xdg-open", Path.Combine(home.Root, "Documents")], launcher.Started[1]);

        feature.Stop();
        await ctx.Tasks.ShutdownAsync();

        Assert.Equal(1, watch.Disposed);
        Assert.Equal(0, feature.Index.Count);
        Assert.Equal(0, ctx.Tasks.Active);
        Assert.Empty(feature.Query(Req("invoice")));
    }

    [Fact]
    public async Task WhenNothingCanWatchTheIndexIsRebuiltOnATimer()
    {
        using TempFolder home = new();
        Make(home, "Documents/first.txt", "1");
        var feature = new FindFeature(new FakeLauncher(), new FindEnvironment(home.Root, () => new Dictionary<string, string>(), (_, _) => null, TimeSpan.FromMilliseconds(50)));
        var ctx = Context(new AppConfig());

        feature.Start(ctx);
        await WaitFor(() => feature.Index.Count > 0);
        Make(home, "Documents/second.txt", "2");
        await WaitFor(() => feature.Index.Find("second", 5).Count == 1);

        feature.Stop();
        await ctx.Tasks.ShutdownAsync();
        Assert.Equal(0, ctx.Tasks.Active);
    }

    [Fact]
    public async Task AFeatureTurnedOffInTheConfigScansNothing()
    {
        using TempFolder home = new();
        Make(home, "Documents/a.txt", "a");
        var config = new AppConfig();
        config.Modes.Find.Enabled = false;
        var feature = new FindFeature(new FakeLauncher(), new FindEnvironment(home.Root, () => new Dictionary<string, string>(), FsWatch.Factory, TimeSpan.FromHours(1)));
        var ctx = Context(config);

        feature.Start(ctx);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Equal(0, feature.Index.Count);
        Assert.Equal(0, ctx.Tasks.Active);
    }

    [Fact]
    public async Task TheRealWatcherReportsANewFileAndStopsOnDispose()
    {
        using TempFolder folder = new();
        Make(folder, "docs/a.txt", "a");
        var seen = new List<FsEvent>();
        var gate = new Lock();
        using var watch = FsWatch.Start([folder.Root], batch =>
        {
            lock (gate)
            {
                seen.AddRange(batch);
            }
        });
        Assert.NotNull(watch);

        var created = Make(folder, "docs/b.txt", "b");
        await WaitFor(() =>
        {
            lock (gate)
            {
                return seen.Any(e => e.Where == created);
            }
        });

        watch.Dispose();
        int before;
        lock (gate)
        {
            before = seen.Count;
        }

        Make(folder, "docs/c.txt", "c");
        await Task.Delay(700, TestContext.Current.CancellationToken);
        lock (gate)
        {
            Assert.Equal(before, seen.Count);
        }
    }

    [Fact]
    public void AMissingFolderMeansNoWatchAndNothingLeftRunning() =>
        Assert.Null(FsWatch.Start(["/this/folder/does/not/exist"], _ => { }));

    // Bench

    [Fact]
    public void MatchBenchOverThreeHundredThousandPaths()
    {
        var words = new[] { "report", "budget", "holiday", "invoice", "photo", "notes", "project", "design", "backup", "archive", "meeting", "draft" };
        var extensions = new[] { "txt", "pdf", "png", "docx", "xlsx", "mp3", "rs", "cs" };
        var builder = new FileStoreBuilder();
        var root = builder.Push("/home/me", FileStore.NoParent, true);
        List<int> folders = [root];
        for (var i = 0; i < 30_000; i++)
        {
            folders.Add(builder.Push($"{words[i % words.Length]}-{words[(i / 7) % words.Length]}-{i}", folders[(i * 7) % folders.Count], true));
        }

        for (var i = 0; builder.Count < 300_000; i++)
        {
            _ = builder.Push($"{words[i % words.Length]}_{words[(i / 5) % words.Length]}_{i}.{extensions[i % extensions.Length]}", folders[(i * 13) % folders.Count], false);
        }

        var index = new FileIndex();
        index.Replace(builder.Finish([new FileRoot(0, "/home/me", "Home")]));
        var queries = new[] { "rep", "budget pdf", "hol png", "inv", "arch 12", "notes.rs" };
        foreach (var query in queries)
        {
            // Warm-up: the first call of each path pays for JIT, which a running launcher has long paid.
            _ = index.Find(query, FindFeature.Fetch, TestContext.Current.CancellationToken);
        }

        List<double> times = [];
        for (var run = 0; run < 20; run++)
        {
            foreach (var query in queries)
            {
                var start = Stopwatch.GetTimestamp();
                _ = index.Find(query, FindFeature.Fetch, TestContext.Current.CancellationToken);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        times.Sort();
        var p95 = times[(int)(times.Count * 0.95)];
        TestContext.Current.SendDiagnosticMessage(string.Create(CultureInfo.InvariantCulture, $"find bench: {index.Count} paths, {times.Count} lookups, p95 {p95:F3} ms (budget 25 ms), max {times[^1]:F3} ms"));

        // The budget is 25 ms and holds in Release (CI runs the tests with -c Release); a Debug run is only checked for a gross regression.
#if DEBUG
        Assert.True(p95 < 250, $"p95 {p95} ms");
#else
        Assert.True(p95 < 25, $"p95 {p95} ms");
#endif
    }
}
