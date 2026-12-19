using Flick.Toml;
using Tomlyn;
using Tomlyn.Model;

namespace Flick;

/// <summary>
/// The whole <c>config.toml</c>: the same keys and defaults as the Windows app (<c>crates/launcher-core/src/config.rs</c>), so one file
/// means the same on every platform. Keys and tables this version does not know are kept and written back, which Windows does not do
/// (it ignores them), so a config shared with a newer or other-platform build loses nothing. No secret is ever stored here.
/// </summary>
internal sealed class AppConfig
{
    /// <summary>The current config schema version.</summary>
    public const uint CurrentSchemaVersion = 1;

    private TomlTable raw = new();

    /// <summary>Schema version of this file.</summary>
    public uint SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary><c>[general]</c>.</summary>
    public GeneralConfig General { get; set; } = new();

    /// <summary><c>[appearance]</c>: colour scheme and the two theme slots.</summary>
    public AppearanceConfig Appearance { get; set; } = new();

    /// <summary><c>[window]</c>.</summary>
    public WindowConfig Window { get; set; } = new();

    /// <summary><c>[modes]</c>: per-mode settings.</summary>
    public ModesConfig Modes { get; set; } = new();

    /// <summary><c>[providers]</c>: model providers, all disabled by default.</summary>
    public ProvidersConfig Providers { get; set; } = ProvidersConfig.Defaults();

    /// <summary><c>[decision]</c>: decision engines, all disabled by default.</summary>
    public DecisionConfig Decision { get; set; } = new();

    /// <summary>Feature options keyed by feature id; each table has <c>enabled</c> plus options. Absent from a file means <see cref="DefaultFeatures"/>.</summary>
    public SortedDictionary<string, TomlTable> Features { get; set; } = DefaultFeatures();

    /// <summary><c>[integrations]</c>.</summary>
    public IntegrationsConfig Integrations { get; set; } = new();

    /// <summary><c>[apps]</c>: installed-app search.</summary>
    public AppsConfig Apps { get; set; } = new();

    /// <summary><c>[home]</c>: pinned items.</summary>
    public HomeConfig Home { get; set; } = new();

    /// <summary><c>[models]</c>: explicit model picks per role; the table is left out while empty.</summary>
    public ModelPicks Models { get; set; } = new();

    /// <summary><c>[keys]</c>: Ask key overrides (<c>model</c>, <c>effort</c>, <c>tabPrev</c> to a chord); absent means the default.</summary>
    public SortedDictionary<string, string> Keys { get; set; } = new(StringComparer.Ordinal);

    /// <summary><c>[prefixes]</c>: mode id to the symbol that replaces its default (<see cref="PrefixRules"/>); only changes are stored.</summary>
    public SortedDictionary<string, string> Prefixes { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The config in <paramref name="text"/>, with the load-time cleanup of the Windows app: invalid skip entries and pins dropped, the
    /// <c>custom</c> engine added to an old decision order, and the legacy <c>theme</c> keys moved to the scheme and theme slots.
    /// Throws <see cref="InvalidDataException"/> when the text is not valid TOML or a known key has the wrong type; the message names the
    /// key and never its value.
    /// </summary>
    public static AppConfig Parse(string text)
    {
        // An empty file is a valid, empty config.
        var table = new TomlTable();
        if (text.Trim().Length > 0)
        {
            if (!TomlSerializer.TryDeserialize<TomlTable>(text, out var parsed) || parsed is null)
            {
                throw new InvalidDataException("config is not valid TOML");
            }

            table = parsed;
        }

        var reader = new TomlReader(table, string.Empty);
        var config = new AppConfig
        {
            raw = table,
            SchemaVersion = reader.UInt32("schema_version", CurrentSchemaVersion),
            General = GeneralConfig.From(reader.Sub("general")),
            Appearance = AppearanceConfig.From(reader.Sub("appearance")),
            Window = WindowConfig.From(reader.Sub("window")),
            Modes = ModesConfig.From(reader.Sub("modes")),
            Integrations = IntegrationsConfig.From(reader.Sub("integrations")),
            Apps = AppsConfig.From(reader.Sub("apps")),
            Home = HomeConfig.From(reader.Sub("home")),
            Models = ModelPicks.From(reader.Sub("models")),
        };
        if (reader.Has("providers"))
        {
            config.Providers = ProvidersConfig.From(reader.Sub("providers"));
        }

        if (reader.Has("decision"))
        {
            config.Decision = DecisionConfig.From(reader.Sub("decision"));
        }

        if (reader.Has("features"))
        {
            var features = reader.Sub("features");
            config.Features = new SortedDictionary<string, TomlTable>(StringComparer.Ordinal);
            foreach (var id in features.KeysExcept())
            {
                config.Features[id] = features.Sub(id).Source;
            }
        }

        var keys = reader.Sub("keys");
        foreach (var id in keys.KeysExcept())
        {
            config.Keys[id] = keys.String(id, string.Empty);
        }

        var prefixes = reader.Sub("prefixes");
        config.Prefixes = PrefixRules.Sanitize(prefixes.KeysExcept().ToDictionary(id => id, id => prefixes.String(id, string.Empty)));

        config.Home.Pins = HomeConfig.Sanitize(config.Home.Pins);
        if (!config.Decision.Order.Contains("custom"))
        {
            config.Decision.Order.Add("custom");
        }

        // Old configs kept the colour scheme in `[general] theme`.
        var legacy = config.General.LegacyTheme;
        config.General.LegacyTheme = null;
        if (legacy is not null && AppearanceConfig.Schemes.Contains(legacy) && config.Appearance.Scheme == "system")
        {
            config.Appearance.Scheme = legacy;
        }

        config.Appearance.MigrateLegacy();
        return config;
    }

    /// <summary>
    /// The config as TOML text: every known key at its current value (optional keys left out when unset or empty, the legacy
    /// <c>theme</c> keys never written), and every key or table this version does not know as it was read.
    /// </summary>
    public string ToToml()
    {
        raw["schema_version"] = (long)SchemaVersion;
        raw["general"] = General.ToTable();
        raw["appearance"] = Appearance.ToTable();
        raw["window"] = Window.ToTable();
        raw["modes"] = Modes.ToTable();
        raw["providers"] = Providers.ToTable();
        raw["decision"] = Decision.ToTable();
        // Only the feature tables are rebuilt; any other key under [features] is kept as read.
        var features = raw.TryGetValue("features", out var existing) && existing is TomlTable kept ? kept : new TomlTable();
        foreach (var stale in features.Where(p => p.Value is TomlTable && !Features.ContainsKey(p.Key)).Select(p => p.Key).ToList())
        {
            features.Remove(stale);
        }

        foreach (var (id, options) in Features)
        {
            features[id] = options;
        }

        raw["features"] = features;
        raw["integrations"] = Integrations.ToTable();
        raw["apps"] = Apps.ToTable();
        raw["home"] = Home.ToTable();
        Attach("models", Models.ToTable());
        Attach("keys", KeysTable());
        Attach("prefixes", PrefixTable());
        return TomlSerializer.Serialize(raw);
    }

    /// <summary>The explicit pick (<c>provider/model</c>) of a role, or null. Ask's pick is the Ctrl+T choice in <c>modes.query.thinking_mode</c>.</summary>
    public string? Pick(ModelRole role) => role switch
    {
        ModelRole.Ask => Modes.Query.ThinkingMode,
        ModelRole.Translate => Models.Translate,
        ModelRole.SnipText => Models.SnipText,
        ModelRole.SnipImage => Models.SnipImage,
        _ => Models.SnipVideo,
    };

    /// <summary>Sets or, with null, clears the explicit pick of a role.</summary>
    public void SetPick(ModelRole role, string? id)
    {
        switch (role)
        {
            case ModelRole.Ask:
                Modes.Query.ThinkingMode = id;
                break;
            case ModelRole.Translate:
                Models.Translate = id;
                break;
            case ModelRole.SnipText:
                Models.SnipText = id;
                break;
            case ModelRole.SnipImage:
                Models.SnipImage = id;
                break;
            default:
                Models.SnipVideo = id;
                break;
        }
    }

    // A table is written only while it holds something, so an app that never uses it leaves no empty table behind.
    private void Attach(string key, TomlTable table)
    {
        if (table.Count == 0)
        {
            raw.Remove(key);
        }
        else
        {
            raw[key] = table;
        }
    }

    private TomlTable PrefixTable()
    {
        var table = new TomlTable();
        foreach (var (id, prefix) in Prefixes)
        {
            table[id] = prefix;
        }

        return table;
    }

    // The [keys] table as read, with its string entries replaced by Keys.
    private TomlTable KeysTable()
    {
        var table = raw.TryGetValue("keys", out var held) && held is TomlTable kept ? kept : new TomlTable();
        foreach (var stale in table.Where(p => p.Value is string).Select(p => p.Key).ToList())
        {
            table.Remove(stale);
        }

        foreach (var (id, chord) in Keys)
        {
            table[id] = chord;
        }

        return table;
    }

    /// <summary>The feature tables a fresh config starts with.</summary>
    public static SortedDictionary<string, TomlTable> DefaultFeatures()
    {
        TomlTable Options(params (string Key, object Value)[] pairs)
        {
            var table = new TomlTable { ["enabled"] = true };
            foreach (var (key, value) in pairs)
            {
                table[key] = value;
            }

            return table;
        }

        TomlTable Shortcut(string keyword, string name, string url) =>
            new() { ["keyword"] = keyword, ["name"] = name, ["url"] = url };

        var shortcuts = new TomlTableArray
        {
            Shortcut("g", "Google", "https://www.google.com/search?q={q}"),
            Shortcut("amz", "Amazon.in", "https://www.amazon.in/s?k={q}"),
            Shortcut("yt", "YouTube", "https://www.youtube.com/results?search_query={q}"),
            Shortcut("gh", "GitHub", "https://github.com/search?q={q}"),
            Shortcut("maps", "Maps", "https://www.google.com/maps/search/{q}"),
            Shortcut("wiki", "Wikipedia", "https://en.wikipedia.org/w/index.php?search={q}"),
        };
        return new SortedDictionary<string, TomlTable>(StringComparer.Ordinal)
        {
            ["frecency"] = Options(("half_life_days", 7L), ("learn_prefixes", true)),
            ["math"] = Options(("currency_refresh", true)),
            ["syscmd"] = Options(("confirm_window_ms", 3000L)),
            ["web"] = Options(("shortcuts", shortcuts)),
            ["nlfind"] = Options(),
            ["ports"] = Options(),
            ["media"] = Options(),
            ["explain"] = Options(("max_chars", 8000L)),
            ["capture"] = Options(("default_target", string.Empty)),
        };
    }
}
