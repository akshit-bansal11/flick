using System.Text.Json.Nodes;
using Tomlyn.Model;

namespace Flick;

/// <summary>Clipboard history (<c>&lt;</c>): ports of the tests in <c>crates/features/src/clipboard</c>, over a fake clipboard and an in-memory store.</summary>
public class ClipboardTests
{
    private static Input Typed(string text) => new("<" + text, text, SearchMode.Clipboard, 1);

    private static FeatureCtx Ctx(IStore store, bool paused = false)
    {
        var config = new AppConfig();
        config.Features["clipboard"] = new TomlTable { ["enabled"] = true, ["paused"] = paused };
        return new FeatureCtx(new ConfigBox(config), store, new DiscardSink(), new TaskScope());
    }

    // Waits (up to 5 s) for the feature's background task to reach a state.
    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
    }

    [Theory]
    [InlineData("hello world", "gedit", false, false, "", null)]
    [InlineData("hunter2", "KeePassXC", true, false, "", "Excluded")]
    [InlineData("hello", "gedit", false, true, "", "Paused")]
    [InlineData("hello", "notepad.exe", false, false, "notepad.exe", "IgnoredApp")]
    [InlineData("hello", "notepad.exe", false, false, "Notepad", "IgnoredApp")]
    [InlineData("hello", "notepad.exe", false, false, " NOTEPAD.EXE ", "IgnoredApp")]
    [InlineData("hello", "KeePassXC", false, false, "keepassxc", "IgnoredApp")]
    [InlineData("hello", "notepad.exe", false, false, "note", null)]
    [InlineData("hello", "", false, false, "", null)]
    [InlineData("", "gedit", false, false, "", "Empty")]
    [InlineData("  \n\t", "gedit", false, false, "", "Empty")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaa", "gedit", false, false, "", "TooLong")]
    [InlineData("éééééééééééééééééééé", "gedit", false, false, "", null)]
    public void TheFilterTable(string text, string app, bool excluded, bool paused, string ignored, string? expected)
    {
        var decision = ClipFilter.Decide(text, app, excluded, paused, [ignored], 20);
        Assert.Equal(expected, decision?.ToString());
    }

    [Fact]
    public void AFakeApiKeyIsSkipped()
    {
        // Split so secret scanners do not flag the fake key.
        var key = "ghp_" + "abcdefghij" + "klmnopqrstuvwxyz0123";
        Assert.Equal(ClipSkip.Secret, ClipFilter.Decide(key, "code", false, false, [], 100));
    }

    [Fact]
    public void AgeBuckets()
    {
        Assert.Equal("just now", ClipboardFeature.Age(59_000, 0));
        Assert.Equal("1 min ago", ClipboardFeature.Age(60_000, 0));
        Assert.Equal("2 h ago", ClipboardFeature.Age(7_200_000, 0));
        Assert.Equal("3 d ago", ClipboardFeature.Age(3 * 86_400_000L, 0));
        Assert.Equal("just now", ClipboardFeature.Age(0, 5_000));
    }

    [Fact]
    public void OffByDefaultWithRestartFields()
    {
        var feature = new ClipboardFeature(new FakeClipboard(), Availability.Yes);
        Assert.False(feature.DefaultEnabled);
        IFeature asFeature = feature;
        Assert.True(asFeature.NeedsRestart(["max_items"]));
        Assert.True(asFeature.NeedsRestart(["paused"]));
        Assert.False(asFeature.NeedsRestart(["ignored_apps"]));
        Assert.Equal([SearchMode.Clipboard], feature.Modes);
        Assert.False(new ClipboardFeature(new FakeClipboard(), Availability.No(ClipboardFeature.WaylandReason)).Availability.IsAvailable);
    }

    [Fact]
    public async Task ACopyIsStoredAndListedNewestFirst()
    {
        using var store = SqliteStore.OpenInMemory();
        var clipboard = new FakeClipboard();
        var feature = new ClipboardFeature(clipboard, Availability.Yes);
        var ctx = Ctx(store);
        feature.Start(ctx);
        Assert.True(clipboard.Watching);

        clipboard.Copy(new ClipContent("cargo test -p features", "gnome-terminal", false));
        await Until(() => feature.Query(Typed(string.Empty)).Count == 1);
        clipboard.Copy(new ClipContent("Meeting at noon\nroom 4", "gedit", false));
        await Until(() => feature.Query(Typed(string.Empty)).Count == 2);

        var rows = feature.Query(Typed(string.Empty));
        Assert.Equal(2, rows.Count);
        Assert.Equal("Meeting at noon", rows[0].Title);
        Assert.Equal("gedit - just now", rows[0].Subtitle);
        Assert.Equal(ItemKind.Clip, rows[0].Kind);
        Assert.Equal("clipboard", rows[0].Source);
        Assert.StartsWith("clip:", rows[0].Id, StringComparison.Ordinal);
        Assert.Equal([ActionKind.Primary, ActionKind.CopyResult, ActionKind.Custom("delete")], rows[0].Actions);

        feature.Stop();
        await ctx.Tasks.ShutdownAsync();
        Assert.False(clipboard.Watching);
        Assert.Equal(0, ctx.Tasks.Active);
        ctx.Tasks.Dispose();
    }

    [Fact]
    public async Task ExcludedAndSecretCopiesAreNotStored()
    {
        using var store = SqliteStore.OpenInMemory();
        var clipboard = new FakeClipboard();
        var feature = new ClipboardFeature(clipboard, Availability.Yes);
        var ctx = Ctx(store);
        feature.Start(ctx);

        // One copy at a time: the clipboard holds only the latest, and each must be read before the next replaces it.
        clipboard.Copy(new ClipContent(null, string.Empty, true));
        await Until(() => clipboard.Reads >= 1);
        clipboard.Copy(new ClipContent("ghp_" + "abcdefghij" + "klmnopqrstuvwxyz0123", "code", false));
        await Until(() => clipboard.Reads >= 2);
        clipboard.Copy(new ClipContent("kept", "gedit", false));
        await Until(() => feature.Query(Typed(string.Empty)).Count == 1);

        store.Flush();
        Assert.Equal(["kept"], store.ClipList(100).Select(row => row.Text));
        feature.Stop();
        await ctx.Tasks.ShutdownAsync();
        ctx.Tasks.Dispose();
    }

    [Fact]
    public async Task EveryWordMustMatchCaseInsensitive()
    {
        using var store = SqliteStore.OpenInMemory();
        store.ClipPut("cargo test -p features", "a", 1, 100);
        store.ClipPut("Meeting at noon\nroom 4", "a", 2, 100);
        store.Flush();
        var feature = await PausedOver(store);

        Assert.Equal(["Meeting at noon"], feature.Query(Typed("ROOM noon")).Select(row => row.Title));
        Assert.Equal(["cargo test -p features"], feature.Query(Typed("cargo")).Select(row => row.Title));
        Assert.Empty(feature.Query(Typed("cargo noon")));
    }

    [Fact]
    public async Task TheTitleIsTheFirstLineCapped()
    {
        using var store = SqliteStore.OpenInMemory();
        store.ClipPut("\n  " + new string('x', 200) + "\nsecond", "a", 1, 100);
        store.Flush();
        var feature = await PausedOver(store);
        Assert.Equal(new string('x', 120), feature.Query(Typed(string.Empty))[0].Title);
    }

    [Fact]
    public async Task EnterPastesAndDeleteForgets()
    {
        using var store = SqliteStore.OpenInMemory();
        store.ClipPut("one", "a", 1, 100);
        store.ClipPut("two", "a", 2, 100);
        store.Flush();
        var feature = await PausedOver(store);
        var rows = feature.Query(Typed(string.Empty));
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(new Outcome.Paste("two", 0), await feature.Execute(rows[0], new FeatureAction(ActionKind.Primary), ct));
        var shown = Assert.IsType<Outcome.ShowItems>(await feature.Execute(rows[0], new FeatureAction(ActionKind.Custom("delete")), ct));
        Assert.Equal(["one"], shown.Items.Select(item => item.Title));
        store.Flush();
        Assert.Equal(["one"], store.ClipList(10).Select(row => row.Text));
    }

    [Fact]
    public async Task DeleteIsCommittedBeforeTheRowsReturn()
    {
        using var store = SqliteStore.OpenInMemory();
        store.ClipPut("one", "a", 1, 100);
        store.ClipPut("two", "a", 2, 100);
        store.Flush();
        var feature = await PausedOver(store);
        var rows = feature.Query(Typed(string.Empty));
        _ = await feature.Execute(rows[0], new FeatureAction(ActionKind.Custom("delete")), TestContext.Current.CancellationToken);

        // No Flush here: the reload on the next keystroke must not bring the row back.
        Assert.Equal(["one"], store.ClipList(10).Select(row => row.Text));
    }

    [Fact]
    public async Task DeleteKeepsTheTypedFilter()
    {
        using var store = SqliteStore.OpenInMemory();
        store.ClipPut("alpha two", "a", 1, 100);
        store.ClipPut("beta", "a", 2, 100);
        store.ClipPut("alpha one", "a", 3, 100);
        store.Flush();
        var feature = await PausedOver(store);
        var rows = feature.Query(Typed("alpha"));
        Assert.Equal(["alpha one", "alpha two"], rows.Select(row => row.Title));
        var shown = Assert.IsType<Outcome.ShowItems>(
            await feature.Execute(rows[0], new FeatureAction(ActionKind.Custom("delete")), TestContext.Current.CancellationToken));
        Assert.Equal(["alpha two"], shown.Items.Select(item => item.Title));
    }

    [Fact]
    public async Task APausedStartRunsNothingAndStopClears()
    {
        using var store = SqliteStore.OpenInMemory();
        store.ClipPut("kept", "a", 1, 100);
        store.Flush();
        var clipboard = new FakeClipboard();
        var feature = new ClipboardFeature(clipboard, Availability.Yes);
        var ctx = Ctx(store, paused: true);
        feature.Start(ctx);

        Assert.False(clipboard.Watching);
        Assert.Equal(0, ctx.Tasks.Active);
        await feature.Prepare(Typed(string.Empty), TestContext.Current.CancellationToken);
        Assert.Single(feature.Query(Typed(string.Empty)));

        feature.Stop();
        Assert.Empty(feature.Query(Typed(string.Empty)));
        await feature.Prepare(Typed(string.Empty), TestContext.Current.CancellationToken);
        Assert.Empty(feature.Query(Typed(string.Empty)));
        ctx.Tasks.Dispose();
    }

    private static async Task<ClipboardFeature> PausedOver(IStore store)
    {
        var feature = new ClipboardFeature(new FakeClipboard(), Availability.Yes);
        feature.Start(Ctx(store, paused: true));
        await feature.Prepare(Typed(string.Empty), TestContext.Current.CancellationToken);
        return feature;
    }

    private sealed class FakeClipboard : IClipboardWatch
    {
        private readonly Lock gate = new();
        private ClipContent? current;
        private Action? notify;
        private int reads;

        public int Reads
        {
            get
            {
                lock (gate)
                {
                    return reads;
                }
            }
        }

        public bool Watching
        {
            get
            {
                lock (gate)
                {
                    return notify is not null;
                }
            }
        }

        public IDisposable Watch(Action onChange)
        {
            lock (gate)
            {
                notify = onChange;
            }

            return new Stopper(this);
        }

        public ClipContent? Read()
        {
            lock (gate)
            {
                reads++;
                return current;
            }
        }

        // A copy replaces the content and tells the watcher, as the X11 owner change does.
        public void Copy(ClipContent content)
        {
            Action? changed;
            lock (gate)
            {
                current = content;
                changed = notify;
            }

            changed?.Invoke();
        }

        private sealed class Stopper(FakeClipboard owner) : IDisposable
        {
            public void Dispose()
            {
                lock (owner.gate)
                {
                    owner.notify = null;
                }
            }
        }
    }

    private sealed class DiscardSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }
}
