using System.Reflection;
using System.Text.Json;

namespace Flick.Theme;

/// <summary>A seed together with its derived, contrast-checked roles.</summary>
internal sealed record ThemeEntry(Seed Seed, Resolved Resolved);

/// <summary>The set of known themes, in display order: the two defaults, Flick Dusk and Day, then the bundled seeds. Port of <c>theme/registry.rs</c> without user imports.</summary>
internal sealed class Registry
{
    private static readonly string[] SeedFiles = ["seeds/flick.json", "seeds/ports.json"];

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly List<ThemeEntry> themes;

    private Registry(List<ThemeEntry> themes) => this.themes = themes;

    /// <summary>Every theme, in display order.</summary>
    public IReadOnlyList<ThemeEntry> List => themes;

    /// <summary>
    /// The defaults, Flick Dusk and Day, plus every bundled seed (the Rust crate's own seed files, embedded). Null with <paramref name="error"/> set
    /// when a seed is invalid, unreadable or repeats an id.
    /// </summary>
    public static Registry? Builtin(out string? error)
    {
        var seeds = new List<Seed> { DefaultSeed(dark: true), DefaultSeed(dark: false), FlickSeed(dark: true), FlickSeed(dark: false) };
        foreach (var file in SeedFiles)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(file);
            if (stream is null)
            {
                error = $"missing embedded seed file {file}";
                return null;
            }

            try
            {
                seeds.AddRange(JsonSerializer.Deserialize<List<Seed>>(stream, Json) ?? []);
            }
            catch (JsonException e)
            {
                error = $"{file}: {e.Message}";
                return null;
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var themes = new List<ThemeEntry>();
        foreach (var seed in seeds)
        {
            if (!seen.Add(seed.Id))
            {
                error = $"duplicate theme id {seed.Id}";
                return null;
            }

            if (Derive.Resolve(seed, out var why) is not { } resolved)
            {
                error = $"theme {seed.Id}: {why}";
                return null;
            }

            themes.Add(new ThemeEntry(seed, resolved));
        }

        error = null;
        return new Registry(themes);
    }

    /// <summary>The theme with this id, or null.</summary>
    public ThemeEntry? Get(string id) => themes.Find(t => string.Equals(t.Seed.Id, id, StringComparison.Ordinal));

    /// <summary>The code default for the dark or light scheme.</summary>
    public ThemeEntry DefaultFor(bool dark) =>
        Get(dark ? Brand.DefaultThemeId : Brand.DefaultThemeLightId) ?? throw new InvalidOperationException("The default themes are always registered.");

    /// <summary>
    /// The defaults, Dark Modern and Light Modern, ported from VS Code. <c>packages/tokens/palette.css</c> repeats these strings;
    /// <c>ThemeTests</c> reads that file and fails when the two differ. The upstream keys of sel and surface are named in
    /// <c>default_seed</c> in <c>theme/registry.rs</c>. Order: bg, panel, text, muted, accent, sel, line, surface.
    /// </summary>
    internal static Seed DefaultSeed(bool dark)
    {
        string[] c = dark
            ?
            [
                "#181818",
                "#1f1f1f",
                "#cccccc",
                "#9d9d9d",
                "#0078d4",
                "#04395e",
                "#2b2b2b",
                "#313131",
            ]
            :
            [
                "#f8f8f8",
                "#ffffff",
                "#3b3b3b",
                "#3b3b3b",
                "#005fb8",
                "#e8e8e8",
                "#e5e5e5",
                "#f2f2f2",
            ];
        var file = dark ? "dark_modern" : "light_modern";
        return new Seed(
            dark ? Brand.DefaultThemeId : Brand.DefaultThemeLightId,
            dark ? "Dark Modern" : "Light Modern",
            "port",
            Bg: c[0],
            Panel: c[1],
            Text: c[2],
            Muted: c[3],
            Accent: c[4],
            Sel: c[5],
            Line: c[6],
            Surface: c[7],
            Upstream: $"https://raw.githubusercontent.com/microsoft/vscode/main/extensions/theme-defaults/themes/{file}.json");
    }

    /// <summary>
    /// Flick Dusk and Flick Day, the defaults until 2026-12-09, kept so a stored choice still resolves: the same strings as
    /// <c>flick_seed</c> in <c>theme/registry.rs</c>. Order: bg, panel, text, muted, accent, sel, line, surface.
    /// </summary>
    internal static Seed FlickSeed(bool dark)
    {
        string[] c = dark
            ?
            [
                "oklch(0.195 0.006 75)",
                "oklch(0.228 0.007 75)",
                "oklch(0.93 0.01 80)",
                "oklch(0.75 0.012 75)",
                "oklch(0.76 0.12 42)",
                "oklch(0.31 0.02 50)",
                "oklch(0.36 0.008 75)",
                "oklch(0.268 0.008 75)",
            ]
            :
            [
                "oklch(0.972 0.006 85)",
                "oklch(0.99 0.004 85)",
                "oklch(0.25 0.01 70)",
                "oklch(0.47 0.012 70)",
                "oklch(0.55 0.15 38)",
                "oklch(0.905 0.03 55)",
                "oklch(0.84 0.01 80)",
                "oklch(0.944 0.008 82)",
            ];
        return new Seed(
            dark ? Brand.DuskThemeId : Brand.DayThemeId,
            $"{Brand.DisplayName} {(dark ? "Dusk" : "Day")}",
            "builtin",
            Bg: c[0],
            Panel: c[1],
            Text: c[2],
            Muted: c[3],
            Accent: c[4],
            Sel: c[5],
            Line: c[6],
            Surface: c[7]);
    }
}
