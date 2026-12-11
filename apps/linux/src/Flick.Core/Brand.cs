namespace Flick;

/// <summary>Brand constants. The brand name lives only in this file on the Linux side (the Rust side has brand.rs).</summary>
internal static class Brand
{
    /// <summary>Lowercase application name: folder names, the command, the desktop entry.</summary>
    public const string AppName = "flick";

    /// <summary>Display name shown in window titles and UI text.</summary>
    public const string DisplayName = "Flick";

    /// <summary>GitHub <c>owner/name</c> the releases are published from.</summary>
    public const string Repo = "akshit-bansal11/flick";

    /// <summary>The website, and the base of its docs pages.</summary>
    public const string SiteUrl = "https://flicksearch.app";

    /// <summary>Email address for questions and bug reports, shown in About.</summary>
    public const string SupportEmail = "support@flicksearch.app";

    /// <summary>Reverse-DNS application id.</summary>
    public const string BundleId = "dev.akshitbansal.flick";

    /// <summary>Id of the dark default theme, Dark Modern (a VS Code port). Persisted in config, so it never changes.</summary>
    public const string DefaultThemeId = "dark-modern";

    /// <summary>Id of the light default theme, Light Modern (a VS Code port). Persisted in config, so it never changes.</summary>
    public const string DefaultThemeLightId = "light-modern";

    /// <summary>Id of Flick Dusk, the dark default until 2026-12-09. Persisted in config, so it never changes.</summary>
    public const string DuskThemeId = "flick-default";

    /// <summary>Id of Flick Day, the light default until 2026-12-09. Persisted in config, so it never changes.</summary>
    public const string DayThemeId = "flick-default-light";
}
