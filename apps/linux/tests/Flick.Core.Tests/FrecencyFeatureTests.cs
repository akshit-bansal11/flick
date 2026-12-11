using System.Text.Json.Nodes;

namespace Flick;

/// <summary>The frecency feature over a real store in a temp folder: launches persist, load back as boosts, and prefixes are learned.</summary>
public class FrecencyFeatureTests
{
    // Real time: opening the store prunes rows that have decayed to nothing by now.
    private static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    private static FeatureCtx Ctx(IStore? store) => new(new ConfigBox(new AppConfig()), store, new NullSink(), new TaskScope());

    private static void Settle(FeatureCtx ctx) => Assert.True(SpinWait.SpinUntil(() => ctx.Tasks.Active == 0, TimeSpan.FromSeconds(5)));

    private static Input Typed(string text) => new(text, text, SearchMode.Command, 1);

    private static Item App(string id) => new(id, ItemKind.App, id, "apps");

    [Fact]
    public void APickIsWrittenToTheStoreAndBoostsAfterARestart()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        var (store, _) = SqliteStore.Open(path);
        using (store)
        {
            var feature = new FrecencyFeature(() => Now);
            var ctx = Ctx(store);
            feature.Start(ctx);
            Settle(ctx);
            Assert.Equal(0f, feature.RankBoost(Typed(string.Empty), App("app:a")));

            feature.OnChosen(Typed("Fi"), App("app:a"));
            store.Flush();
            var row = Assert.Single(store.LoadFrecency());
            Assert.Equal("app:a", row.ItemKey);
            Assert.Equal("app", row.Kind);
            Assert.Equal("app:a", store.PrefixChoice("fi"));
        }

        var (again, _) = SqliteStore.Open(path);
        using (again)
        {
            var feature = new FrecencyFeature(() => Now);
            var ctx = Ctx(again);
            feature.Start(ctx);
            Settle(ctx);
            Assert.Equal((double)Frecency.Squash(1.0), (double)feature.RankBoost(Typed(string.Empty), App("app:a")), 5);

            // The learned prefix is read once per typed text, off the keystroke path.
            Assert.Empty(feature.Query(Typed("FI")));
            Settle(ctx);
            Assert.Equal((double)(Frecency.Squash(1.0) + Frecency.PrefixBoost), (double)feature.RankBoost(Typed("fI"), App("app:a")), 5);
            Assert.Equal(0f, feature.RankBoost(Typed("fi"), App("app:b")));
        }
    }

    [Fact]
    public void PrivateSourcesAreNeverRecorded()
    {
        using var store = SqliteStore.OpenInMemory();
        var feature = new FrecencyFeature(() => Now);
        var ctx = Ctx(store);
        feature.Start(ctx);
        Settle(ctx);

        feature.OnChosen(Typed("x"), new Item("clip:1", ItemKind.Command, "secret", "clipboard"));
        store.Flush();

        Assert.Empty(store.LoadFrecency());
        Assert.Equal(0f, feature.RankBoost(Typed("x"), new Item("clip:1", ItemKind.Command, "secret", "clipboard")));
    }

    [Fact]
    public void ClearHistoryEmptiesTheStoreAndMemory()
    {
        using var store = SqliteStore.OpenInMemory();
        var feature = new FrecencyFeature(() => Now);
        var ctx = Ctx(store);
        feature.Start(ctx);
        Settle(ctx);
        feature.OnChosen(Typed("a"), App("app:a"));

        feature.ClearHistory();
        store.Flush();

        Assert.Empty(store.LoadFrecency());
        Assert.Equal(0f, feature.RankBoost(Typed("a"), App("app:a")));
    }

    [Fact]
    public void WithoutAStoreItRanksFromThisRunOnly()
    {
        var feature = new FrecencyFeature(() => Now);
        feature.Start(Ctx(null));

        feature.OnChosen(Typed("a"), App("app:a"));

        Assert.Equal((double)(Frecency.Squash(1.0) + Frecency.PrefixBoost), (double)feature.RankBoost(Typed("a"), App("app:a")), 5);
    }
}
