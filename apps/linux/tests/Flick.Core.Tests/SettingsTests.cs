using System.Text.Json.Nodes;
using Flick.Theme;
using Tomlyn.Model;

namespace Flick;

public class SettingsTests
{
    private static readonly Field[] AllKinds =
    [
        new("on", "On", new FieldKind.Bool()) { Default = JsonValue.Create(true) },
        new("days", "Days", new FieldKind.Number(1, 90, 1)) { Default = JsonValue.Create(7), Restart = true },
        new("ratio", "Ratio", new FieldKind.Number(0, 1, 0.1)) { Default = JsonValue.Create(0.5) },
        new("name", "Name", new FieldKind.Text("type")) { Default = JsonValue.Create("x") },
        new("pick", "Pick", new FieldKind.Select(["a", "b"])) { Default = JsonValue.Create("a") },
        new("tags", "Tags", new FieldKind.StringList()) { Default = new JsonArray(JsonValue.Create("t1")) },
        new("rows", "Rows", new FieldKind.KeyedList([new Column("k", "Key"), new Column("u", "URL")]))
        {
            Default = new JsonArray(new JsonObject { ["k"] = "g", ["u"] = "https://g.test/{q}" }),
        },
        new("folder", "Folder", new FieldKind.Path()),
        new("token", "Token", new FieldKind.Secret("integration.x@h.test")),
    ];

    private sealed class FakeVault(params string[] present) : ISecretVault
    {
        public List<string> Saved { get; } = [];

        public List<string> Deleted { get; } = [];

        public SecretSaveResult Result { get; set; } = SecretSaveResult.Saved;

        public KeyringState State => KeyringState.Ready;

        public SecretSaveResult Set(SecretName name, SecretString value)
        {
            Saved.Add(name.Full);
            return Result;
        }

        public bool Delete(SecretName name)
        {
            Deleted.Add(name.Full);
            return true;
        }

        public SecretInfo Info(SecretName name) =>
            new(name.Full, present.Contains(name.Full) || Saved.Contains(name.Full), null, name.Host, null, null);

        public IReadOnlyList<SecretInfo> List() => [];
    }

    private static SecretName Name(string full) => SecretName.Parse(full) ?? throw new InvalidOperationException("bad name " + full);

    [Fact]
    public void AStoreThatCouldNotReadItsFileRefusesToSaveAndWritesNothing()
    {
        using var temp = new TempFolder();
        var path = temp.File("config.toml");
        var store = new SettingsStore(new ConfigBox(new AppConfig()), path, safeToSave: false);

        var error = Assert.Throws<FeatureException>(() => store.Edit(c => c.General.CheckUpdates = false));

        Assert.Equal(SettingsStore.NotSaved, error.Message);
        Assert.False(File.Exists(path));
        Assert.True(store.Box.Current.General.CheckUpdates);
        Assert.Throws<FeatureException>(store.Save);
    }

    [Fact]
    public void AnEditIsSavedAndBecomesLive()
    {
        using var temp = new TempFolder();
        var path = temp.File("config.toml");
        var store = new SettingsStore(new ConfigBox(new AppConfig()), path, safeToSave: true);

        store.Edit(c => c.General.CheckUpdates = false);

        Assert.False(store.Box.Current.General.CheckUpdates);
        Assert.False(ConfigFile.Load(path).Config.General.CheckUpdates);
    }

    [Fact]
    public void ARefusedEditLeavesTheLiveConfigAndTheFileAlone()
    {
        using var temp = new TempFolder();
        var path = temp.File("config.toml");
        var store = new SettingsStore(new ConfigBox(new AppConfig()), path, safeToSave: true);
        var before = store.Box.Current;

        Assert.Throws<FeatureException>(() => store.Edit(c =>
        {
            c.General.CheckUpdates = false;
            throw FeatureException.Other("no");
        }));

        Assert.Same(before, store.Box.Current);
        Assert.True(store.Box.Current.General.CheckUpdates);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void TheFormStartsFromStoredOptionsElseDefaultsAndSkipsSecrets()
    {
        var form = new SchemaForm(new SettingsSchema(AllKinds), new TomlTable { ["name"] = "stored" });

        Assert.True(form.Bool("on"));
        Assert.Equal("7", form.Text("days"));
        Assert.Equal("0.5", form.Text("ratio"));
        Assert.Equal("stored", form.Text("name"));
        Assert.Equal("a", form.Text("pick"));
        Assert.Equal(["t1"], form.List("tags"));
        Assert.Equal("https://g.test/{q}", form.Rows("rows")[0]["u"]);
        Assert.Equal(string.Empty, form.Text("folder"));
        Assert.False(form.Draft.ContainsKey("token"));
        Assert.Null(form.Validate());
    }

    [Fact]
    public void EveryFieldKindEditsAndPassesTheSchemaCheck()
    {
        var schema = new SettingsSchema(AllKinds);
        var form = new SchemaForm(schema, new TomlTable());

        form.SetBool("on", false);
        form.SetNumber("days", "30");
        form.SetNumber("ratio", "0.25");
        form.SetText("name", "n");
        form.SetText("pick", "b");
        form.SetText("folder", "/home/u");
        Assert.True(form.AddItem("tags", " t2 "));
        Assert.False(form.AddItem("tags", "t2"));
        Assert.False(form.AddItem("tags", "  "));
        form.RemoveItem("tags", 0);
        form.AddRow("rows");
        form.EditRow("rows", 1, "k", "w");
        form.MoveRow("rows", 1, 0);
        form.RemoveRow("rows", 1);

        Assert.False(form.Bool("on"));
        Assert.Equal(30L, form.Draft["days"]);
        Assert.Equal(0.25, form.Draft["ratio"]);
        Assert.Equal(["t2"], form.List("tags"));
        var row = Assert.Single(form.Rows("rows"));
        Assert.Equal("w", row["k"]);
        Assert.Equal(string.Empty, row["u"]);
        Assert.Null(form.Validate());
        SchemaCheck.Validate(schema, form.Draft);
    }

    [Fact]
    public void LongTextHoldsAtMost4000Characters()
    {
        var schema = new SettingsSchema([new Field("prompt", "Prompt", new FieldKind.LongText("default")) { Default = JsonValue.Create(string.Empty) }]);
        var form = new SchemaForm(schema, new TomlTable());
        form.SetText("prompt", "line one\nline two" + new string('a', FieldKind.LongText.MaxLength - 17));
        Assert.Null(form.Validate());
        SchemaCheck.Validate(schema, form.Draft);

        form.SetText("prompt", new string('a', FieldKind.LongText.MaxLength + 1));
        Assert.Equal("Prompt: at most 4000 characters", form.Validate());
        var e = Assert.Throws<FeatureException>(() => SchemaCheck.Validate(schema, form.Draft));
        Assert.Contains("prompt: at most 4000 characters", e.Message, StringComparison.Ordinal);
        Assert.Throws<FeatureException>(() => SchemaCheck.Validate(schema, new TomlTable { ["prompt"] = 3L }));
    }

    [Fact]
    public void NumbersAreCheckedWithWindowsWording()
    {
        var form = new SchemaForm(new SettingsSchema(AllKinds), new TomlTable());

        form.SetNumber("days", "abc");
        Assert.Equal("Days: enter a number", form.Validate());
        form.SetNumber("days", "91");
        Assert.Equal("Days: must be between 1 and 90", form.Validate());
    }

    [Fact]
    public void AHotkeyNeedsAModifierAndAvoidsDesktopShortcuts()
    {
        var config = new AppConfig();

        Assert.Equal(HotkeySettings.NoModifier, HotkeySettings.Validate("K", HotkeySettings.Launcher, config));
        Assert.Equal(HotkeySettings.Reserved, HotkeySettings.Validate("alt+tab", HotkeySettings.Launcher, config));
        Assert.Null(HotkeySettings.Validate("Ctrl+Alt+K", HotkeySettings.Launcher, config));
    }

    [Fact]
    public void AClashNamesTheOtherBinding()
    {
        var config = new AppConfig();

        var why = HotkeySettings.Validate("alt+shift+s", HotkeySettings.Launcher, config);

        Assert.Equal("This shortcut is used for Snip Screenshot.", why);
        Assert.Throws<FeatureException>(() => HotkeySettings.Set("Alt+Shift+S", HotkeySettings.Launcher, config));
        Assert.Equal(Hotkeys.LinuxDefault, config.General.Hotkey);
    }

    [Fact]
    public void SnipHotkeysCanBeClearedButTheLauncherCannot()
    {
        var config = new AppConfig();

        HotkeySettings.Set(string.Empty, "shot_hotkey", config);
        HotkeySettings.Set("Ctrl+Alt+J", HotkeySettings.Launcher, config);

        Assert.Equal(string.Empty, config.Features["snip"]["shot_hotkey"]);
        Assert.Equal("Ctrl+Alt+J", config.General.Hotkey);
        Assert.Throws<FeatureException>(() => HotkeySettings.Set(string.Empty, HotkeySettings.Launcher, config));
        Assert.Equal("Ctrl+Alt+Space", HotkeySettings.Display("ctrl+alt+space"));
        Assert.Equal("Ctrl+Shift+K", HotkeySettings.Combo(new KeyInput("K", Ctrl: true, Shift: true)));
        Assert.Null(HotkeySettings.Combo(new KeyInput("Esc")));
    }

    [Fact]
    public void SaveStaysOffUntilTheBoxIsTickedAndAKeyTyped()
    {
        Assert.False(KeyDialog.CanSave("sk-1", acknowledged: false, busy: false));
        Assert.False(KeyDialog.CanSave("   ", acknowledged: true, busy: false));
        Assert.False(KeyDialog.CanSave("sk-1", acknowledged: true, busy: true));
        Assert.True(KeyDialog.CanSave("sk-1", acknowledged: true, busy: false));
        Assert.Contains("your keyring", KeyDialog.Warning("api.openai.com"), StringComparison.Ordinal);
        Assert.DoesNotContain("Credential Manager", KeyDialog.Warning("api.openai.com"), StringComparison.Ordinal);
    }

    [Fact]
    public void AKeyIsSavedOnlyWithTheBoxTickedForItsBoundHost()
    {
        var config = new AppConfig();
        var vault = new FakeVault();
        using var value = new SecretString("sk-test");
        var good = Name("provider.openai@api.openai.com");
        var wrong = Name("provider.openai@evil.test");

        Assert.Throws<FeatureException>(() => SecretSettings.Save(value, good, acknowledged: false, config, vault));
        Assert.Throws<FeatureException>(() => SecretSettings.Save(value, wrong, acknowledged: true, config, vault));
        Assert.Empty(vault.Saved);

        SecretSettings.Save(value, good, acknowledged: true, config, vault);
        Assert.Equal([good.Full], vault.Saved);

        vault.Result = SecretSaveResult.NoKeyring;
        var error = Assert.Throws<FeatureException>(() => SecretSettings.Save(value, good, acknowledged: true, config, vault));
        Assert.Equal(KeyringText.NoKeyring, error.Message);
    }

    [Fact]
    public void ChangingAProvidersHostMovesTheBindingAndDropsTheOldKey()
    {
        var config = new AppConfig();

        var doomed = ProviderSettings.Apply(new ProviderPatch(BaseUrl: "https://proxy.example.com/v1"), "openai", config);

        Assert.Equal("provider.openai@api.openai.com", doomed?.Full);
        Assert.Equal("proxy.example.com", config.Providers.Entries["openai"].KeyHost);
        Assert.Null(ProviderSettings.Apply(new ProviderPatch(BaseUrl: "https://proxy.example.com/v2"), "openai", config));
    }

    [Fact]
    public void AProviderUrlMustBeHttpsUnlessLocal()
    {
        var config = new AppConfig();

        Assert.Throws<FeatureException>(() => ProviderSettings.Apply(new ProviderPatch(BaseUrl: "http://remote.example.com"), "openai", config));
        Assert.Throws<FeatureException>(() => ProviderSettings.Apply(new ProviderPatch(Effort: "turbo"), "openai", config));
        Assert.Null(ProviderSettings.Apply(new ProviderPatch(BaseUrl: "http://localhost:9999/v1", Model: " m ", Effort: "think"), "ollama", config));
        Assert.Equal("m", config.Providers.Entries["ollama"].Model);
        Assert.Equal("think", config.Providers.Entries["ollama"].Effort);
    }

    [Fact]
    public void YourOwnProvidersCanBeAddedAndRemovedButPresetsCannot()
    {
        var config = new AppConfig();

        ProviderSettings.Add("mine", config);
        ProviderSettings.Apply(new ProviderPatch(BaseUrl: "https://llm.example.com/v1"), "mine", config);
        var rows = ProviderSettings.Rows(config, new FakeVault());

        Assert.Contains(rows, row => row.Id == "mine" && row.Removable && row.Host == "llm.example.com");
        Assert.Throws<FeatureException>(() => ProviderSettings.Add("mine", config));
        Assert.Throws<FeatureException>(() => ProviderSettings.Add("Bad Name", config));
        Assert.Throws<FeatureException>(() => ProviderSettings.Remove("openai", config));
        Assert.Equal("provider.mine@llm.example.com", ProviderSettings.Remove("mine", config)?.Full);
        Assert.DoesNotContain("mine", config.Providers.Order);
    }

    [Fact]
    public void ProvidersMoveOnlyWithinTheirGroup()
    {
        var config = new AppConfig();

        ProviderSettings.Move("lmstudio", -1, config);
        ProviderSettings.Move("llamacpp", 1, config);
        ProviderSettings.Move("omniroute", -1, config);

        Assert.Equal(["lmstudio", "ollama", "llamacpp", "omniroute"], config.Providers.Order.Take(4));
    }

    [Fact]
    public void EnginesFollowTheWindowsRules()
    {
        var config = new AppConfig();
        var vault = new FakeVault();

        Assert.Throws<FeatureException>(() => EngineSettings.Apply(new EnginePatch(Enabled: true), "jev", config, vault));
        Assert.Throws<FeatureException>(() => EngineSettings.Apply(new EnginePatch(Enabled: true), "custom", config, vault));
        Assert.Throws<FeatureException>(() => EngineSettings.Apply(new EnginePatch(Candidates: 9), "laya", config, vault));
        Assert.Throws<FeatureException>(() => EngineSettings.Apply(new EnginePatch(BaseUrl: "https://x.test"), "llm", config, vault));

        var doomed = EngineSettings.Apply(new EnginePatch(BaseUrl: "https://jev.example.com"), "jev", config, vault);

        Assert.Equal("engine.jev@api.typesafe.ai", doomed?.Full);
        Assert.Equal("jev.example.com", config.Decision.Engines["jev"].KeyHost);
        Assert.Equal((3u, 0.5), EngineSettings.Limits(" 3 ", "0.5"));
        Assert.Throws<FeatureException>(() => EngineSettings.Limits("x", "0.5"));
    }

    [Fact]
    public void EngineRowsShowOnlyWhatTheSwitchCannotSay()
    {
        var rows = EngineSettings.Rows(new AppConfig(), new FakeVault());

        Assert.Equal([null, null, null, "No key", null], rows.Select(row => row.Status));
        Assert.All(rows, row => Assert.NotNull(row.Summary));
    }

    [Fact]
    public void WebhooksAndCaptureFieldsAreChecked()
    {
        var config = new AppConfig();

        IntegrationSettings.AddWebhook("ops", "hooks.example.com", config);

        Assert.Throws<FeatureException>(() => IntegrationSettings.AddWebhook("ops", "hooks.example.com", config));
        Assert.Throws<FeatureException>(() => IntegrationSettings.AddWebhook("Bad!", "hooks.example.com", config));
        Assert.Throws<FeatureException>(() => IntegrationSettings.AddWebhook("two", "https://hooks.example.com", config));
        Assert.Equal("hooks.example.com", SecretSettings.BoundHost(config, Name("integration.webhook.ops@hooks.example.com")));
        Assert.Throws<FeatureException>(() => IntegrationSettings.Set(IntegrationField.ObsidianVault, "/nope", config, _ => false));
        Assert.Throws<FeatureException>(() => IntegrationSettings.Set(IntegrationField.ObsidianDailyFolder, "../x", config, _ => true));
        Assert.Throws<FeatureException>(() => IntegrationSettings.Set(IntegrationField.NotionDatabase, "abc", config, _ => true));
        IntegrationSettings.Set(IntegrationField.NotionDatabase, "0123456789abcdef0123456789ABCDEF", config, _ => true);
        Assert.Equal("integration.webhook.ops@hooks.example.com", IntegrationSettings.RemoveWebhook("ops", config)?.Full);
        Assert.Empty(config.Integrations.Webhooks);
    }

    [Fact]
    public void AppearanceSlotsTakeOnlyThemesOfTheirKind()
    {
        var themes = Registry.Builtin(out var error) ?? throw new InvalidOperationException("themes did not load: " + error);
        var config = new AppConfig();

        Assert.Throws<FeatureException>(() => GeneralSettings.SetAppearance(new AppConfig(), themes, darkTheme: Brand.DefaultThemeLightId));
        GeneralSettings.SetAppearance(config, themes, scheme: "light");

        Assert.Equal(Brand.DefaultThemeLightId, GeneralSettings.ActiveTheme(config.Appearance, systemDark: true, themes).Seed.Id);
        Assert.All(GeneralSettings.ThemesFor(dark: true, themes), theme => Assert.True(theme.Resolved.Dark));
    }

    [Theory]
    [InlineData("https://flicksearch.app/docs", true)]
    [InlineData("http://example.com", true)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("mailto:support@flicksearch.app", false)]
    [InlineData("not a url", false)]
    public void AboutOpensOnlyWebLinks(string url, bool openable) => Assert.Equal(openable, AboutInfo.IsOpenable(url));

    [Fact]
    public void AboutLinksAreBuiltFromTheBrand()
    {
        Assert.All(AboutInfo.Links, link => Assert.True(AboutInfo.IsOpenable(link.Url)));
        Assert.Contains(AboutInfo.Links, link => link.Url == Brand.SiteUrl + "/docs");
        Assert.Equal(Brand.SupportEmail, AboutInfo.Support);
    }

    [Theory]
    [InlineData("providers", "Providers")]
    [InlineData("#ai-providers", "Providers")]
    [InlineData("features", "Prefixes")]
    [InlineData("integrations", "Integrations")]
    [InlineData("nope", "Snip")]
    [InlineData(null, "Snip")]
    public void SectionsResolveToPages(string? section, string page) =>
        Assert.Equal(Enum.Parse<SettingsPage>(page), SettingsPages.Resolve(section, SettingsPage.Snip));

    [Fact]
    public void PagesStepAndWrap()
    {
        Assert.Equal(SettingsPage.General, SettingsPage.About.Step(1));
        Assert.Equal(SettingsPage.About, SettingsPage.General.Step(-1));
    }

    [Fact]
    public void ThePrefixesPageListsEveryFeatureOnce()
    {
        static FeatureView View(string id) => new(id, id, "v0", "s", true, FeatureState.Running, null, SettingsSchema.Empty, new TomlTable());
        FeatureView[] views = [View("apps"), View("files"), View("snip"), View("math"), View("explain"), View("frecency"), View("odd")];

        var layout = PrefixGroups.Layout(views);

        Assert.Equal(["find", "calc", "query", "everywhere", "other"], layout.Select(g => g.Group.Id));
        Assert.Equal(["odd"], layout[^1].Features.Select(f => f.Id));
        Assert.DoesNotContain(layout.SelectMany(g => g.Features), f => f.Id is "files" or "snip");
    }

    [Fact]
    public async Task RestartRunsStartAgainOnlyWhenRunning()
    {
        var feature = new Counting();
        using var registry = new FeatureRegistry();
        await registry.Register(feature);
        var ctx = new FeatureCtx(new ConfigBox(new AppConfig()), null, new NullSink(), new TaskScope());
        await registry.ApplyConfig(ctx.Config.Current, ctx);

        await registry.Restart("counting", ctx);
        await registry.SetEnabled("counting", false, ctx);
        await registry.Restart("counting", ctx);

        Assert.Equal(2, feature.Starts);
    }

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    private sealed class Counting : IFeature
    {
        public string Id => "counting";

        public string Title => "Counting";

        public string VersionTag => "v0";

        public string Summary => "s";

        public bool DefaultEnabled => true;

        public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command];

        public SettingsSchema SettingsSchema => SettingsSchema.Empty;

        public int Starts { get; private set; }

        public void Start(FeatureCtx ctx) => Starts++;

        public void Stop()
        {
        }

        public IReadOnlyList<Item> Query(Input input) => [];

        public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken) => Task.FromResult<Outcome>(new Outcome.Done());
    }
}
