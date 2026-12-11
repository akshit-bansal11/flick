using Tomlyn.Model;

namespace Flick;

public class RegistryTests
{
    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, System.Text.Json.Nodes.JsonNode? payload)
        {
        }
    }

    private sealed class Stub(string id, bool fail = false, SearchMode[]? modes = null, bool restartOnN = true, Availability? availability = null) : IFeature
    {
        private int prepared;

        public string Id { get; } = id;

        public string Title => "Stub";

        public string VersionTag => "v0.0.0";

        public string Summary => "stub";

        public bool DefaultEnabled => true;

        public IReadOnlyList<SearchMode> Modes { get; } = modes ?? [SearchMode.Command];

        public Availability Availability { get; } = availability ?? Availability.Yes;

        public SettingsSchema SettingsSchema { get; } =
            new([new Field("n", "n", new FieldKind.Bool()) { Restart = restartOnN }]);

        public int Starts { get; private set; }

        public int Stops { get; private set; }

        public int Prepared => Volatile.Read(ref prepared);

        public TaskScope? Scope { get; private set; }

        public void Start(FeatureCtx ctx)
        {
            if (fail)
            {
                throw FeatureException.Start(Id, "nope");
            }

            Starts++;
            Scope = ctx.Tasks;

            // A background task that only ends when the scope cancels it.
            ctx.Tasks.Spawn(async token =>
            {
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(5, token);
                }
            });
        }

        public void Stop() => Stops++;

        public Task Prepare(Input input, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref prepared);
            return Task.CompletedTask;
        }

        public IReadOnlyList<Item> Query(Input input) => [new Item($"{Id}:1", ItemKind.Command, Id, Id)];

        public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken) => Task.FromResult<Outcome>(new Outcome.Done());
    }

    private static FeatureCtx Context(AppConfig? config = null) => new(new ConfigBox(config ?? new AppConfig()), null, new NullSink(), new TaskScope());

    private static Input Req(SearchMode mode = SearchMode.Command) => new("x", "x", mode, 1);

    private static AppConfig WithFeature(string id, TomlTable table)
    {
        var config = new AppConfig();
        config.Features[id] = table;
        return config;
    }

    [Fact]
    public async Task OnByDefaultThenToggleOffLeavesNoTask()
    {
        var stub = new Stub("a");
        using var registry = new FeatureRegistry();
        await registry.Register(stub);
        var ctx = Context();
        await registry.ApplyConfig(ctx.Config.Current, ctx);
        Assert.Equal(["a"], registry.RunningIds());
        Assert.Equal(1, stub.Starts);
        var scope = Assert.IsType<TaskScope>(stub.Scope);
        Assert.Equal(1, scope.Active);

        await registry.SetEnabled("a", false, ctx);

        Assert.Equal(0, scope.Active);
        Assert.True(scope.IsCancelled);
        Assert.Empty(registry.RunningIds());
        Assert.Equal(1, stub.Stops);
        Assert.Empty(registry.QueryAll(Req()));
        var view = Assert.Single(await registry.Views(ctx.Config.Current));
        Assert.Equal(FeatureState.Stopped, view.Status);
        Assert.False(view.Enabled);
    }

    [Fact]
    public async Task StopAllLeavesNoTask()
    {
        var a = new Stub("a");
        var b = new Stub("b");
        using var registry = new FeatureRegistry();
        await registry.Register(a);
        await registry.Register(b);
        var ctx = Context();
        await registry.ApplyConfig(ctx.Config.Current, ctx);
        var scopes = new[] { Assert.IsType<TaskScope>(a.Scope), Assert.IsType<TaskScope>(b.Scope) };

        await registry.StopAll();

        Assert.Equal([0, 0], scopes.Select(s => s.Active));
    }

    [Fact]
    public async Task TaskScopeShutdownCancelsAndDrains()
    {
        var scope = new TaskScope();
        var running = new TaskCompletionSource();
        scope.Spawn(async token =>
        {
            running.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        });
        var child = scope.Child();
        child.Spawn(token => Task.Delay(Timeout.Infinite, token));
        await running.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, scope.Active);
        Assert.Equal(1, child.Active);

        await scope.ShutdownAsync();

        Assert.Equal(0, scope.Active);
        Assert.Equal(0, child.Active);
        scope.Spawn(_ =>
        {
            Assert.Fail("a cancelled scope runs nothing");
            return Task.CompletedTask;
        });
        Assert.Equal(0, scope.Active);
    }

    [Fact]
    public async Task ConfigOffStopsAndOnStartsAgain()
    {
        var stub = new Stub("a");
        using var registry = new FeatureRegistry();
        await registry.Register(stub);
        var config = WithFeature("a", new TomlTable { ["enabled"] = false });
        var ctx = Context(config);

        await registry.ApplyConfig(config, ctx);
        Assert.Empty(registry.RunningIds());
        Assert.Equal(0, stub.Starts);

        await registry.SetEnabled("a", true, ctx);
        Assert.Equal(["a"], registry.RunningIds());
        Assert.True((bool)ctx.Config.Current.Features["a"]["enabled"]!);

        await registry.StopAll();
        Assert.Empty(registry.RunningIds());
        var counts = await registry.OnCount();
        Assert.Equal((0, 1), counts);
    }

    [Fact]
    public async Task FailedStartIsSkippedAndKeepsItsError()
    {
        using var registry = new FeatureRegistry();
        await registry.Register(new Stub("bad", fail: true));
        await registry.Register(new Stub("good"));
        var ctx = Context();

        await registry.ApplyConfig(ctx.Config.Current, ctx);

        Assert.Equal(["good"], registry.RunningIds());
        var views = await registry.Views(ctx.Config.Current);
        Assert.Equal(FeatureState.Failed, views[0].Status);
        Assert.True(views[0].Enabled);
        Assert.Equal("feature bad failed to start: nope", views[0].Error);

        await registry.SetEnabled("bad", false, ctx);
        var after = await registry.Views(ctx.Config.Current);
        Assert.Equal(FeatureState.Stopped, after[0].Status);
        Assert.Null(after[0].Error);
    }

    [Fact]
    public async Task UnknownIdThrows()
    {
        using var registry = new FeatureRegistry();

        var error = await Assert.ThrowsAsync<FeatureException>(() => registry.SetEnabled("nope", true, Context()));

        Assert.Equal(FeatureErrorKind.Unknown, error.Kind);
    }

    [Fact]
    public async Task AnUnavailableFeatureIsNeverStartedNorOffered()
    {
        var stub = new Stub("windows", modes: [SearchMode.Windows], availability: Availability.No("needs X11"));
        using var registry = new FeatureRegistry();
        await registry.Register(stub);
        var ctx = Context();

        await registry.ApplyConfig(ctx.Config.Current, ctx);
        await registry.SetEnabled("windows", true, ctx);

        Assert.Equal(0, stub.Starts);
        Assert.Empty(registry.RunningIds());
        Assert.True(registry.Knows("windows"));
        var view = Assert.Single(await registry.Views(ctx.Config.Current));
        Assert.Equal(FeatureState.Unavailable, view.Status);
        Assert.Equal("needs X11", view.Error);
        Assert.False(view.Enabled);
        Assert.DoesNotContain(Mode.Windows, ModeTable.Available(registry.RunningIds()));
    }

    [Fact]
    public async Task AnAvailableFeatureOffersItsMode()
    {
        using var registry = new FeatureRegistry();
        await registry.Register(new Stub("windows", modes: [SearchMode.Windows]));
        var ctx = Context();

        await registry.ApplyConfig(ctx.Config.Current, ctx);

        Assert.Contains(Mode.Windows, ModeTable.Available(registry.RunningIds()));
    }

    [Fact]
    public async Task QueryFiltersByModeAndSelection()
    {
        using var registry = new FeatureRegistry();
        await registry.Register(new Stub("a", modes: [SearchMode.Command]));
        await registry.Register(new Stub("b", modes: [SearchMode.Windows]));
        var ctx = Context();
        await registry.ApplyConfig(ctx.Config.Current, ctx);

        Assert.Equal(["a:1"], registry.QueryAll(Req(SearchMode.Command)).Select(i => i.Id));
        Assert.Equal(["b:1"], registry.QueryAll(Req(SearchMode.Windows)).Select(i => i.Id));
        Assert.Empty(registry.QuerySel(Req(), FeatureSel.None));
        Assert.Empty(registry.QuerySel(Req(), FeatureSel.Ids("b")));
        Assert.Equal(["b:1"], registry.QuerySel(Req(SearchMode.Windows), FeatureSel.Ids("b")).Select(i => i.Id));
        Assert.True(registry.Knows("a"));
        Assert.False(registry.Knows("c"));
    }

    [Fact]
    public async Task PrepareRunsOnlyForPickedFeatures()
    {
        var a = new Stub("a", modes: [SearchMode.Command]);
        var b = new Stub("b", modes: [SearchMode.Windows]);
        using var registry = new FeatureRegistry();
        await registry.Register(a);
        await registry.Register(b);
        var ctx = Context();
        await registry.ApplyConfig(ctx.Config.Current, ctx);

        await registry.PrepareSel(Req(), FeatureSel.All, TestContext.Current.CancellationToken);
        Assert.Equal(1, a.Prepared);
        Assert.Equal(0, b.Prepared);

        await registry.PrepareSel(Req(), FeatureSel.Ids("b"), TestContext.Current.CancellationToken);
        Assert.Equal(0, b.Prepared);
    }

    [Fact]
    public async Task OptionsRestartOnlyWhenARestartKeyChanges()
    {
        var stub = new Stub("a");
        using var registry = new FeatureRegistry();
        await registry.Register(stub);
        var ctx = Context();
        await registry.ApplyConfig(ctx.Config.Current, ctx);

        await registry.SetOptions("a", new TomlTable { ["n"] = true }, ctx);
        Assert.Equal(2, stub.Starts);
        Assert.Equal(1, stub.Stops);

        await registry.SetOptions("a", new TomlTable { ["n"] = true }, ctx);
        Assert.Equal(2, stub.Starts);

        await registry.SetOptions("a", new TomlTable { ["n"] = true, ["extra"] = "x" }, ctx);
        Assert.Equal(2, stub.Starts);
    }

    [Fact]
    public async Task InvalidOptionsAreRejectedAndNotApplied()
    {
        using var registry = new FeatureRegistry();
        await registry.Register(new Stub("a"));
        var ctx = Context();

        var error = await Assert.ThrowsAsync<FeatureException>(() => registry.SetOptions("a", new TomlTable { ["n"] = "yes" }, ctx));

        Assert.Equal(FeatureErrorKind.Options, error.Kind);
        Assert.Equal("invalid options: n: expected true or false", error.Message);
        Assert.False(ctx.Config.Current.Features.TryGetValue("a", out var table) && table.ContainsKey("n"));
    }

    [Fact]
    public async Task OptionsKeepEnabled()
    {
        using var registry = new FeatureRegistry();
        await registry.Register(new Stub("a"));
        var ctx = Context();
        await registry.SetEnabled("a", false, ctx);

        await registry.SetOptions("a", new TomlTable { ["n"] = true }, ctx);

        Assert.False((bool)ctx.Config.Current.Features["a"]["enabled"]!);
    }

    [Fact]
    public void NeedsRestartDefaultReadsTheSchema()
    {
        Assert.True(((IFeature)new Stub("a")).NeedsRestart(["n"]));
        Assert.False(((IFeature)new Stub("a")).NeedsRestart(["other"]));
        Assert.False(((IFeature)new Stub("a", restartOnN: false)).NeedsRestart(["n"]));
    }

    [Fact]
    public void SchemaRejectsOutOfRangeSecretsAndBadTypes()
    {
        var schema = new SettingsSchema(
        [
            new Field("days", "Days", new FieldKind.Number(1, 30, 1)),
            new Field("key", "Key", new FieldKind.Secret("x/{id}")) { Restart = true },
            new Field("mode", "Mode", new FieldKind.Select(["a", "b"])),
            new Field("list", "List", new FieldKind.StringList()),
            new Field("rows", "Rows", new FieldKind.KeyedList([new Column("k", "K")])),
            new Field("where", "Where", new FieldKind.Path()),
        ]);

        void Bad(string key, object value) => Assert.Throws<FeatureException>(() => SchemaCheck.Validate(schema, new TomlTable { [key] = value }));
        void Good(string key, object value) => SchemaCheck.Validate(schema, new TomlTable { [key] = value });

        Bad("days", 99L);
        Bad("days", "7");
        Good("days", 7.5);
        SchemaCheck.Validate(schema, new TomlTable { ["days"] = 7L, ["other"] = 1L });
        Bad("key", "abc");
        Bad("mode", "c");
        Good("mode", "b");
        Bad("list", new TomlArray { 1L });
        Good("list", new TomlArray { "a" });
        Bad("rows", "no");
        Bad("rows", new TomlArray { 1L });
        Bad("rows", new TomlArray { new TomlTable { ["k"] = 3L } });
        Good("rows", new TomlArray { new TomlTable { ["k"] = "v" } });
        Bad("where", true);
    }

    [Fact]
    public void ConfigBoxUpdatesAtomically()
    {
        var box = new ConfigBox(new AppConfig());

        var result = box.Update(c => c.General.LaunchAtStartup = true);

        Assert.True(result.General.LaunchAtStartup);
        Assert.True(box.Current.General.LaunchAtStartup);
    }
}
