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
    /// Reverse-DNS bundle identifier.
    public static let bundleId = "dev.akshitbansal.flick"
    /// Id of the built-in dark theme. Persisted in config, so it never changes.
    public static let defaultThemeId = "flick-default"
    /// Id of the built-in light theme. Persisted in config, so it never changes.
    public static let defaultThemeLightId = "flick-default-light"
    /// Launcher hotkey until the config file is read (same string as Windows; Alt is Option).
    public static let defaultHotkey = "Alt+Space"
    /// Version printed by `Flick --version`. `bundle.sh` writes the release version into Info.plist.
    public static let devVersion = "0.0.0-dev"
}
