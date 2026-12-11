//! Brand constants. The brand name lives only in this file on the Rust side.

/// Lowercase application name, used for config paths and identifiers.
pub const APP_NAME: &str = "flick";

/// Display name shown to the user in window titles and UI text.
pub const APP_DISPLAY_NAME: &str = "Flick";

/// GitHub `owner/name` of the repository releases are published from.
pub const REPO: &str = "akshit-bansal11/flick";

/// The website, and the base of its docs pages.
pub const SITE_URL: &str = "https://flicksearch.app";

/// Reverse-DNS bundle identifier for the application.
pub const BUNDLE_ID: &str = "dev.akshitbansal.flick";

/// Id of the dark default theme, Dark Modern (a VS Code port). Persisted in config, so it never
/// changes.
pub const DEFAULT_THEME_ID: &str = "dark-modern";

/// Id of the light default theme, Light Modern (a VS Code port). Persisted in config, so it never
/// changes.
pub const DEFAULT_THEME_LIGHT_ID: &str = "light-modern";

/// Id of Flick Dusk, the dark default until 2026-12-09. Persisted in config, so it never changes.
pub const DUSK_THEME_ID: &str = "flick-default";

/// Id of Flick Day, the light default until 2026-12-09. Persisted in config, so it never changes.
pub const DAY_THEME_ID: &str = "flick-default-light";
