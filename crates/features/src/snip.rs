//! Snip: capture the monitor under the cursor, then copy its text, take a screenshot, copy a
//! colour or record the screen. Each function has its own switch and hotkey; the feature switch
//! stops them all. The feature gates the hotkeys and offers the Commands (`>`) rows; capture, the
//! overlay window, the clipboard, the recorder and the capture folder live in the shell, which acts
//! while [`is_running`] is true.
//! The plain functions work offline. The AI functions (Text to AI, Screenshot to AI) are off by
//! default and send what they capture, as captured, only when their hotkey or row runs.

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
/// Live config while running, so rows follow each function's switch and hotkey.
static CONFIG: Mutex<Option<Arc<ArcSwap<Config>>>> = Mutex::new(None);

/// True between `start` and `stop`; the shell binds the Snip hotkeys and captures only then.
pub fn is_running() -> bool {
    RUNNING.load(Ordering::Acquire)
}

/// Target languages offered for Translate (`?=`) and the AI prompts' `{language}`.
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

/// A Snip function: what happens once the area is chosen.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum SnipFn {
    /// Read the text and copy it.
    Text,
    /// Copy the image and save it to the capture folder.
    Shot,
    /// Copy a pixel's colour.
    Colour,
    /// Record the screen to the capture folder until stopped.
    Record,
    /// Read the text and send it with a prompt to the Snip text model.
    AiText,
    /// Send the image with a prompt to the Snip image model.
    AiShot,
    /// Record the screen, then send the finished file with a prompt to the Snip video model.
    AiVideo,
}

/// Every function with its Commands row title and lowercase keywords, in row order.
const ROWS: [(SnipFn, &str, &[&str]); 7] = [
    (
        SnipFn::Text,
        "Copy text from the screen",
        &["copy text", "snip", "ocr", "text"],
    ),
    (
        SnipFn::Shot,
        "Take a screenshot",
        &["screenshot", "snip", "image", "capture"],
    ),
    (
        SnipFn::Colour,
        "Copy a colour",
        &["pick a color", "colour", "color", "eyedropper"],
    ),
    (
        SnipFn::Record,
        "Record the screen",
        &["record", "screen recording", "video"],
    ),
    (
        SnipFn::AiText,
        "Text to AI",
        &["text to ai", "translate", "ai", "ocr"],
    ),
    (
        SnipFn::AiShot,
        "Screenshot to AI",
        &["screenshot to ai", "translate", "ai", "image"],
    ),
    (
        SnipFn::AiVideo,
        "Recording to AI",
        &["recording to ai", "record", "ai", "video"],
    ),
];

impl SnipFn {
    /// Wire name, the prefix of its option keys and the tail of the row's `snip:<id>` action.
    pub fn id(self) -> &'static str {
        match self {
            Self::Text => "text",
            Self::Shot => "shot",
            Self::Colour => "colour",
            Self::Record => "record",
            Self::AiText => "ai_text",
            Self::AiShot => "ai_shot",
            Self::AiVideo => "ai_video",
        }
    }

    /// Name of the function in Settings and in clash messages.
    pub fn label(self) -> &'static str {
        match self {
            Self::Text => "Copy text",
            Self::Shot => "Screenshot",
            Self::Colour => "Copy colour",
            Self::Record => "Record",
            Self::AiText => "Text to AI",
            Self::AiShot => "Screenshot to AI",
            Self::AiVideo => "Recording to AI",
        }
    }

    /// True for the functions that send to an AI provider; they are off until switched on.
    pub fn is_ai(self) -> bool {
        matches!(self, Self::AiText | Self::AiShot | Self::AiVideo)
    }

    /// True for the functions that record the screen (their hotkey also stops a recording).
    pub fn records(self) -> bool {
        matches!(self, Self::Record | Self::AiVideo)
    }

    /// The prompt an AI function sends when its own is empty; `{language}` is the target language.
    pub fn default_prompt(self) -> &'static str {
        match self {
            Self::AiText => DEFAULT_TEXT_PROMPT,
            Self::AiShot => DEFAULT_SHOT_PROMPT,
            Self::AiVideo => DEFAULT_VIDEO_PROMPT,
            _ => "",
        }
    }

    /// The function of a row's `Custom("snip:<id>")` action.
    pub fn from_action(kind: &ActionKind) -> Option<Self> {
        let ActionKind::Custom(id) = kind else {
            return None;
        };
        let tail = id.strip_prefix("snip:")?;
        ROWS.iter().map(|r| r.0).find(|f| f.id() == tail)
    }
}

/// Which part of the screen a screenshot or a recording starts with.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum Area {
    /// A dragged rectangle.
    Rectangle,
    /// The window under the pointer.
    Window,
    /// The whole monitor under the pointer, at once and without the overlay.
    Screen,
}

/// Area option values, in Settings order.
pub const AREAS: [&str; 3] = ["rectangle", "window", "screen"];
/// Image formats a screenshot can be saved in (option values); the first is the default.
pub const SHOT_FORMATS: [&str; 4] = ["png", "jpg", "webp", "bmp"];
/// Text formats Copy colour writes (option values); the first is the default.
pub const COLOUR_FORMATS: [&str; 3] = ["hex", "rgb", "oklch"];
/// Sound a recording can take (option values); the first is the default.
pub const RECORD_SOUNDS: [&str; 4] = ["none", "mic", "system", "both"];
/// Recording file formats (option values); the first is the default.
pub const RECORD_FORMATS: [&str; 3] = ["mp4", "mp4-hevc", "wmv"];
/// Text to AI's default prompt.
pub const DEFAULT_TEXT_PROMPT: &str =
    "Translate the following text into {language}. Reply with only the translation.";
/// Screenshot to AI's default prompt.
pub const DEFAULT_SHOT_PROMPT: &str =
    "Translate the text in this image into {language}. Reply with only the translation.";
/// Recording to AI's default prompt.
pub const DEFAULT_VIDEO_PROMPT: &str = "Describe this video.";

/// The prompt `f` sends: `prompt`, or `f`'s default when it is empty, with every `{language}`
/// replaced by `language`.
pub fn render_prompt(f: SnipFn, prompt: &str, language: &str) -> String {
    let prompt = match prompt.trim() {
        "" => f.default_prompt(),
        p => p,
    };
    prompt.replace("{language}", language)
}

impl Area {
    /// The area named `s` (one of [`AREAS`]).
    pub fn parse(s: &str) -> Option<Self> {
        match s {
            "rectangle" => Some(Self::Rectangle),
            "window" => Some(Self::Window),
            "screen" => Some(Self::Screen),
            _ => None,
        }
    }
}

/// `[features.snip]` with defaults filled in.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct SnipOptions {
    /// Copy text is on.
    pub text_enabled: bool,
    /// Copy text hotkey; empty = unbound.
    pub text_hotkey: String,
    /// Screenshot is on.
    pub shot_enabled: bool,
    /// Screenshot hotkey; empty = unbound.
    pub shot_hotkey: String,
    /// The area a screenshot starts with.
    pub shot_area: Area,
    /// One of [`SHOT_FORMATS`].
    pub shot_format: String,
    /// JPEG quality, 1 to 100.
    pub shot_quality: u8,
    /// Copy colour is on.
    pub colour_enabled: bool,
    /// Copy colour hotkey; empty = unbound.
    pub colour_hotkey: String,
    /// One of [`COLOUR_FORMATS`].
    pub colour_format: String,
    /// Record is on.
    pub record_enabled: bool,
    /// Record hotkey (it also stops a recording); empty = unbound.
    pub record_hotkey: String,
    /// The area a recording starts with.
    pub record_area: Area,
    /// One of [`RECORD_SOUNDS`].
    pub record_sound: String,
    /// One of [`RECORD_FORMATS`].
    pub record_format: String,
    /// Text to AI is on.
    pub ai_text_enabled: bool,
    /// Text to AI hotkey; empty = unbound.
    pub ai_text_hotkey: String,
    /// Text to AI prompt; empty = the default.
    pub ai_text_prompt: String,
    /// Screenshot to AI is on.
    pub ai_shot_enabled: bool,
    /// Screenshot to AI hotkey; empty = unbound.
    pub ai_shot_hotkey: String,
    /// Screenshot to AI prompt; empty = the default.
    pub ai_shot_prompt: String,
    /// The area Screenshot to AI starts with.
    pub ai_shot_area: Area,
    /// Recording to AI is on.
    pub ai_video_enabled: bool,
    /// Recording to AI hotkey (it also stops a recording); empty = unbound.
    pub ai_video_hotkey: String,
    /// Recording to AI prompt; empty = the default.
    pub ai_video_prompt: String,
    /// The area Recording to AI starts with.
    pub ai_video_area: Area,
    /// Capture folder; empty = `Pictures\<App>`.
    pub folder: String,
    /// One of [`LANGUAGES`].
    pub target_language: String,
}

/// (function, default hotkey) in row order.
const HOTKEYS: [(SnipFn, &str); 7] = [
    (SnipFn::Text, "Alt+Shift+T"),
    (SnipFn::Shot, "Alt+Shift+S"),
    (SnipFn::Colour, "Alt+Shift+C"),
    (SnipFn::Record, "Alt+Shift+R"),
    (SnipFn::AiText, ""),
    (SnipFn::AiShot, "Alt+Shift+A"),
    (SnipFn::AiVideo, ""),
];
const DEFAULT_LANGUAGE: &str = "English";
const DEFAULT_QUALITY: u8 = 90;

impl Default for SnipOptions {
    fn default() -> Self {
        Self::from_table(&toml::Table::new())
    }
}

impl SnipOptions {
    /// Reads the options from a `[features.snip]` table; missing, mistyped or unknown values get
    /// defaults. Keys this version does not know (old modes) are ignored.
    pub fn from_table(t: &toml::Table) -> Self {
        let text = |key: &str, default: &str| {
            t.get(key)
                .and_then(toml::Value::as_str)
                .unwrap_or(default)
                .to_owned()
        };
        let pick = |key: &str, allowed: &[&str]| {
            t.get(key)
                .and_then(toml::Value::as_str)
                .filter(|v| allowed.contains(v))
                .unwrap_or(allowed[0])
                .to_owned()
        };
        let on = |f: SnipFn| {
            t.get(&format!("{}_enabled", f.id()))
                .and_then(toml::Value::as_bool)
                .unwrap_or(!f.is_ai())
        };
        let [
            text_hotkey,
            shot_hotkey,
            colour_hotkey,
            record_hotkey,
            ai_text_hotkey,
            ai_shot_hotkey,
            ai_video_hotkey,
        ] = HOTKEYS.map(|(f, d)| text(&format!("{}_hotkey", f.id()), d));
        let area = |key: &str| {
            t.get(key)
                .and_then(toml::Value::as_str)
                .and_then(Area::parse)
                .unwrap_or(Area::Rectangle)
        };
        let quality = match t.get("shot_quality") {
            Some(toml::Value::Integer(i)) => Some(*i as f64),
            Some(toml::Value::Float(x)) if x.is_finite() => Some(*x),
            _ => None,
        };
        Self {
            text_enabled: on(SnipFn::Text),
            text_hotkey,
            shot_enabled: on(SnipFn::Shot),
            shot_hotkey,
            shot_area: area("shot_area"),
            shot_format: pick("shot_format", &SHOT_FORMATS),
            shot_quality: quality.map_or(DEFAULT_QUALITY, |q| q.round().clamp(1.0, 100.0) as u8),
            colour_enabled: on(SnipFn::Colour),
            colour_hotkey,
            colour_format: pick("colour_format", &COLOUR_FORMATS),
            record_enabled: on(SnipFn::Record),
            record_hotkey,
            record_area: area("record_area"),
            record_sound: pick("record_sound", &RECORD_SOUNDS),
            record_format: pick("record_format", &RECORD_FORMATS),
            ai_text_enabled: on(SnipFn::AiText),
            ai_text_hotkey,
            ai_text_prompt: text("ai_text_prompt", ""),
            ai_shot_enabled: on(SnipFn::AiShot),
            ai_shot_hotkey,
            ai_shot_prompt: text("ai_shot_prompt", ""),
            ai_shot_area: area("ai_shot_area"),
            ai_video_enabled: on(SnipFn::AiVideo),
            ai_video_hotkey,
            ai_video_prompt: text("ai_video_prompt", ""),
            ai_video_area: area("ai_video_area"),
            folder: text("folder", ""),
            target_language: text("target_language", DEFAULT_LANGUAGE),
        }
    }

    /// The options in `cfg`.
    pub fn from_config(cfg: &Config) -> Self {
        cfg.features
            .get("snip")
            .map(Self::from_table)
            .unwrap_or_default()
    }

    /// Whether `f` is switched on.
    pub fn enabled(&self, f: SnipFn) -> bool {
        match f {
            SnipFn::Text => self.text_enabled,
            SnipFn::Shot => self.shot_enabled,
            SnipFn::Colour => self.colour_enabled,
            SnipFn::Record => self.record_enabled,
            SnipFn::AiText => self.ai_text_enabled,
            SnipFn::AiShot => self.ai_shot_enabled,
            SnipFn::AiVideo => self.ai_video_enabled,
        }
    }

    /// `f`'s hotkey; empty = unbound.
    pub fn hotkey(&self, f: SnipFn) -> &str {
        match f {
            SnipFn::Text => &self.text_hotkey,
            SnipFn::Shot => &self.shot_hotkey,
            SnipFn::Colour => &self.colour_hotkey,
            SnipFn::Record => &self.record_hotkey,
            SnipFn::AiText => &self.ai_text_hotkey,
            SnipFn::AiShot => &self.ai_shot_hotkey,
            SnipFn::AiVideo => &self.ai_video_hotkey,
        }
    }

    /// The prompt AI function `f` sends, rendered with the target language.
    pub fn prompt(&self, f: SnipFn) -> String {
        let raw = match f {
            SnipFn::AiText => self.ai_text_prompt.as_str(),
            SnipFn::AiShot => self.ai_shot_prompt.as_str(),
            SnipFn::AiVideo => self.ai_video_prompt.as_str(),
            _ => "",
        };
        render_prompt(f, raw, &self.target_language)
    }

    /// The hotkeys to bind, in row order: each function that is on and has one. A function that
    /// is off binds nothing.
    pub fn hotkeys(&self) -> Vec<(SnipFn, String)> {
        HOTKEYS
            .iter()
            .map(|(f, _)| *f)
            .filter(|f| self.enabled(*f) && !self.hotkey(*f).is_empty())
            .map(|f| (f, self.hotkey(f).to_owned()))
            .collect()
    }
}

/// The Commands rows matching `text`: one per function that is on.
fn rows(opts: &SnipOptions, text: &str) -> Vec<Item> {
    if text.trim().is_empty() {
        return Vec::new();
    }
    ROWS.iter()
        .filter(|(f, _, _)| opts.enabled(*f))
        .filter_map(|&(f, title, keywords)| {
            let score = std::iter::once(title)
                .chain(keywords.iter().copied())
                .filter_map(|k| keyword_score(text, k))
                .fold(0.0f32, f32::max);
            (score > 0.0).then(|| Item {
                id: ItemId(format!("snip:{}", f.id())),
                kind: ItemKind::Command,
                title: title.to_owned(),
                subtitle: "Snip".to_owned(),
                icon: None,
                score,
                source: "snip".to_owned(),
                actions: vec![ActionKind::Custom(format!("snip:{}", f.id()))],
                payload: serde_json::json!({ "hotkey": opts.hotkey(f) }),
            })
        })
        .collect()
}

fn field(key: &str, label: &str, help: &str, kind: FieldKind, default: serde_json::Value) -> Field {
    Field {
        key: key.into(),
        label: label.into(),
        help: help.into(),
        kind,
        default,
        restart: false,
    }
}

fn select(options: &[&str]) -> FieldKind {
    FieldKind::Select {
        options: options.iter().map(|o| (*o).to_owned()).collect(),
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
        "Hotkeys that copy text from the screen, take a screenshot, copy a colour or record the screen, all offline. Optional AI functions send text or images to your model."
    }
    fn default_enabled(&self) -> bool {
        true
    }
    fn modes(&self) -> &'static [Mode] {
        &[Mode::Command]
    }
    fn settings_schema(&self) -> SettingsSchema {
        const HOTKEY_HELP: &str = "Empty means no hotkey; the Commands row still works.";
        let hotkey = |f: SnipFn, default: &str| {
            field(
                &format!("{}_hotkey", f.id()),
                "Hotkey",
                HOTKEY_HELP,
                FieldKind::Text {
                    placeholder: "Alt+Shift+Key".into(),
                },
                serde_json::json!(default),
            )
        };
        let switch = |f: SnipFn, help: &str| {
            field(
                &format!("{}_enabled", f.id()),
                f.label(),
                help,
                FieldKind::Bool,
                serde_json::json!(!f.is_ai()),
            )
        };
        let prompt = |f: SnipFn| {
            field(
                &format!("{}_prompt", f.id()),
                "Prompt",
                "What the model is asked. {language} becomes the Translate into language. Empty means the default.",
                FieldKind::LongText {
                    placeholder: f.default_prompt().into(),
                },
                serde_json::json!(""),
            )
        };
        let [
            (_, text_key),
            (_, shot_key),
            (_, colour_key),
            (_, record_key),
            (_, ai_text_key),
            (_, ai_shot_key),
            (_, ai_video_key),
        ] = HOTKEYS;
        let fields = vec![
            switch(SnipFn::Text, "Reads the text in the area and copies it."),
            hotkey(SnipFn::Text, text_key),
            switch(
                SnipFn::Shot,
                "Copies the area as an image and saves it to the capture folder.",
            ),
            hotkey(SnipFn::Shot, shot_key),
            field(
                "shot_area",
                "Area",
                "Rectangle and window open the overlay (Tab switches between them). Screen takes the whole monitor at once. A window shot shows whatever covers the window.",
                select(&AREAS),
                serde_json::json!(AREAS[0]),
            ),
            field(
                "shot_format",
                "Image format",
                "WebP is saved lossless. The clipboard always gets the image itself.",
                select(&SHOT_FORMATS),
                serde_json::json!(SHOT_FORMATS[0]),
            ),
            field(
                "shot_quality",
                "JPEG quality",
                "1 to 100. Used only for JPEG.",
                FieldKind::Number {
                    min: 1.0,
                    max: 100.0,
                    step: 1.0,
                },
                serde_json::json!(DEFAULT_QUALITY),
            ),
            switch(SnipFn::Colour, "Copies the colour of the pixel you click."),
            hotkey(SnipFn::Colour, colour_key),
            field(
                "colour_format",
                "Colour format",
                "hex #1E90FF, rgb rgb(30, 144, 255) or oklch.",
                select(&COLOUR_FORMATS),
                serde_json::json!(COLOUR_FORMATS[0]),
            ),
            switch(
                SnipFn::Record,
                "Records the screen to the capture folder, with no length limit. Press the hotkey again or Esc to stop.",
            ),
            hotkey(SnipFn::Record, record_key),
            field(
                "record_area",
                "Area",
                "Rectangle and window open the overlay (Tab switches between them). Screen starts at once. A window recording shows only that window, even when something covers it.",
                select(&AREAS),
                serde_json::json!(AREAS[0]),
            ),
            field(
                "record_sound",
                "Sound",
                "mic is the default microphone, system is what your speakers play, both mixes them. Without the device the recording does not start.",
                select(&RECORD_SOUNDS),
                serde_json::json!(RECORD_SOUNDS[0]),
            ),
            field(
                "record_format",
                "Video format",
                "mp4 (H.264) plays everywhere. mp4-hevc is smaller but needs an HEVC encoder on this PC. wmv suits old players. The file is written while recording, so a crash keeps what was recorded.",
                select(&RECORD_FORMATS),
                serde_json::json!(RECORD_FORMATS[0]),
            ),
            switch(
                SnipFn::AiText,
                "Reads the text in the area on this PC, then sends that text and the prompt to the Text to AI model (Settings > Models). Nothing is sent until you run it; text that looks like a secret is never sent.",
            ),
            hotkey(SnipFn::AiText, ai_text_key),
            prompt(SnipFn::AiText),
            switch(
                SnipFn::AiShot,
                "Sends the image of the area, at full size, and the prompt to the Screenshot to AI model (Settings > Models). Nothing is sent until you run it; an image whose text looks like a secret is never sent.",
            ),
            hotkey(SnipFn::AiShot, ai_shot_key),
            prompt(SnipFn::AiShot),
            field(
                "ai_shot_area",
                "Area",
                "Rectangle and window open the overlay (Tab switches between them). Screen sends the whole monitor at once.",
                select(&AREAS),
                serde_json::json!(AREAS[0]),
            ),
            switch(
                SnipFn::AiVideo,
                "Records like Record, then sends the whole recording, as recorded, and the prompt to the Recording to AI model (Settings > Models). A video cannot be checked for secrets. Always saved as mp4 (H.264), whatever the Record format; sound follows Record. Nothing is sent until you stop the recording.",
            ),
            hotkey(SnipFn::AiVideo, ai_video_key),
            prompt(SnipFn::AiVideo),
            field(
                "ai_video_area",
                "Area",
                "Rectangle and window open the overlay (Tab switches between them). Screen starts at once.",
                select(&AREAS),
                serde_json::json!(AREAS[0]),
            ),
            field(
                "folder",
                "Capture folder",
                "Where screenshots and recordings are saved. Empty means your Pictures folder.",
                FieldKind::Path,
                serde_json::json!(""),
            ),
            field(
                "target_language",
                "Translate into",
                "Used by Translate (?=) and as {language} in the AI prompts.",
                select(&LANGUAGES),
                serde_json::json!(DEFAULT_LANGUAGE),
            ),
        ];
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
        let opts = CONFIG
            .lock()
            .as_ref()
            .map(|c| SnipOptions::from_config(&c.load()))
            .unwrap_or_default();
        rows(&opts, &input.text)
    }
    async fn execute(&self, _item: &Item, _action: Action) -> Result<Outcome, FeatureError> {
        // The shell runs snip rows itself (launch.rs); they need the screen and a window.
        Err(FeatureError::Other("unsupported action".into()))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn opts(toml: &str) -> SnipOptions {
        SnipOptions::from_table(&toml.parse().unwrap())
    }

    #[test]
    fn defaults_bind_four_hotkeys_all_on() {
        let o = SnipOptions::default();
        assert_eq!(
            o.hotkeys(),
            [
                (SnipFn::Text, "Alt+Shift+T".to_owned()),
                (SnipFn::Shot, "Alt+Shift+S".to_owned()),
                (SnipFn::Colour, "Alt+Shift+C".to_owned()),
                (SnipFn::Record, "Alt+Shift+R".to_owned()),
            ]
        );
        assert!(o.text_enabled && o.shot_enabled && o.colour_enabled && o.record_enabled);
        assert!(!o.ai_text_enabled && !o.ai_shot_enabled && !o.ai_video_enabled);
        assert_eq!(
            (o.ai_video_hotkey.as_str(), o.ai_video_area),
            ("", Area::Rectangle)
        );
        assert_eq!(o.prompt(SnipFn::AiVideo), "Describe this video.");
        assert!(SnipFn::AiVideo.records() && SnipFn::Record.records() && !SnipFn::Shot.records());
        assert_eq!(
            (o.ai_text_hotkey.as_str(), o.ai_shot_hotkey.as_str()),
            ("", "Alt+Shift+A")
        );
        assert_eq!(o.ai_shot_area, Area::Rectangle);
        assert_eq!(
            (o.ai_text_prompt.as_str(), o.ai_shot_prompt.as_str()),
            ("", "")
        );
        assert_eq!(o.record_area, Area::Rectangle);
        assert_eq!(
            (o.record_sound.as_str(), o.record_format.as_str()),
            ("none", "mp4")
        );
        assert_eq!(o.shot_area, Area::Rectangle);
        assert_eq!((o.shot_format.as_str(), o.shot_quality), ("png", 90));
        assert_eq!(o.colour_format, "hex");
        assert_eq!(o.folder, "");
        assert_eq!(o.target_language, "English");
        assert!(Snip.default_enabled());
        assert_eq!(LANGUAGES.len(), 48);
    }

    #[test]
    fn old_keys_load_and_yield_defaults() {
        let o = opts(
            "copy_hotkey = \"Ctrl+Alt+C\"\ntranslate_hotkey = \"Ctrl+Alt+T\"\n\
             ask_hotkey = \"Ctrl+Alt+A\"\ntext_only = true",
        );
        assert_eq!(o, SnipOptions::default());
    }

    #[test]
    fn a_function_that_is_off_binds_nothing() {
        let o = opts("shot_enabled = false\ncolour_hotkey = \"\"\nrecord_enabled = false");
        assert_eq!(o.hotkeys(), [(SnipFn::Text, "Alt+Shift+T".to_owned())]);
    }

    #[test]
    fn bad_values_fall_back() {
        let o = opts(
            "shot_area = \"moon\"\nshot_format = \"gif\"\nshot_quality = 400\n\
             colour_format = \"cmyk\"",
        );
        assert_eq!(o.shot_area, Area::Rectangle);
        assert_eq!(o.shot_format, "png");
        assert_eq!(o.shot_quality, 100);
        assert_eq!(o.colour_format, "hex");
        assert_eq!(opts("shot_quality = 0.4").shot_quality, 1);
        assert_eq!(opts("shot_area = \"screen\"").shot_area, Area::Screen);
        let r = opts("record_area = \"window\"\nrecord_sound = \"loud\"\nrecord_format = \"webm\"");
        assert_eq!(r.record_area, Area::Window);
        assert_eq!(
            (r.record_sound.as_str(), r.record_format.as_str()),
            ("none", "mp4")
        );
    }

    #[test]
    fn schema_defaults_and_options_agree() {
        let s = Snip.settings_schema();
        let mut table = toml::Table::new();
        for f in &s.fields {
            let v = match &f.default {
                serde_json::Value::Bool(b) => toml::Value::Boolean(*b),
                serde_json::Value::Number(n) => toml::Value::Integer(n.as_i64().unwrap()),
                serde_json::Value::String(t) => toml::Value::String(t.clone()),
                other => panic!("unexpected default {other}"),
            };
            table.insert(f.key.clone(), v);
        }
        assert!(crate::schema::validate(&s, &table).is_ok());
        assert_eq!(SnipOptions::from_table(&table), SnipOptions::default());
        let bad = |t: &str| crate::schema::validate(&s, &t.parse().unwrap()).is_err();
        assert!(bad("shot_format = \"gif\""));
        assert!(bad("shot_quality = 0"));
        assert!(bad("colour_format = \"cmyk\""));
        assert!(bad("target_language = \"Klingon\""));
        assert!(bad("text_enabled = \"yes\""));
        assert!(bad("record_format = \"webm\""));
        assert!(bad("record_sound = \"loud\""));
        assert!(bad("record_area = \"moon\""));
        assert!(bad("ai_text_prompt = 3"));
        let long = |n: usize, c: &str| format!("ai_shot_prompt = \"{}\"", c.repeat(n));
        assert!(bad(&long(crate::schema::MAX_LONG_TEXT + 1, "a")));
        assert!(!bad(&long(crate::schema::MAX_LONG_TEXT, "é")));
        let default = |k: &str| {
            s.fields
                .iter()
                .find(|f| f.key == k)
                .map(|f| f.default.clone())
        };
        assert_eq!(default("ai_text_enabled"), Some(serde_json::json!(false)));
        assert_eq!(default("ai_shot_enabled"), Some(serde_json::json!(false)));
        assert_eq!(default("ai_text_hotkey"), Some(serde_json::json!("")));
        assert_eq!(
            default("ai_shot_hotkey"),
            Some(serde_json::json!("Alt+Shift+A"))
        );
    }

    #[test]
    fn ai_functions_bind_only_once_switched_on() {
        let o = opts("ai_shot_enabled = true\nai_text_enabled = true\nai_video_enabled = true");
        let ai: Vec<_> = o.hotkeys().into_iter().filter(|(f, _)| f.is_ai()).collect();
        // Text to AI ships unbound and so does Recording to AI, so only Screenshot to AI holds a key.
        assert_eq!(ai, [(SnipFn::AiShot, "Alt+Shift+A".to_owned())]);
        let o = opts("ai_text_enabled = true\nai_text_hotkey = \"Alt+Shift+X\"");
        assert!(
            o.hotkeys()
                .contains(&(SnipFn::AiText, "Alt+Shift+X".to_owned()))
        );
    }

    #[test]
    fn prompts_render_the_language() {
        assert_eq!(
            render_prompt(SnipFn::AiText, "Into {language}: {language}", "French"),
            "Into French: French"
        );
        assert_eq!(
            render_prompt(SnipFn::AiText, "Summarise.", "French"),
            "Summarise."
        );
        assert_eq!(
            render_prompt(SnipFn::AiShot, "  ", "Hindi"),
            "Translate the text in this image into Hindi. Reply with only the translation."
        );
        let o = opts("target_language = \"German\"\nai_text_prompt = \"\"");
        assert_eq!(
            o.prompt(SnipFn::AiText),
            "Translate the following text into German. Reply with only the translation."
        );
    }

    #[test]
    fn rows_only_for_functions_that_are_on() {
        let titles = |o: &SnipOptions, q: &str| -> Vec<String> {
            rows(o, q).into_iter().map(|i| i.title).collect()
        };
        let all = SnipOptions::default();
        assert_eq!(
            titles(&all, "snip"),
            ["Copy text from the screen", "Take a screenshot"]
        );
        assert_eq!(titles(&all, "eyedropper"), ["Copy a colour"]);
        assert_eq!(titles(&all, "color"), ["Copy a colour"]);
        assert_eq!(titles(&all, "record"), ["Record the screen"]);
        // The AI functions are off by default, so they have no rows until switched on.
        assert!(titles(&all, "to ai").is_empty());
        let ai = opts("ai_shot_enabled = true");
        assert!(titles(&ai, "screenshot to ai").contains(&"Screenshot to AI".to_owned()));
        assert!(!titles(&ai, "text to ai").contains(&"Text to AI".to_owned()));
        assert!(titles(&all, "").is_empty());
        let off = opts("shot_enabled = false");
        assert_eq!(titles(&off, "snip"), ["Copy text from the screen"]);
        let item = &rows(&all, "screenshot")[0];
        assert_eq!(item.payload["hotkey"], "Alt+Shift+S");
        assert_eq!(
            item.actions.first().and_then(SnipFn::from_action),
            Some(SnipFn::Shot)
        );
        assert_eq!(
            SnipFn::from_action(&ActionKind::Custom("snip:ask".into())),
            None
        );
        assert_eq!(SnipFn::from_action(&ActionKind::Primary), None);
    }

    #[test]
    fn kind_serializes_by_id() {
        for f in ROWS.map(|r| r.0) {
            assert_eq!(serde_json::to_value(f).unwrap(), f.id());
        }
    }

    #[test]
    fn off_is_not_running() {
        Snip.stop();
        assert!(!is_running());
    }
}
