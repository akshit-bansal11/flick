//! Snip: capture the monitor under the cursor, then copy its text, translate it, ask about it, pick
//! a colour or copy the image. The feature gates the hotkeys and offers the Commands (`>`) rows;
//! capture, the overlay window and the clipboard live in the shell, which acts while
//! [`is_running`] is true. Copy text is offline; Translate and Ask send nothing without a provider.

use crate::ctx::FeatureCtx;
use crate::error::FeatureError;
use crate::feature::Feature;
use crate::schema::{Field, FieldKind, SettingsSchema};
use arc_swap::ArcSwap;
use async_trait::async_trait;
use launcher_core::matcher::keyword_score;
use launcher_core::{Action, ActionKind, Config, Input, Item, ItemId, ItemKind, Mode, Outcome};
use parking_lot::Mutex;
use serde::{Deserialize, Serialize};
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};

static RUNNING: AtomicBool = AtomicBool::new(false);
/// Live config while running, so rows can show each mode's current hotkey.
static CONFIG: Mutex<Option<Arc<ArcSwap<Config>>>> = Mutex::new(None);

/// True between `start` and `stop`; the shell binds the Snip hotkeys and captures only then.
pub fn is_running() -> bool {
    RUNNING.load(Ordering::Acquire)
}

/// Target languages offered for Translate (from Snipslate).
pub const LANGUAGES: [&str; 48] = [
    "Arabic",
    "Bengali",
    "Bulgarian",
    "Catalan",
    "Chinese (Simplified)",
    "Chinese (Traditional)",
    "Croatian",
    "Czech",
    "Danish",
    "Dutch",
    "English",
    "Filipino",
    "Finnish",
    "French",
    "German",
    "Greek",
    "Gujarati",
    "Hebrew",
    "Hindi",
    "Hungarian",
    "Indonesian",
    "Italian",
    "Japanese",
    "Kannada",
    "Korean",
    "Malay",
    "Malayalam",
    "Marathi",
    "Norwegian",
    "Persian",
    "Polish",
    "Portuguese (Brazil)",
    "Portuguese (Portugal)",
    "Punjabi",
    "Romanian",
    "Russian",
    "Serbian",
    "Slovak",
    "Spanish",
    "Swahili",
    "Swedish",
    "Tamil",
    "Telugu",
    "Thai",
    "Turkish",
    "Ukrainian",
    "Urdu",
    "Vietnamese",
];

/// What a snip does once the area is chosen.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum SnipMode {
    /// Read the text and copy it.
    Copy,
    /// Translate the text with a provider.
    Translate,
    /// Attach the snip to an Ask question.
    Ask,
    /// Pick a pixel's colour.
    Colour,
    /// Copy or save the image only.
    Image,
}

/// Every mode with its Commands row title and lowercase keywords, in row order.
const ROWS: [(SnipMode, &str, &[&str]); 5] = [
    (
        SnipMode::Copy,
        "Copy text from the screen",
        &["copy text", "snip", "ocr", "text", "screenshot"],
    ),
    (
        SnipMode::Translate,
        "Translate the screen",
        &["translate", "snip", "ocr"],
    ),
    (
        SnipMode::Ask,
        "Ask about the screen",
        &["ask about", "snip", "screenshot"],
    ),
    (
        SnipMode::Colour,
        "Pick a colour",
        &["pick a color", "colour", "color", "eyedropper"],
    ),
    (
        SnipMode::Image,
        "Snip an image",
        &["snip", "screenshot", "image"],
    ),
];

impl SnipMode {
    /// Wire name, also the tail of the row's `snip:<mode>` action id.
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Copy => "copy",
            Self::Translate => "translate",
            Self::Ask => "ask",
            Self::Colour => "colour",
            Self::Image => "image",
        }
    }

    /// Name of the mode's hotkey in Settings and in clash messages.
    pub fn label(self) -> &'static str {
        match self {
            Self::Copy => "Copy text",
            Self::Translate => "Translate",
            Self::Ask => "Ask about this snip",
            Self::Colour => "Pick colour",
            Self::Image => "Snip an image",
        }
    }

    /// The mode of a row's `Custom("snip:<mode>")` action.
    pub fn from_action(kind: &ActionKind) -> Option<Self> {
        let ActionKind::Custom(id) = kind else {
            return None;
        };
        let tail = id.strip_prefix("snip:")?;
        ROWS.iter().map(|r| r.0).find(|m| m.as_str() == tail)
    }
}

/// `[features.snip]` with defaults filled in.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct SnipOptions {
    /// Copy text hotkey; empty = unbound.
    pub copy_hotkey: String,
    /// Translate hotkey; empty = unbound.
    pub translate_hotkey: String,
    /// Ask about this snip hotkey; empty = unbound.
    pub ask_hotkey: String,
    /// Pick colour hotkey; empty = unbound.
    pub colour_hotkey: String,
    /// One of [`LANGUAGES`].
    pub target_language: String,
    /// Send OCR text instead of the image.
    pub text_only: bool,
}

/// (key, mode, default) of the four hotkey fields.
const HOTKEYS: [(&str, SnipMode, &str); 4] = [
    ("copy_hotkey", SnipMode::Copy, "Ctrl+Alt+C"),
    ("translate_hotkey", SnipMode::Translate, "Ctrl+Alt+T"),
    ("ask_hotkey", SnipMode::Ask, "Ctrl+Alt+A"),
    ("colour_hotkey", SnipMode::Colour, ""),
];
const DEFAULT_LANGUAGE: &str = "English";

impl Default for SnipOptions {
    fn default() -> Self {
        Self::from_table(&toml::Table::new())
    }
}

impl SnipOptions {
    /// Reads the options from a `[features.snip]` table; missing or mistyped keys get defaults.
    pub fn from_table(t: &toml::Table) -> Self {
        let text = |key: &str, default: &str| {
            t.get(key)
                .and_then(toml::Value::as_str)
                .unwrap_or(default)
                .to_owned()
        };
        let [copy, translate, ask, colour] = HOTKEYS.map(|(k, _, d)| text(k, d));
        Self {
            copy_hotkey: copy,
            translate_hotkey: translate,
            ask_hotkey: ask,
            colour_hotkey: colour,
            target_language: text("target_language", DEFAULT_LANGUAGE),
            text_only: t
                .get("text_only")
                .and_then(toml::Value::as_bool)
                .unwrap_or(false),
        }
    }

    /// The options in `cfg`.
    pub fn from_config(cfg: &Config) -> Self {
        cfg.features
            .get("snip")
            .map(Self::from_table)
            .unwrap_or_default()
    }

    /// Each hotkey with its mode, empty ones included.
    pub fn hotkeys(&self) -> [(SnipMode, &str); 4] {
        [
            (SnipMode::Copy, self.copy_hotkey.as_str()),
            (SnipMode::Translate, self.translate_hotkey.as_str()),
            (SnipMode::Ask, self.ask_hotkey.as_str()),
            (SnipMode::Colour, self.colour_hotkey.as_str()),
        ]
    }
}

/// The Snip feature.
#[derive(Default)]
pub struct Snip;

#[async_trait]
impl Feature for Snip {
    fn id(&self) -> &'static str {
        "snip"
    }
    fn title(&self) -> &'static str {
        "Snip"
    }
    fn version_tag(&self) -> &'static str {
        "v0.0.1"
    }
    fn description(&self) -> &'static str {
        "Hotkeys that copy text from the screen, translate it, ask about it or pick a colour. Copy text works offline."
    }
    fn default_enabled(&self) -> bool {
        true
    }
    fn modes(&self) -> &'static [Mode] {
        &[Mode::Command]
    }
    fn settings_schema(&self) -> SettingsSchema {
        let mut fields: Vec<Field> = HOTKEYS
            .iter()
            .map(|(key, mode, default)| Field {
                key: (*key).into(),
                label: mode.label().into(),
                help: "Empty means no hotkey; the Commands row still works.".into(),
                kind: FieldKind::Text {
                    placeholder: "Ctrl+Alt+Key".into(),
                },
                default: serde_json::json!(default),
                restart: false,
            })
            .collect();
        fields.push(Field {
            key: "target_language".into(),
            label: "Translate into".into(),
            help: String::new(),
            kind: FieldKind::Select {
                options: LANGUAGES.iter().map(|l| (*l).to_owned()).collect(),
            },
            default: serde_json::json!(DEFAULT_LANGUAGE),
            restart: false,
        });
        fields.push(Field {
            key: "text_only".into(),
            label: "Send as text only".into(),
            help: "OCR text is sent instead of the image. Faster, cheaper, loses layout.".into(),
            kind: FieldKind::Bool,
            default: serde_json::json!(false),
            restart: false,
        });
        SettingsSchema { fields }
    }
    fn start(&self, ctx: FeatureCtx) -> Result<(), FeatureError> {
        *CONFIG.lock() = Some(ctx.config);
        RUNNING.store(true, Ordering::Release);
        Ok(())
    }
    fn stop(&self) {
        RUNNING.store(false, Ordering::Release);
        *CONFIG.lock() = None;
    }
    fn query(&self, input: &Input) -> Vec<Item> {
        if input.text.trim().is_empty() {
            return Vec::new();
        }
        let opts = CONFIG
            .lock()
            .as_ref()
            .map(|c| SnipOptions::from_config(&c.load()));
        let hotkey = |mode: SnipMode| {
            opts.as_ref()
                .and_then(|o| o.hotkeys().into_iter().find(|(m, _)| *m == mode))
                .map_or(String::new(), |(_, h)| h.to_owned())
        };
        ROWS.iter()
            .filter_map(|&(mode, title, keywords)| {
                let score = std::iter::once(title)
                    .chain(keywords.iter().copied())
                    .filter_map(|k| keyword_score(&input.text, k))
                    .fold(0.0f32, f32::max);
                (score > 0.0).then(|| Item {
                    id: ItemId(format!("snip:{}", mode.as_str())),
                    kind: ItemKind::Command,
                    title: title.to_owned(),
                    subtitle: "Snip".to_owned(),
                    icon: None,
                    score,
                    source: "snip".to_owned(),
                    actions: vec![ActionKind::Custom(format!("snip:{}", mode.as_str()))],
                    payload: serde_json::json!({ "hotkey": hotkey(mode) }),
                })
            })
            .collect()
    }
    async fn execute(&self, _item: &Item, _action: Action) -> Result<Outcome, FeatureError> {
        // The shell runs snip rows itself (launch.rs); they need the screen and a window.
        Err(FeatureError::Other("unsupported action".into()))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn input(text: &str) -> Input {
        Input {
            raw: format!(">{text}"),
            text: text.to_owned(),
            mode: Mode::Command,
            seq: 1,
        }
    }

    #[test]
    fn defaults_match_snipslate() {
        let o = SnipOptions::default();
        assert_eq!(o.copy_hotkey, "Ctrl+Alt+C");
        assert_eq!(o.translate_hotkey, "Ctrl+Alt+T");
        assert_eq!(o.ask_hotkey, "Ctrl+Alt+A");
        assert_eq!(o.colour_hotkey, "");
        assert_eq!(o.target_language, "English");
        assert!(!o.text_only);
        assert!(Snip.default_enabled());
        assert_eq!(LANGUAGES.len(), 48);
    }

    #[test]
    fn schema_defaults_and_options_agree() {
        let s = Snip.settings_schema();
        let field = |k: &str| s.fields.iter().find(|f| f.key == k).expect(k);
        assert_eq!(field("copy_hotkey").default, "Ctrl+Alt+C");
        assert_eq!(field("target_language").default, "English");
        assert!(
            crate::schema::validate(&s, &"target_language = \"Klingon\"".parse().unwrap()).is_err()
        );
        let o = SnipOptions::from_table(&"ask_hotkey = \"\"\ntext_only = true".parse().unwrap());
        assert_eq!(o.ask_hotkey, "");
        assert!(o.text_only);
    }

    #[test]
    fn rows_present_with_snip_actions() {
        let items = Snip.query(&input("snip"));
        let modes: Vec<_> = items
            .iter()
            .filter_map(|i| i.actions.first().and_then(SnipMode::from_action))
            .collect();
        assert!(modes.contains(&SnipMode::Copy));
        assert!(modes.contains(&SnipMode::Image));
        let colour = Snip.query(&input("eyedropper"));
        assert_eq!(colour.len(), 1);
        assert_eq!(colour[0].title, "Pick a colour");
        assert!(
            Snip.query(&input("color"))
                .iter()
                .any(|i| i.title == "Pick a colour")
        );
        assert!(
            Snip.query(&input("translate"))
                .iter()
                .any(|i| i.title == "Translate the screen")
        );
        assert!(Snip.query(&input("")).is_empty());
        assert_eq!(
            SnipMode::from_action(&ActionKind::Custom("snip:ask".into())),
            Some(SnipMode::Ask)
        );
        assert_eq!(SnipMode::from_action(&ActionKind::Primary), None);
    }

    #[test]
    fn off_is_not_running() {
        Snip.stop();
        assert!(!is_running());
    }
}
