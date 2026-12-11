using System.Text.Json.Nodes;

namespace Flick;

/// <summary>The natural-language finder: the safe-open rule, the engine chain (names and parent folders only) and the auto-open gate, ported from the Mac tests.</summary>
public class NlFindTests
{
    private static readonly DateOnly Wednesday = new(2024, 5, 15);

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

    private sealed class FakeEngine(string id, ChoiceAnswer? answer) : IDecisionEngine
    {
        public List<ChoiceQuestion> Questions { get; } = [];

        public string Id => id;

        public Task<ChoiceAnswer> Choose(ChoiceQuestion question, CancellationToken cancellationToken)
        {
            Questions.Add(question);
            return answer is null ? throw EngineException.Unreachable("engine down") : Task.FromResult(answer);
        }
    }

    // An index of files under `root`, the Downloads folder of the user-dirs the finder is given.
    private static FileIndex Index(string root, params string[] names)
    {
        var builder = new FileStoreBuilder();
        var top = builder.Push(root, FileStore.NoParent, true);
        foreach (var name in names)
        {
            _ = builder.Push(name, top, false);
        }

        var index = new FileIndex();
        index.Replace(builder.Finish([new FileRoot(0, root, "Downloads")]));
        return index;
    }

    private static NlFindFeature Started(FileIndex index, FakeLauncher launcher, IDecisionEngine[]? engines = null, Func<string, string?>? realFile = null, IStore? store = null)
    {
        var root = index.Roots[0].Path;
        var feature = new NlFindFeature(
            index,
            launcher,
            "/home/me",
            () => new Dictionary<string, string> { ["DOWNLOAD"] = root },
            _ => engines ?? [],
            () => Wednesday,
            realFile ?? (path => path));
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), store, new NullSink(), new TaskScope()));
        return feature;
    }

    private static Item Row(NlFindFeature feature, string text) => Assert.Single(feature.Query(new Input(text, text, SearchMode.Find, 1)));

    private static Task<Outcome> Run(NlFindFeature feature, string text) =>
        feature.Execute(Row(feature, text), new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken);

    private static List<string> Titles(Outcome outcome) => [.. Assert.IsType<Outcome.ShowItems>(outcome).Items.Select(item => item.Title)];

    [Fact]
    public async Task OnlyAPlainLanguagePhraseInFindModeGetsARow()
    {
        var feature = Started(Index("/r"), new FakeLauncher());
        var phrase = Row(feature, "the invoice i downloaded last week");
        Assert.Equal("nlfind:run", phrase.Id);
        Assert.Equal("Find: the invoice i downloaded last week", phrase.Title);
        Assert.Equal("nlfind", phrase.Source);
        Assert.Equal("the invoice i downloaded last week", phrase.Payload?["text"]?.GetValue<string>());
        Assert.Empty(feature.Query(new Input("budget", "budget", SearchMode.Find, 1)));
        Assert.Empty(feature.Query(new Input("the x", "the x", SearchMode.Command, 1)));

        feature.Stop();
        Assert.Empty(feature.Query(new Input("the x", "the x", SearchMode.Find, 1)));
        var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(phrase, new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken));
        Assert.Equal("natural-language finder is off", error.Message);
    }

    [Fact]
    public async Task AnOpenedPhraseIsCachedAndOpensAgainWithoutASearch()
    {
        const string Phrase = "the  invoice-2024 pdf from  downloads";
        using var store = SqliteStore.OpenInMemory();
        var first = new FakeLauncher();
        Assert.IsType<Outcome.HideLauncher>(await Run(Started(Index("/r", "invoice-2024.pdf", "holiday.png"), first, store: store), Phrase));
        store.Flush();
        var entry = store.NlCacheGet("the invoice-2024 pdf from downloads");
        Assert.Equal(new NlCacheEntry("the invoice-2024 pdf from downloads", Phrase, "/r/invoice-2024.pdf", "parser", null), entry);

        // The index no longer has the file: only the cache can open it.
        var again = new FakeLauncher();
        Assert.IsType<Outcome.HideLauncher>(await Run(Started(Index("/r"), again, store: store), Phrase));
        Assert.Equal(["xdg-open", "/r/invoice-2024.pdf"], Assert.Single(again.Started));
    }

    [Fact]
    public async Task AnEnginePickIsCachedWithItsConfidence()
    {
        using var store = SqliteStore.OpenInMemory();
        var engine = new FakeEngine("laya", new ChoiceAnswer(1, 0.9, "laya"));
        var launcher = new FakeLauncher();
        Assert.IsType<Outcome.HideLauncher>(await Run(Started(Index("/r", "invoice-a.pdf", "invoice-b.pdf"), launcher, [engine], store: store), "the invoice pdf"));
        store.Flush();
        var entry = Assert.IsType<NlCacheEntry>(store.NlCacheGet(NlFindFeature.CacheKey("the invoice pdf")));
        Assert.Equal("laya", entry.Engine);
        Assert.Equal(0.9, entry.P);
        Assert.Equal(Assert.Single(launcher.Started)[1], entry.ChosenPath);
    }

    [Fact]
    public async Task ACachedFileThatFailsTheGateIsNotOpened()
    {
        using var store = SqliteStore.OpenInMemory();
        store.NlCachePut(new NlCacheEntry(NlFindFeature.CacheKey("the invoice pdf"), "the invoice pdf", "/r/gone.pdf", "parser", null));
        store.Flush();
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "invoice-a.pdf", "invoice-b.pdf"), launcher, realFile: path => path == "/r/gone.pdf" ? null : path, store: store);
        Assert.Equal(2, Titles(await Run(feature, "the invoice pdf")).Count);
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task ARelativeDatePhraseNeverUsesTheCache()
    {
        const string Phrase = "the invoice i downloaded last week";
        using var store = SqliteStore.OpenInMemory();
        store.NlCachePut(new NlCacheEntry(NlFindFeature.CacheKey(Phrase), Phrase, "/r/old.pdf", "parser", null));
        store.Flush();
        var launcher = new FakeLauncher();
        _ = await Run(Started(Index("/r", "old.pdf"), launcher, store: store), Phrase);
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task AClearWinnerOfASafeTypeOpens()
    {
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "invoice-2024.pdf", "holiday.png"), launcher);
        Assert.IsType<Outcome.HideLauncher>(await Run(feature, "the invoice-2024 pdf from downloads"));
        Assert.Equal(["xdg-open", "/r/invoice-2024.pdf"], Assert.Single(launcher.Started));
    }

    [Fact]
    public async Task AnUnclearWinnerIsListedNeverOpened()
    {
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "invoice-a.pdf", "invoice-b.pdf"), launcher);
        Assert.Equal(["invoice-a.pdf", "invoice-b.pdf"], Titles(await Run(feature, "the invoice pdf")).Order(StringComparer.Ordinal));
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task AProgramNeverOpensFromAPhrase()
    {
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "setup-tool.sh"), launcher);
        Assert.Equal(["setup-tool.sh"], Titles(await Run(feature, "the setup-tool.sh")));
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task NoMatchListsNothingAndOpensNothing()
    {
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "holiday.png"), launcher);
        Assert.Empty(Titles(await Run(feature, "the invoice pdf")));
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task AFolderThePhraseNamesFiltersByPath()
    {
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "notes.txt"), launcher);
        Assert.Empty(Titles(await Run(feature, "notes in my music")));
        Assert.IsType<Outcome.HideLauncher>(await Run(feature, "notes in my downloads"));
    }

    [Fact]
    public async Task AnEngineAnswerAboveTheThresholdOpensThatCandidateAndSeesOnlyNamesAndFolders()
    {
        var engine = new FakeEngine("laya", new ChoiceAnswer(1, 0.9, "laya"));
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "invoice-a.pdf", "invoice-b.pdf"), launcher, [engine]);
        Assert.IsType<Outcome.HideLauncher>(await Run(feature, "the invoice pdf"));
        var question = Assert.Single(engine.Questions);
        Assert.Equal("the invoice pdf", question.Phrase);
        Assert.Equal(["invoice-a.pdf", "invoice-b.pdf"], question.Candidates.Select(c => c.Name).Order(StringComparer.Ordinal));
        Assert.All(question.Candidates, c => Assert.Equal("/r", c.Parent));
        Assert.Equal(["xdg-open", "/r/" + question.Candidates[1].Name], Assert.Single(launcher.Started));
    }

    [Fact]
    public async Task AnAnswerBelowTheThresholdEndsTheChainAndListsTheCandidates()
    {
        var unsure = new FakeEngine("laya", new ChoiceAnswer(0, 0.3, "laya"));
        var sure = new FakeEngine("kev", new ChoiceAnswer(0, 0.99, "kev"));
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "invoice-a.pdf", "invoice-b.pdf"), launcher, [unsure, sure]);
        Assert.Equal(2, Titles(await Run(feature, "the invoice pdf")).Count);
        Assert.Empty(sure.Questions);
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task AnEngineThatFailsIsSkipped()
    {
        var down = new FakeEngine("laya", null);
        var sure = new FakeEngine("kev", new ChoiceAnswer(0, 0.99, "kev"));
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "invoice-a.pdf", "invoice-b.pdf"), launcher, [down, sure]);
        Assert.IsType<Outcome.HideLauncher>(await Run(feature, "the invoice pdf"));
        Assert.Single(down.Questions);
        Assert.Single(launcher.Started);
    }

    [Fact]
    public async Task AnEngineCannotOpenAProgram()
    {
        var engine = new FakeEngine("laya", new ChoiceAnswer(0, 0.99, "laya"));
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "setup-a.sh", "setup-b.sh"), launcher, [engine]);
        Assert.Equal(2, Titles(await Run(feature, "the setup sh")).Count);
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task NoEngineIsAskedForASingleHit()
    {
        var engine = new FakeEngine("laya", new ChoiceAnswer(0, 0.99, "laya"));
        var feature = Started(Index("/r", "setup-tool.sh"), new FakeLauncher(), [engine]);
        _ = await Run(feature, "the setup-tool.sh");
        Assert.Empty(engine.Questions);
    }

    [Fact]
    public async Task TheGateDecidesOnTheRealFile()
    {
        var launcher = new FakeLauncher();
        var feature = Started(Index("/r", "invoice-2024.pdf"), launcher, realFile: _ => null);
        Assert.Equal(["invoice-2024.pdf"], Titles(await Run(feature, "the invoice-2024 pdf")));
        Assert.Empty(launcher.Started);
    }

    [Fact]
    public async Task ADatedPhraseMatchesTheModifiedDay()
    {
        using var folder = new TempFolder();
        var old = folder.File("invoice-2024.pdf");
        var recent = folder.File("invoice-2025.pdf");
        File.WriteAllText(old, "x");
        File.WriteAllText(recent, "x");
        File.SetLastWriteTime(old, new DateTime(2023, 6, 1, 12, 0, 0, DateTimeKind.Local));
        File.SetLastWriteTime(recent, new DateTime(2024, 5, 14, 12, 0, 0, DateTimeKind.Local));
        var launcher = new FakeLauncher();
        var feature = Started(Index(folder.Root, "invoice-2024.pdf", "invoice-2025.pdf"), launcher);

        Assert.IsType<Outcome.HideLauncher>(await Run(feature, "the invoice pdf from last year"));
        Assert.Equal(["xdg-open", old], Assert.Single(launcher.Started));

        // No name words: the filters alone pick the file, and a score of 0 is never a clear winner.
        Assert.Equal(["invoice-2025.pdf"], Titles(await Run(feature, "pdf from yesterday")));
        Assert.Single(launcher.Started);
    }

    [Fact]
    public void AutoOpenFollowsLinksAndRefusesWhatTheTargetIs()
    {
        using var folder = new TempFolder();
        var tool = folder.File("Tool");
        Directory.CreateDirectory(tool);
        var script = folder.File("run.sh");
        File.WriteAllText(script, "#!/bin/sh");
        var pdf = folder.File("real.pdf");
        File.WriteAllText(pdf, "%PDF");
        var toFolder = folder.File("invoice.pdf");
        File.CreateSymbolicLink(toFolder, tool);
        var toScript = folder.File("bill.pdf");
        File.CreateSymbolicLink(toScript, script);
        var alias = folder.File("alias.pdf");
        File.CreateSymbolicLink(alias, pdf);

        Assert.Null(NlFindFeature.AutoOpenTarget(toFolder));
        Assert.Null(NlFindFeature.AutoOpenTarget(toScript));
        Assert.Null(NlFindFeature.AutoOpenTarget(tool));
        Assert.Null(NlFindFeature.AutoOpenTarget(script));
        Assert.Null(NlFindFeature.AutoOpenTarget(folder.File("gone.pdf")));
        Assert.Equal(pdf, NlFindFeature.AutoOpenTarget(pdf));
        Assert.Equal(pdf, NlFindFeature.AutoOpenTarget(alias));
    }
}
