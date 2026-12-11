import Foundation

/// Brand constants. The brand name lives only in this file on the Swift side, as in
/// `crates/launcher-core/src/brand.rs`.
public enum Brand {
    /// Lowercase application name, used for paths and identifiers.
    public static let appName = "flick"
    /// Name shown to the user.
    public static let displayName = "Flick"
    /// GitHub `owner/name` the releases are published from.
    public static let repo = "akshit-bansal11/flick"
    /// The website, and the base of its docs pages.
    public static let siteUrl = "https://flicksearch.app"
    /// Email address for questions and bug reports, shown in About.
    public static let supportEmail = "support@flicksearch.app"
    /// Reverse-DNS bundle identifier.
    public static let bundleId = "dev.akshitbansal.flick"
    /// Id of the dark default theme, Dark Modern (a VS Code port). Persisted in config, so it never changes.
    public static let defaultThemeId = "dark-modern"
    /// Id of the light default theme, Light Modern (a VS Code port). Persisted in config, so it never changes.
    public static let defaultThemeLightId = "light-modern"
    /// Id of Flick Dusk, the dark default until 2026-12-09. Persisted in config, so it never changes.
    public static let duskThemeId = "flick-default"
    /// Id of Flick Day, the light default until 2026-12-09. Persisted in config, so it never changes.
    public static let dayThemeId = "flick-default-light"
    /// Launcher hotkey until the config file is read (same string as Windows; Alt is Option).
    public static let defaultHotkey = "Alt+Space"
    /// Version printed by `Flick --version`. `bundle.sh` writes the release version into Info.plist.
    public static let devVersion = "0.0.0-dev"
}
