using Flick.Toml;
using Tomlyn;
using Tomlyn.Model;

namespace Flick;

public class ConfigTests
{
    private static List<string> Flat(string toml) => TomlFlat.List(TomlSerializer.Deserialize<TomlTable>(toml)!);

    private static AppConfig RoundTrip(AppConfig config) => AppConfig.Parse(config.ToToml());

    [Fact]
    public void DefaultsCarryTheWindowsValuesExceptTheHotkey()
    {
        var config = new AppConfig();

        Assert.Equal(1u, config.SchemaVersion);
        Assert.Equal("Ctrl+Alt+Space", config.General.Hotkey);
        Assert.Equal("Alt+Shift+Space", config.General.ExplainHotkey);
        Assert.True(config.General.CheckUpdates);
        Assert.False(config.General.FirstRunDone);
        Assert.Equal("system", config.Appearance.Scheme);
        Assert.Equal("flick-default", config.Appearance.DarkId);
        Assert.Equal("flick-default-light", config.Appearance.LightId);
        Assert.Equal(5u, config.Window.MaxResults);
        Assert.Equal(["Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music"], config.Modes.Find.Roots);
        Assert.True(config.Modes.Find.IncludeDrives);
        Assert.Equal("auto", config.Modes.Query.Effort);
        Assert.Equal(1024u, config.Modes.Query.MaxTokens);
        Assert.Equal(["ollama", "lmstudio", "llamacpp", "omniroute", "openrouter", "anthropic", "openai", "custom"], config.Providers.Order);
        Assert.Equal("http://localhost:11434/v1", config.Providers.Entries["ollama"].BaseUrl);
        Assert.Equal("claude-haiku-5-5", config.Providers.Entries["anthropic"].Model);
        Assert.Equal("api.anthropic.com", config.Providers.Entries["anthropic"].KeyHost);
        Assert.Equal(string.Empty, config.Providers.Entries["custom"].KeyHost);
        Assert.Equal(["laya", "kev", "llm", "jev", "custom"], config.Decision.Order);
        Assert.Equal(8u, config.Decision.Candidates);
        Assert.Equal(0.6, config.Decision.Threshold);
        Assert.Equal(4000L, config.Decision.Engines["jev"].TimeoutMs);
        Assert.Equal(43919, config.Integrations.Spotify.RedirectPort);
        Assert.Equal("YYYY-MM-DD", config.Integrations.Obsidian.DailyNoteFormat);
        Assert.True(config.Apps.ScanPrograms);
        Assert.Equal(SkipRules.Defaults, config.Apps.Skip);
        Assert.Empty(config.Home.Pins);
        Assert.Equal(
            ["capture", "explain", "frecency", "math", "media", "nlfind", "ports", "syscmd", "web"],
            config.Features.Keys);
    }

    [Fact]
    public void DefaultFeaturesCarryTheirOptions()
    {
        var features = AppConfig.DefaultFeatures();

        Assert.Equal(7L, (long)features["frecency"]["half_life_days"]!);
        Assert.True((bool)features["frecency"]["learn_prefixes"]!);
        Assert.Equal(3000L, (long)features["syscmd"]["confirm_window_ms"]!);
        Assert.Equal(8000L, (long)features["explain"]["max_chars"]!);
        Assert.Equal(string.Empty, (string)features["capture"]["default_target"]!);
        Assert.True(features.Values.All(t => (bool)t["enabled"]!));
        Assert.Equal(6, ((TomlTableArray)features["web"]["shortcuts"]!).Count);
    }

    [Fact]
    public void NothingIsEnabledAndNoSecretIsStored()
    {
        var config = new AppConfig();

        Assert.All(config.Providers.Entries.Values, p => Assert.False(p.Enabled));
        Assert.All(config.Decision.Engines.Values, e => Assert.False(e.Enabled));
        foreach (var line in config.ToToml().Split('\n'))
        {
            // Line-anchored: "hotkey =" legitimately ends in "key =".
            foreach (var bad in new[] { "key =", "token =", "secret =" })
            {
                Assert.False(line.TrimStart().StartsWith(bad, StringComparison.Ordinal), line);
            }
        }
    }

    [Fact]
    public void AnEmptyFileIsTheDefaults() =>
        Assert.Equal(Flat(new AppConfig().ToToml()), Flat(AppConfig.Parse(string.Empty).ToToml()));

    [Fact]
    public void DefaultsSurviveAWriteAndRead() =>
        Assert.Equal(Flat(new AppConfig().ToToml()), Flat(RoundTrip(new AppConfig()).ToToml()));

    [Fact]
    public void ChangedValuesSurviveAWriteAndRead()
    {
        var config = new AppConfig();
        config.General.Hotkey = "Ctrl+Shift+K";
        config.General.FirstRunDone = true;
        config.Appearance.Scheme = "dark";
        config.Appearance.DarkTheme = "midnight";
        config.Window.MaxResults = 9;
        config.Modes.Find.Roots = ["Documents"];
        config.Modes.Find.ExtraRoots = ["/srv/data"];
        config.Modes.Query.ThinkingMode = "ollama/x";
        config.Providers.Entries["ollama"].Models = ["y", "z"];
        config.Providers.Entries["ollama"].Efforts["y"] = ["low", "max"];
        config.Providers.Entries["ollama"].Effort = "high";
        config.Decision.Threshold = 0.75;
        config.Decision.Engines["laya"].Enabled = true;
        config.Integrations.Webhooks.Add(new WebhookConfig { Name = "a", Enabled = true, Host = "example.com" });
        config.Integrations.MarkdownFile = "/home/me/notes.md";
        config.Apps.Skip = ["a"];
        config.Home.Pins = ["app:a", "file:/b"];
        config.Features["frecency"]["half_life_days"] = 14L;

        var back = RoundTrip(config);

        Assert.Equal(Flat(config.ToToml()), Flat(back.ToToml()));
        Assert.Equal("Ctrl+Shift+K", back.General.Hotkey);
        Assert.Equal("midnight", back.Appearance.DarkTheme);
        Assert.Equal(["y", "z"], back.Providers.Entries["ollama"].Models);
        Assert.Equal(["low", "max"], back.Providers.Entries["ollama"].Efforts["y"]);
        Assert.Equal("ollama/x", back.Modes.Query.ThinkingMode);
        Assert.True(back.Decision.Engines["laya"].Enabled);
        Assert.Equal("example.com", Assert.Single(back.Integrations.Webhooks).Host);
        Assert.Equal(["app:a", "file:/b"], back.Home.Pins);
        Assert.Equal(14L, (long)back.Features["frecency"]["half_life_days"]!);
    }

    [Fact]
    public void OptionalKeysAreLeftOutWhenUnsetOrEmpty()
    {
        var text = new AppConfig().ToToml();

        Assert.DoesNotContain("models", text, StringComparison.Ordinal);
        Assert.DoesNotContain("efforts", text, StringComparison.Ordinal);
        Assert.DoesNotContain("thinking_mode", text, StringComparison.Ordinal);
        Assert.DoesNotContain("dark_theme", text, StringComparison.Ordinal);
    }

    [Fact]
    public void KeysAndTablesThisVersionDoesNotKnowAreKept()
    {
        var config = AppConfig.Parse("""
            future_top = "x"
            [general]
            first_run_done = true
            new_general_key = 3
            [future_table]
            a = 1
            [providers]
            order = ["ollama"]
            [providers.ollama]
            enabled = true
            extra = "kept"
            [features.projects]
            roots = ['D:\dev']
            [[integrations.webhooks]]
            name = "a"
            unknown = 1
            """);

        var back = Flat(RoundTrip(config).ToToml());

        Assert.Contains("future_top = \"x\"", back);
        Assert.Contains("general.new_general_key = 3", back);
        Assert.Contains("future_table.a = 1", back);
        Assert.Contains("providers.ollama.extra = \"kept\"", back);
        Assert.Contains("features.projects.roots = [\"D:\\\\dev\"]", back);
        Assert.Contains("integrations.webhooks[0].unknown = 1", back);
        Assert.Contains("general.first_run_done = true", back);
    }

    [Fact]
    public void AFileWithFeaturesReplacesTheBuiltInTables()
    {
        var config = AppConfig.Parse("[features.projects]\nroots = ['D:\\dev']\n");

        Assert.Equal(["projects"], config.Features.Keys);
    }

    [Fact]
    public void AFileWithoutFeaturesGetsTheBuiltInOnes() =>
        Assert.Contains("frecency", AppConfig.Parse("[general]\nfirst_run_done = true\n").Features.Keys);

    [Fact]
    public void AFileWithProvidersReplacesTheBuiltInTables()
    {
        var config = AppConfig.Parse("[providers]\norder = [\"mine\"]\n[providers.mine]\nenabled = true\nbase_url = \"https://x.example/v1\"\n");

        Assert.Equal(["mine"], config.Providers.Entries.Keys);
        Assert.Equal("openai", config.Providers.Entries["mine"].Wire);
        Assert.Equal("https://x.example/v1", config.Providers.Entries["mine"].BaseUrl);
        Assert.Equal(["mine"], config.Providers.Order);
    }

    [Theory]
    [InlineData("[providers.mine]\nenabled = true\n", "providers.order")]
    [InlineData("[providers]\norder = []\nstray = 1\n", "providers.stray")]
    [InlineData("[decision]\norder = []\ncandidates = 3\n", "decision.threshold")]
    [InlineData("[features]\nnote = \"x\"\n", "features.note")]
    public void FlattenedSectionsNeedTheirFieldsAndTablesOnly(string toml, string key) =>
        Assert.Contains(key, Assert.Throws<InvalidDataException>(() => AppConfig.Parse(toml)).Message, StringComparison.Ordinal);

    [Fact]
    public void TheGeneralThemeIsMovedToTheSchemeAndNotWrittenBack()
    {
        var config = AppConfig.Parse("[general]\ntheme = \"light\"\n");

        Assert.Equal("light", config.Appearance.Scheme);
        Assert.Null(config.Appearance.DarkTheme);
        Assert.Equal("Ctrl+Alt+Space", config.General.Hotkey);
        Assert.DoesNotContain("theme = ", config.ToToml().Replace("dark_theme", string.Empty, StringComparison.Ordinal).Replace("light_theme", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void ALegacyAppearanceThemeFillsASlotAndNeverComesBack()
    {
        var config = AppConfig.Parse("[appearance]\ntheme = \"midnight\"\nglass = 62\n");

        Assert.Equal("midnight", config.Appearance.DarkTheme);
        Assert.Equal("dark", config.Appearance.Scheme);
        Assert.Null(config.Appearance.LegacyTheme);
        var text = config.ToToml();
        Assert.Contains("glass = 62", text, StringComparison.Ordinal);
        Assert.DoesNotContain("theme = \"midnight\"\n", text.Replace("dark_theme", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("frost", "light", true)]
    [InlineData("midnight", "dark", false)]
    [InlineData("aurora", "dark", false)]
    [InlineData("ember", "dark", false)]
    [InlineData("glass", "system", false)]
    [InlineData("solid", "system", false)]
    public void MigrateLegacyMapsTheOldThemes(string legacy, string scheme, bool light)
    {
        var appearance = new AppearanceConfig { LegacyTheme = legacy };

        appearance.MigrateLegacy();

        Assert.Equal(scheme, appearance.Scheme);
        Assert.Null(appearance.LegacyTheme);
        if (scheme != "system")
        {
            Assert.Equal(legacy, light ? appearance.LightTheme : appearance.DarkTheme);
        }
        else
        {
            Assert.Null(appearance.DarkTheme);
            Assert.Null(appearance.LightTheme);
        }
    }

    [Fact]
    public void MigrateLegacyChangesNothingWhileASlotIsSet()
    {
        var appearance = new AppearanceConfig { LegacyTheme = "frost", DarkTheme = "x" };

        appearance.MigrateLegacy();

        Assert.Null(appearance.LightTheme);
        Assert.Equal("system", appearance.Scheme);
        Assert.Null(appearance.LegacyTheme);
    }

    [Fact]
    public void AnOldDecisionOrderGainsTheCustomEngine()
    {
        var config = AppConfig.Parse("[decision]\norder = [\"laya\", \"kev\", \"llm\", \"jev\"]\ncandidates = 5\nthreshold = 0.7\n");

        Assert.Equal("custom", config.Decision.Order[^1]);
        Assert.Equal(5u, config.Decision.Candidates);
        Assert.Equal(0.7, config.Decision.Threshold);
        Assert.False(new AppConfig().Decision.Engines["custom"].Enabled);
    }

    [Fact]
    public void AnIntegerWillDoWhereAFloatIsExpected() =>
        Assert.Equal(1.0, AppConfig.Parse("[decision]\norder = []\ncandidates = 3\nthreshold = 1\n").Decision.Threshold);

    [Fact]
    public void OldFilesFillTheNewFieldsWithDefaults()
    {
        Assert.False(AppConfig.Parse("[general]\nfirst_run_done = true\n").General.TutorialDone);
        Assert.True(AppConfig.Parse("[modes.find]\nenabled = true\nroots = [\"Desktop\"]\n").Modes.Find.IncludeDrives);
        Assert.False(AppConfig.Parse("[modes.find]\ninclude_drives = false\n").Modes.Find.IncludeDrives);
        Assert.True(AppConfig.Parse("[general]\ntheme = \"light\"\n").Apps.ScanPrograms);
        Assert.False(AppConfig.Parse("[apps]\nscan_programs = false\n").Apps.ScanPrograms);
        Assert.Empty(AppConfig.Parse("[home]\n").Home.Pins);
        var webhook = Assert.Single(AppConfig.Parse("[integrations]\n[[integrations.webhooks]]\nname = \"a\"\nenabled = true\n").Integrations.Webhooks);
        Assert.Equal(string.Empty, webhook.Host);
        Assert.Equal(7u, AppConfig.Parse("[window]\nwidth_px = 700\ntop_percent = 28\nmax_results = 7\n").Window.MaxResults);
    }

    [Fact]
    public void ASkipListAbsentMeansTheDefaultsAndEmptyMeansNothing()
    {
        Assert.Equal(SkipRules.Defaults, AppConfig.Parse("[apps]\nscan_programs = true\n").Apps.Skip);
        Assert.Empty(AppConfig.Parse("[apps]\nskip = []\n").Apps.Skip);
    }

    [Fact]
    public void LoadDropsInvalidSkipEntriesAndPins()
    {
        var config = AppConfig.Parse("[apps]\nskip = [\"Good\", \"..\\\\x\", \"\", \"\\\\\\\\srv\\\\s\", \"good\", \"e:\"]\n[home]\npins = [\"bogus\", \"app:a\", \"app:a\"]\n");

        Assert.Equal(["Good", @"E:\"], config.Apps.Skip);
        Assert.Equal(["app:a"], config.Home.Pins);
    }

    [Fact]
    public void EffortsRoundTripAndAnOldEffortStillLoads()
    {
        var config = new AppConfig();
        config.Modes.Query.Effort = "think";
        config.Providers.Entries["ollama"].Efforts["m"] = ["low", "max"];

        var back = RoundTrip(config);

        Assert.Equal("think", back.Modes.Query.Effort);
        Assert.Equal(["low", "max"], back.Providers.Entries["ollama"].Efforts["m"]);
        Assert.Empty(RoundTrip(new AppConfig()).Providers.Entries["ollama"].Efforts);
    }

    [Theory]
    [InlineData("[window]\nmax_results = \"many\"\n", "window.max_results")]
    [InlineData("[window]\nmax_results = -1\n", "window.max_results")]
    [InlineData("[general]\nhotkey = 5\n", "general.hotkey")]
    [InlineData("[general]\nfirst_run_done = \"yes\"\n", "general.first_run_done")]
    [InlineData("[modes.find]\nroots = \"Desktop\"\n", "modes.find.roots")]
    [InlineData("[modes.find]\nroots = [1]\n", "modes.find.roots")]
    [InlineData("[integrations.spotify]\nredirect_port = 70000\n", "integrations.spotify.redirect_port")]
    [InlineData("[providers.x]\nmodels = [\"a\", 2]\n", "providers.x.models")]
    [InlineData("[integrations]\nwebhooks = [1]\n", "integrations.webhooks")]
    [InlineData("general = 5\n", "general")]
    public void AWrongTypeThrowsNamingTheKey(string toml, string key)
    {
        var error = Assert.Throws<InvalidDataException>(() => AppConfig.Parse(toml));

        Assert.Contains(key, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheErrorNeverEchoesTheValue()
    {
        var error = Assert.Throws<InvalidDataException>(() => AppConfig.Parse("[general]\nhotkey = 12345678\n"));

        Assert.DoesNotContain("12345678", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidTomlThrows() =>
        Assert.Throws<InvalidDataException>(() => AppConfig.Parse("schema_version = ["));

    [Fact]
    public void ThemeValidationNamesTheSlotAndIsSafe()
    {
        var appearance = new AppearanceConfig { Scheme = "dark", DarkTheme = "Bad Id!", LightTheme = "frost" };

        Assert.Equal("dark_theme: unknown theme add", appearance.ValidateThemes(_ => null));
        Assert.Equal("dark_theme: add is not a dark theme", appearance.ValidateThemes(_ => false));
        Assert.Equal("light_theme: frost is not a light theme", new AppearanceConfig { LightTheme = "frost" }.ValidateThemes(id => id == "frost" ? true : id == Brand.DefaultThemeId));
        Assert.Null(new AppearanceConfig().ValidateThemes(id => id == Brand.DefaultThemeId));
        Assert.Equal("scheme must be system, dark or light", new AppearanceConfig { Scheme = "sepia" }.ValidateThemes(_ => true));
    }

    [Fact]
    public void AWindowsConfigWithBackslashSkipPatternsRoundTrips()
    {
        var config = AppConfig.Parse("[apps]\nskip = ['target\\*\\deps', \"node_modules\"]\n");

        Assert.Equal([@"target\*\deps", "node_modules"], config.Apps.Skip);
        Assert.Equal([@"target\*\deps", "node_modules"], RoundTrip(config).Apps.Skip);
        Assert.Contains("apps.skip = [\"target\\\\*\\\\deps\", \"node_modules\"]", Flat(config.ToToml()));
    }
}
