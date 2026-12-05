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

    /// <summary>Reverse-DNS application id.</summary>
    public const string BundleId = "dev.akshitbansal.flick";

    /// <summary>Id of the built-in dark default theme. Persisted in config, so it never changes.</summary>
    public const string DefaultThemeId = "flick-default";

    /// <summary>Id of the built-in light default theme. Persisted in config, so it never changes.</summary>
    public const string DefaultThemeLightId = "flick-default-light";
}
