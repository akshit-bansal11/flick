using Flick.Theme;

namespace Flick;

/// <summary>General and Appearance page edits that are more than one assignment.</summary>
internal static class GeneralSettings
{
    /// <summary>The colour schemes with their labels, in page order.</summary>
    public static IReadOnlyList<(string Id, string Label)> Schemes { get; } =
    [
        ("system", "System"),
        ("dark", "Dark"),
        ("light", "Light"),
    ];

    /// <summary>Adds a folder Find indexes besides the default ones. False when it is empty or already listed.</summary>
    public static bool AddRoot(string path, AppConfig config)
    {
        var folder = path.Trim();
        if (folder.Length == 0 || config.Modes.Find.ExtraRoots.Contains(folder))
        {
            return false;
        }

        config.Modes.Find.ExtraRoots.Add(folder);
        return true;
    }

    /// <summary>Removes an indexed folder.</summary>
    public static void RemoveRoot(string path, AppConfig config) => config.Modes.Find.ExtraRoots.Remove(path);

    /// <summary>
    /// Sets the colour scheme or a theme slot and checks the result against <paramref name="themes"/> (<c>set_appearance</c>): the dark
    /// slot must hold a dark theme and the light slot a light one. Picking a built-in default stores no id.
    /// </summary>
    public static void SetAppearance(AppConfig config, Registry themes, string? scheme = null, string? darkTheme = null, string? lightTheme = null)
    {
        var appearance = config.Appearance;
        if (scheme is not null)
        {
            appearance.Scheme = scheme;
        }

        if (darkTheme is not null)
        {
            appearance.DarkTheme = darkTheme == Brand.DefaultThemeId ? null : darkTheme;
        }

        if (lightTheme is not null)
        {
            appearance.LightTheme = lightTheme == Brand.DefaultThemeLightId ? null : lightTheme;
        }

        if (appearance.ValidateThemes(id => themes.Get(id)?.Resolved.Dark) is { } why)
        {
            throw FeatureException.Other(why);
        }
    }

    /// <summary>The theme in effect: the dark slot's when the scheme is dark (or system and the desktop prefers dark), else the light slot's.</summary>
    public static ThemeEntry ActiveTheme(AppearanceConfig appearance, bool systemDark, Registry themes)
    {
        var dark = appearance.Scheme switch
        {
            "dark" => true,
            "light" => false,
            _ => systemDark,
        };
        return themes.Get(dark ? appearance.DarkId : appearance.LightId) ?? themes.DefaultFor(dark);
    }

    /// <summary>The themes a slot may hold: the dark ones or the light ones, in registry order.</summary>
    public static IReadOnlyList<ThemeEntry> ThemesFor(bool dark, Registry themes) => [.. themes.List.Where(theme => theme.Resolved.Dark == dark)];
}

/// <summary>One link on the About page.</summary>
/// <param name="Label">The row label.</param>
/// <param name="Url">The address; always http or https.</param>
/// <param name="Summary">What it leads to.</param>
internal sealed record AboutLink(string Label, string Url, string Summary);

/// <summary>What the About page shows (<c>get_about</c> on Windows): the licence, the links and the open-source parts, built from <see cref="Brand"/>.</summary>
internal static class AboutInfo
{
    /// <summary>The licence the app is released under.</summary>
    public const string Licence = "MIT";

    /// <summary>Source, docs, changelog and theme credits.</summary>
    public static IReadOnlyList<AboutLink> Links { get; } =
    [
        new("Source code", "https://github.com/" + Brand.Repo, "The source code of every release."),
        new("Docs", Brand.SiteUrl + "/docs", "Setup guides and reference."),
        new("Changelog", "https://github.com/" + Brand.Repo + "/blob/main/CHANGELOG.md", "What changed in each release."),
        new("Theme credits", "https://github.com/" + Brand.Repo + "/blob/main/THIRD-PARTY-THEMES.md", "Authors and licences of the bundled theme ports."),
    ];

    /// <summary>The open-source parts the Linux app ships, with their licences.</summary>
    public static IReadOnlyList<(string Label, string Summary, string Licence)> Credits { get; } =
    [
        ("Fonts", "IBM Plex Sans and IBM Plex Mono, by IBM.", "OFL 1.1"),
        ("Avalonia", "The UI toolkit.", "MIT"),
        ("Tmds.DBus.Protocol", "Talks to the desktop over D-Bus.", "MIT"),
        ("Tomlyn", "Reads and writes the settings file.", "BSD-2-Clause"),
        ("Microsoft.Data.Sqlite", "The local store, with SQLite.", "MIT"),
    ];

    /// <summary>The address questions and bug reports go to.</summary>
    public static string Support => Brand.SupportEmail;

    /// <summary>True only for an absolute http or https address with a host: nothing else is ever opened from Settings.</summary>
    public static bool IsOpenable(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.Host.Length > 0;
}
