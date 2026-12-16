using Flick.Toml;
using Tomlyn.Model;

namespace Flick;

/// <summary><c>[general]</c>.</summary>
internal sealed class GeneralConfig
{
    private TomlTable raw = new();

    /// <summary>Launcher hotkey. The Linux default is <see cref="Hotkeys.LinuxDefault"/>; Windows' is <c>Alt+Space</c>.</summary>
    public string Hotkey { get; set; } = Hotkeys.LinuxDefault;

    /// <summary>Explain hotkey.</summary>
    public string ExplainHotkey { get; set; } = "Alt+Shift+Space";

    /// <summary>The pre-appearance <c>theme</c> key: read once and moved to <c>appearance.scheme</c> on load, never written.</summary>
    public string? LegacyTheme { get; set; }

    /// <summary>Start at login.</summary>
    public bool LaunchAtStartup { get; set; }

    /// <summary>Whether the first-run flow finished.</summary>
    public bool FirstRunDone { get; set; }

    /// <summary>Whether the tutorial was finished or skipped.</summary>
    public bool TutorialDone { get; set; }

    /// <summary>Ask GitHub at most once a day whether a newer release exists.</summary>
    public bool CheckUpdates { get; set; } = true;

    /// <summary>Whether the one-time import of Snipslate's settings and keys has run.</summary>
    public bool SnipslateMigrated { get; set; }

    internal static GeneralConfig From(TomlReader reader)
    {
        var fallback = new GeneralConfig();
        return new GeneralConfig
        {
            raw = reader.Source,
            Hotkey = reader.String("hotkey", fallback.Hotkey),
            ExplainHotkey = reader.String("explain_hotkey", fallback.ExplainHotkey),
            LegacyTheme = reader.OptionalString("theme"),
            LaunchAtStartup = reader.Bool("launch_at_startup", fallback.LaunchAtStartup),
            FirstRunDone = reader.Bool("first_run_done", fallback.FirstRunDone),
            TutorialDone = reader.Bool("tutorial_done", fallback.TutorialDone),
            CheckUpdates = reader.Bool("check_updates", fallback.CheckUpdates),
            SnipslateMigrated = reader.Bool("snipslate_migrated", fallback.SnipslateMigrated),
        };
    }

    internal TomlTable ToTable()
    {
        raw["hotkey"] = Hotkey;
        raw["explain_hotkey"] = ExplainHotkey;
        raw.Remove("theme");
        raw["launch_at_startup"] = LaunchAtStartup;
        raw["first_run_done"] = FirstRunDone;
        raw["tutorial_done"] = TutorialDone;
        raw["check_updates"] = CheckUpdates;
        raw["snipslate_migrated"] = SnipslateMigrated;
        return raw;
    }
}

/// <summary><c>[appearance]</c>: the colour scheme and the two theme slots.</summary>
internal sealed class AppearanceConfig
{
    /// <summary>The colour schemes, in the order Settings lists them.</summary>
    public static IReadOnlyList<string> Schemes { get; } = ["system", "dark", "light"];

    private TomlTable raw = new();

    /// <summary>The pre-themes <c>theme</c> key: read once by <see cref="MigrateLegacy"/>, never written.</summary>
    public string? LegacyTheme { get; set; }

    /// <summary>One of <see cref="Schemes"/>.</summary>
    public string Scheme { get; set; } = "system";

    /// <summary>Theme id used in the dark scheme; null means the built-in dark default.</summary>
    public string? DarkTheme { get; set; }

    /// <summary>Theme id used in the light scheme; null means the built-in light default.</summary>
    public string? LightTheme { get; set; }

    /// <summary>The theme id for the dark scheme: the stored id or <see cref="Brand.DefaultThemeId"/>.</summary>
    public string DarkId => DarkTheme ?? Brand.DefaultThemeId;

    /// <summary>The theme id for the light scheme: the stored id or <see cref="Brand.DefaultThemeLightId"/>.</summary>
    public string LightId => LightTheme ?? Brand.DefaultThemeLightId;

    /// <summary>
    /// Maps the legacy <c>theme</c> value onto the two theme slots, once: the value is consumed, and nothing changes while a slot is
    /// already set. <c>frost</c> becomes the light theme, <c>midnight</c>, <c>aurora</c> and <c>ember</c> the dark theme; any other value
    /// (<c>glass</c>, <c>solid</c>) leaves the defaults. When the old theme forced a scheme and <see cref="Scheme"/> is <c>system</c>, the
    /// scheme becomes that one so the look is kept.
    /// </summary>
    public void MigrateLegacy()
    {
        var theme = LegacyTheme;
        LegacyTheme = null;
        if (theme is null || DarkTheme is not null || LightTheme is not null)
        {
            return;
        }

        bool dark;
        switch (theme)
        {
            case "frost":
                dark = false;
                break;
            case "midnight" or "aurora" or "ember":
                dark = true;
                break;
            default:
                return;
        }

        if (dark)
        {
            DarkTheme = theme;
        }
        else
        {
            LightTheme = theme;
        }

        if (Scheme == "system")
        {
            Scheme = dark ? "dark" : "light";
        }
    }

    /// <summary>
    /// Checks the scheme and both theme slots against <paramref name="lookup"/>, which returns whether a known id is a dark theme, or
    /// null for an unknown id. The dark slot must hold a dark theme, the light slot a light one. Returns the error, or null when valid.
    /// </summary>
    public string? ValidateThemes(Func<string, bool?> lookup)
    {
        if (!Schemes.Contains(Scheme))
        {
            return "scheme must be system, dark or light";
        }

        foreach (var (slot, id, wantDark) in new[] { ("dark_theme", DarkId, true), ("light_theme", LightId, false) })
        {
            var isDark = lookup(id);
            if (isDark is null)
            {
                return $"{slot}: unknown theme {SafeId(id)}";
            }

            if (isDark != wantDark)
            {
                return $"{slot}: {SafeId(id)} is not a {(wantDark ? "dark" : "light")} theme";
            }
        }

        return null;
    }

    internal static AppearanceConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        LegacyTheme = reader.OptionalString("theme"),
        Scheme = reader.String("scheme", "system"),
        DarkTheme = reader.OptionalString("dark_theme"),
        LightTheme = reader.OptionalString("light_theme"),
    };

    internal TomlTable ToTable()
    {
        raw.Remove("theme");
        raw["scheme"] = Scheme;
        raw.SetOrRemove("dark_theme", DarkTheme);
        raw.SetOrRemove("light_theme", LightTheme);
        return raw;
    }

    /// <summary>Keeps only <c>[a-z0-9:-]</c> so an id can be shown in an error without echoing arbitrary text.</summary>
    private static string SafeId(string id) =>
        new(id.Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or ':' or '-').ToArray());
}

/// <summary><c>[window]</c>.</summary>
internal sealed class WindowConfig
{
    private TomlTable raw = new();

    /// <summary>Maximum visible results.</summary>
    public uint MaxResults { get; set; } = 5;

    internal static WindowConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        MaxResults = reader.UInt32("max_results", 5),
    };

    internal TomlTable ToTable()
    {
        raw["max_results"] = (long)MaxResults;
        return raw;
    }
}

/// <summary><c>[modes.find]</c>.</summary>
internal sealed class FindModeConfig
{
    private TomlTable raw = new();

    /// <summary>Find mode enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Indexed roots (known folder names or paths).</summary>
    public List<string> Roots { get; set; } = ["Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music"];

    /// <summary>User-added roots.</summary>
    public List<string> ExtraRoots { get; set; } = [];

    /// <summary>Also index every mounted drive root (Windows: fixed non-system drives).</summary>
    public bool IncludeDrives { get; set; } = true;

    internal static FindModeConfig From(TomlReader reader)
    {
        var fallback = new FindModeConfig();
        return new FindModeConfig
        {
            raw = reader.Source,
            Enabled = reader.Bool("enabled", fallback.Enabled),
            Roots = reader.Strings("roots") ?? fallback.Roots,
            ExtraRoots = reader.Strings("extra_roots") ?? fallback.ExtraRoots,
            IncludeDrives = reader.Bool("include_drives", fallback.IncludeDrives),
        };
    }

    internal TomlTable ToTable()
    {
        raw["enabled"] = Enabled;
        raw["roots"] = TomlWrite.Strings(Roots);
        raw["extra_roots"] = TomlWrite.Strings(ExtraRoots);
        raw["include_drives"] = IncludeDrives;
        return raw;
    }
}

/// <summary><c>[modes.query]</c>.</summary>
internal sealed class QueryModeConfig
{
    private TomlTable raw = new();

    /// <summary>Query mode enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary><c>auto</c> or an effort level; the old <c>fast</c> and <c>think</c> still load.</summary>
    public string Effort { get; set; } = "auto";

    /// <summary>Output token cap.</summary>
    public uint MaxTokens { get; set; } = 1024;

    /// <summary>Last chosen thinking mode id (<c>&lt;provider&gt;/&lt;model&gt;</c>).</summary>
    public string? ThinkingMode { get; set; }

    internal static QueryModeConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        Enabled = reader.Bool("enabled", true),
        Effort = reader.String("effort", "auto"),
        MaxTokens = reader.UInt32("max_tokens", 1024),
        ThinkingMode = reader.OptionalString("thinking_mode"),
    };

    internal TomlTable ToTable()
    {
        raw["enabled"] = Enabled;
        raw["effort"] = Effort;
        raw["max_tokens"] = (long)MaxTokens;
        raw.SetOrRemove("thinking_mode", ThinkingMode);
        return raw;
    }
}

/// <summary><c>[modes]</c>.</summary>
internal sealed class ModesConfig
{
    private TomlTable raw = new();

    /// <summary>Find mode.</summary>
    public FindModeConfig Find { get; set; } = new();

    /// <summary>Query mode.</summary>
    public QueryModeConfig Query { get; set; } = new();

    internal static ModesConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        Find = FindModeConfig.From(reader.Sub("find")),
        Query = QueryModeConfig.From(reader.Sub("query")),
    };

    internal TomlTable ToTable()
    {
        raw["find"] = Find.ToTable();
        raw["query"] = Query.ToTable();
        return raw;
    }
}

/// <summary><c>[models]</c>: explicit <c>&lt;provider&gt;/&lt;model&gt;</c> picks. Absent means the cheapest capable model. Ask's pick stays in <c>modes.query.thinking_mode</c>.</summary>
internal sealed class ModelPicks
{
    private TomlTable raw = new();

    /// <summary>The Translate prefix.</summary>
    public string? Translate { get; set; }

    /// <summary>Snip text to AI.</summary>
    public string? SnipText { get; set; }

    /// <summary>Snip screenshot to AI.</summary>
    public string? SnipImage { get; set; }

    /// <summary>Snip recording to AI.</summary>
    public string? SnipVideo { get; set; }

    /// <summary>True when no role has an explicit pick; the table is then not written.</summary>
    public bool IsEmpty => Translate is null && SnipText is null && SnipImage is null && SnipVideo is null;

    internal static ModelPicks From(TomlReader reader) => new()
    {
        raw = reader.Source,
        Translate = reader.OptionalString("translate"),
        SnipText = reader.OptionalString("snip_text"),
        SnipImage = reader.OptionalString("snip_image"),
        SnipVideo = reader.OptionalString("snip_video"),
    };

    internal TomlTable ToTable()
    {
        raw.SetOrRemove("translate", Translate);
        raw.SetOrRemove("snip_text", SnipText);
        raw.SetOrRemove("snip_image", SnipImage);
        raw.SetOrRemove("snip_video", SnipVideo);
        return raw;
    }
}
