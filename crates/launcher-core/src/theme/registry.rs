//! The set of known themes: four code seeds, bundled seeds, and user imports.

use std::collections::HashSet;

use super::{Resolved, Seed, Source, ThemeError, resolve};
use crate::brand::{
    APP_DISPLAY_NAME, DAY_THEME_ID, DEFAULT_THEME_ID, DEFAULT_THEME_LIGHT_ID, DUSK_THEME_ID,
};

const FLICK_SEEDS: &str = include_str!("seeds/flick.json");
const PORT_SEEDS: &str = include_str!("seeds/ports.json");
const VSCODE_THEMES: &str =
    "https://raw.githubusercontent.com/microsoft/vscode/main/extensions/theme-defaults/themes";

/// A seed together with its derived, contrast-checked roles.
#[derive(Debug, Clone, PartialEq)]
pub struct Theme {
    /// The theme as authored.
    pub seed: Seed,
    /// Roles derived from the seed.
    pub resolved: Resolved,
}

/// All themes available to the app, in display order.
#[derive(Debug, Clone, PartialEq)]
pub struct Registry {
    themes: Vec<Theme>,
}

/// A code seed from its eight colours, in the order bg, panel, text, muted, accent, sel, line,
/// surface.
fn coded(id: &str, name: String, source: Source, c: [&str; 8], upstream: Option<String>) -> Seed {
    Seed {
        id: id.to_owned(),
        name,
        source,
        bg: c[0].to_owned(),
        panel: c[1].to_owned(),
        text: c[2].to_owned(),
        muted: c[3].to_owned(),
        accent: c[4].to_owned(),
        sel: Some(c[5].to_owned()),
        line: Some(c[6].to_owned()),
        surface: Some(c[7].to_owned()),
        upstream,
    }
}

/// The defaults: VS Code's Dark Modern and Light Modern, ported (MIT, THIRD-PARTY-THEMES.md).
/// packages/tokens/palette.css repeats these strings; apps/desktop/src/palette.test.ts keeps the
/// two equal. Each value is the upstream file's, except where the file sets no key for the role:
/// Dark Modern's sel is `list.activeSelectionBackground` from VS Code's colour registry (the
/// file and its includes leave it unset), its surface `input.background`; Light Modern's surface
/// is `list.hoverBackground`.
fn default_seed(dark: bool) -> Seed {
    let (id, name, file, c) = if dark {
        (
            DEFAULT_THEME_ID,
            "Dark Modern",
            "dark_modern",
            [
                "#181818", "#1f1f1f", "#cccccc", "#9d9d9d", "#0078d4", "#04395e", "#2b2b2b",
                "#313131",
            ],
        )
    } else {
        (
            DEFAULT_THEME_LIGHT_ID,
            "Light Modern",
            "light_modern",
            [
                "#f8f8f8", "#ffffff", "#3b3b3b", "#3b3b3b", "#005fb8", "#e8e8e8", "#e5e5e5",
                "#f2f2f2",
            ],
        )
    };
    let upstream = format!("{VSCODE_THEMES}/{file}.json");
    coded(id, name.to_owned(), Source::Port, c, Some(upstream))
}

/// Flick Dusk and Flick Day, the defaults until 2026-12-09. Kept so a stored choice still resolves.
fn flick_seed(dark: bool) -> Seed {
    let (id, label, c) = if dark {
        (
            DUSK_THEME_ID,
            "Dusk",
            [
                "oklch(0.195 0.006 75)",
                "oklch(0.228 0.007 75)",
                "oklch(0.93 0.01 80)",
                "oklch(0.75 0.012 75)",
                "oklch(0.76 0.12 42)",
                "oklch(0.31 0.02 50)",
                "oklch(0.36 0.008 75)",
                "oklch(0.268 0.008 75)",
            ],
        )
    } else {
        (
            DAY_THEME_ID,
            "Day",
            [
                "oklch(0.972 0.006 85)",
                "oklch(0.99 0.004 85)",
                "oklch(0.25 0.01 70)",
                "oklch(0.47 0.012 70)",
                "oklch(0.55 0.15 38)",
                "oklch(0.905 0.03 55)",
                "oklch(0.84 0.01 80)",
                "oklch(0.944 0.008 82)",
            ],
        )
    };
    coded(
        id,
        format!("{APP_DISPLAY_NAME} {label}"),
        Source::Builtin,
        c,
        None,
    )
}

fn theme_of(seed: Seed) -> Result<Theme, ThemeError> {
    let resolved = resolve(&seed)?;
    Ok(Theme { seed, resolved })
}

fn is_imported_id(id: &str) -> bool {
    id.strip_prefix("imported:").is_some_and(|slug| {
        (1..=64).contains(&slug.len())
            && slug
                .bytes()
                .all(|b| b.is_ascii_lowercase() || b.is_ascii_digit() || b == b'-')
    })
}

impl Registry {
    /// Only the two code defaults. Cannot fail: the seeds are constants.
    pub fn defaults_only() -> Self {
        let themes = [true, false]
            .into_iter()
            .filter_map(|dark| theme_of(default_seed(dark)).ok())
            .collect();
        Self { themes }
    }

    /// The defaults, Flick Dusk and Day, then every bundled seed. Fails when a bundled seed is invalid or repeats an id.
    pub fn builtin() -> Result<Self, ThemeError> {
        let mut themes = Vec::new();
        let mut seen = HashSet::new();
        let bundled = [FLICK_SEEDS, PORT_SEEDS]
            .into_iter()
            .map(serde_json::from_str::<Vec<Seed>>)
            .collect::<Result<Vec<_>, _>>()?;
        let seeds = [
            default_seed(true),
            default_seed(false),
            flick_seed(true),
            flick_seed(false),
        ]
        .into_iter()
        .chain(bundled.into_iter().flatten());
        for seed in seeds {
            if !seen.insert(seed.id.clone()) {
                return Err(ThemeError::BadId);
            }
            themes.push(theme_of(seed)?);
        }
        Ok(Self { themes })
    }

    /// Adds imported seeds, silently dropping any whose id is not `imported:<slug>` (slug of 1-64
    /// lowercase `a-z`, `0-9` or `-`), that fail to resolve, or that reuse an existing id.
    #[must_use]
    pub fn with_imported(mut self, seeds: Vec<Seed>) -> Self {
        for seed in seeds {
            if !is_imported_id(&seed.id) || self.contains(&seed.id) {
                continue;
            }
            if let Ok(theme) = theme_of(seed) {
                self.themes.push(theme);
            }
        }
        self
    }

    /// The theme with this id.
    pub fn get(&self, id: &str) -> Option<&Theme> {
        self.themes.iter().find(|t| t.seed.id == id)
    }

    /// Whether a theme with this id exists.
    pub fn contains(&self, id: &str) -> bool {
        self.get(id).is_some()
    }

    /// Every theme, in display order.
    pub fn list(&self) -> &[Theme] {
        &self.themes
    }

    /// The code default for the dark or light scheme.
    pub fn default_for(&self, dark: bool) -> Option<&Theme> {
        self.get(if dark {
            DEFAULT_THEME_ID
        } else {
            DEFAULT_THEME_LIGHT_ID
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const THIRD_PARTY: &str = include_str!("../../../../THIRD-PARTY-THEMES.md");
    const HEADER: &str =
        "| id | name | repo URL | theme file URL | SPDX licence | licence file URL | copyright |";
    const ALLOWED: [&str; 6] = [
        "MIT",
        "ISC",
        "BSD-2-Clause",
        "BSD-3-Clause",
        "0BSD",
        "CC0-1.0",
    ];

    #[test]
    fn third_party_entries_cover_every_port() {
        assert!(THIRD_PARTY.lines().any(|l| l.trim() == HEADER));
        let rows: Vec<Vec<&str>> = THIRD_PARTY
            .lines()
            .skip_while(|l| l.trim() != HEADER)
            .skip(2)
            .take_while(|l| l.starts_with('|'))
            .map(|l| {
                l.trim()
                    .trim_matches('|')
                    .split('|')
                    .map(str::trim)
                    .collect()
            })
            .collect();
        let registry = Registry::builtin().unwrap();
        let ports: Vec<&Seed> = registry
            .list()
            .iter()
            .map(|t| &t.seed)
            .filter(|s| s.source == Source::Port)
            .collect();
        for seed in &ports {
            let n = rows.iter().filter(|r| r[0] == seed.id).count();
            assert_eq!(n, 1, "port {} needs exactly one row", seed.id);
        }
        for row in &rows {
            let &[id, _, repo, file, spdx, licence, copyright] = &row[..] else {
                panic!("row needs 7 cells: {row:?}");
            };
            let seed = ports.iter().find(|s| s.id == id);
            let seed = seed.unwrap_or_else(|| panic!("row {id} has no port seed"));
            for url in [repo, file, licence] {
                assert!(url.starts_with("https://"), "{id}: {url} is not https");
            }
            assert!(ALLOWED.contains(&spdx), "{id}: {spdx} is not allowed");
            assert!(!copyright.is_empty(), "{id}: copyright is empty");
            assert_eq!(seed.upstream.as_deref(), Some(file), "{id}: upstream");
        }
    }
}
