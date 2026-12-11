//! Snip: a hotkey (or a Commands row) captures the monitor under the cursor, keeps the pixels here,
//! and shows the transparent `snip` overlay window. The WebView never receives screen pixels: it
//! sends back a rectangle and Rust crops, reads, copies or sends it.
//!
//! # Front-end contract (`snip.html`, window label `snip`)
//!
//! Rectangles and points are CSS px relative to the overlay's top-left (= the captured monitor's
//! top-left). `Rect = { x: number, y: number, w: number, h: number }`. Every command fails with
//! `{ code, message }`; `message` is the copy to show.
//!
//! Events (emitted to the `snip` window only):
//! - `snip://start` `{ mode, width, height, scale }`: a capture is ready. `mode` is
//!   `"copy" | "translate" | "ask" | "colour" | "image"`; `width`/`height` in CSS px.
//! - `snip://error` `{ code, message }`: the capture failed (`"permission" | "capture" |
//!   "no_monitor"`). The window is shown anyway so the message can be toasted.
//!
//! Event to the launcher window:
//! - `ask://attachment` `{ width, height, lines, preview, blocked, reason, unchecked }`: the bar
//!   opens in Ask with a snip attached (`width`/`height` in image px, `preview` at most 2000 chars,
//!   empty when `blocked`; `unchecked` when OCR failed, so no secret check ran). The next
//!   `ask_stream` consumes it, sent or refused, and sends it only with `snip: true`.
//!
//! Commands (allowed for the `snip` window only, except `ask_clear_attachment`, launcher only):
//! - `snip_session() -> { mode, width, height, scale }`: the current capture, for a freshly loaded
//!   page that missed `snip://start`. Errors: the capture error, `no_capture`.
//! - `snip_ocr(rect) -> { text, lines, words }`: Copy mode also writes `text` to the clipboard.
//!   Errors: `no_text`, `no_language`, `ocr`, `clipboard`, `no_selection`, `no_capture`.
//! - `snip_translate(rect, force: bool) -> { source, sourceLanguage, target, strict, conversational,
//!   provider, model, textOnly }`: `source` is the checked OCR text, else the model's transcription.
//!   `model` is empty after a fallback. Errors: `protected` (black crop, retry with `force: true`),
//!   `unchecked` (OCR failed so no secret check ran, retry with `force: true`), `no_provider`,
//!   `offline`, `provider`, `secret_blocked`, `cancelled`, `no_text` (text-only), `no_language`,
//!   `ocr`, `no_selection`, `no_capture`.
//! - `snip_ask(rect) -> ()`: stores the attachment, drops the capture, shows the bar, emits
//!   `ask://attachment`. Errors: `mode_disabled` (Ask is off), `no_selection`, `no_capture`,
//!   `encode`.
//! - `snip_colour(x, y) -> { hex: "#RRGGBB", rgb: [r, g, b] }`. Errors: `out_of_bounds`, `no_capture`.
//! - `snip_loupe(x, y) -> string[]`: 81 hex colours, the 9x9 pixels around the point, row by row;
//!   `""` outside the image. Errors: `no_capture`.
//! - `snip_copy_text(text) -> ()`: for the card's Copy and the colour hex. Errors: `clipboard`.
//! - `snip_copy_image(rect) -> ()`. Errors: `clipboard`, `no_selection`, `no_capture`.
//! - `snip_save_png(rect) -> string` (the saved path, `Pictures\<App>\snip-YYYYMMDD-HHMMSS[-N].png`).
//!   Errors: `save`, `no_selection`, `no_capture`.
//! - `snip_close() -> ()`: cancels a running translation, drops the capture, hides the overlay.
//! - `ask_clear_attachment() -> ()`: removes a stored attachment.
use crate::commands::blocking;
use crate::error::CommandError;
use crate::state::AppState;
use crate::window;
use ::snip::capture::Shot;
use ::snip::geometry::{Rect, selection_to_pixels};
use ::snip::{OcrError, SnipError, imaging};
use base64::Engine;
use base64::engine::general_purpose::STANDARD;
use features::snip::{SnipMode, SnipOptions};
use futures::{Stream, StreamExt};
use image::RgbaImage;
use launcher_core::brand::APP_DISPLAY_NAME;
use parking_lot::Mutex;
use providers::hub::HubEvent;
use providers::{Message, PngImage, Request};
use serde::{Deserialize, Serialize};
use std::sync::Arc;
use std::time::Duration;
use tauri::{
    AppHandle, Emitter, Manager, PhysicalPosition, PhysicalSize, State, WebviewUrl,
    WebviewWindowBuilder, WindowEvent,
};
use tauri_plugin_clipboard_manager::ClipboardExt;
use tokio_util::sync::CancellationToken;

/// Label of the overlay window.
pub const LABEL: &str = "snip";
/// Clipboard retries when another app holds it, 100 ms apart.
const CLIPBOARD_RETRIES: u32 = 5;
/// Output cap for a translation: two renderings of a screenful of text.
const TRANSLATE_MAX_TOKENS: u32 = 4096;

/// One capture, from the hotkey until `snip_close` (or the next capture).
struct Session {
    mode: SnipMode,
    shot: Result<Shot, CommandError>,
    /// Cancels a translation in flight.
    cancel: CancellationToken,
}

static SESSION: Mutex<Option<Session>> = Mutex::new(None);

/// A snip waiting for the next Ask.
pub(crate) struct Attachment {
    png_b64: String,
    text: String,
}

static ATTACHMENT: Mutex<Option<Attachment>> = Mutex::new(None);

/// Payload of `snip://start` and `snip_session`.
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Start {
    mode: SnipMode,
    width: f64,
    height: f64,
    scale: f64,
}

/// A selection in CSS px.
#[derive(Debug, Deserialize)]
pub struct SelRect {
    x: f64,
    y: f64,
    w: f64,
    h: f64,
}

/// Result of `snip_ocr`.
#[derive(Debug, Serialize)]
pub struct OcrResult {
    text: String,
    lines: usize,
    words: usize,
}

/// Result of `snip_translate`.
#[derive(Debug, Default, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct TranslateResult {
    /// The text read from the image (already secret-checked), else the model's transcription.
    source: String,
    /// The language the snip is written in, as named by the model; empty if unknown.
    source_language: String,
    /// The language translated into.
    target: String,
    strict: String,
    conversational: String,
    provider: String,
    model: String,
    text_only: bool,
}

/// Payload of `ask://attachment`.
#[derive(Debug, Clone, Serialize)]
pub struct AttachmentEvent {
    width: u32,
    height: u32,
    lines: usize,
    preview: String,
    blocked: bool,
    reason: Option<String>,
    /// OCR failed, so the image went unchecked for secrets; the bar asks for a second Enter.
    unchecked: bool,
}

/// Result of `snip_colour`.
#[derive(Debug, Serialize)]
pub struct Colour {
    hex: String,
    rgb: [u8; 3],
}

fn no_capture() -> CommandError {
    CommandError::new("no_capture", "The snip was closed. Snip again.")
}

fn capture_error(e: SnipError) -> CommandError {
    match e {
        SnipError::PermissionDenied => CommandError::new(
            "permission",
            format!(
                "Windows blocked the screen capture. Check Settings > Privacy & security > Screen capture for {APP_DISPLAY_NAME}."
            ),
        ),
        SnipError::NoMonitor => CommandError::new("no_monitor", e.to_string()),
        SnipError::Encode(_) => CommandError::new("encode", e.to_string()),
        other => CommandError::new("capture", other.to_string()),
    }
}

fn ocr_error(e: OcrError) -> CommandError {
    match e {
        OcrError::NoLanguage => CommandError::new(
            "no_language",
            "Windows has no text-recognition language. Add one in Settings > Time & language > Language & region.",
        ),
        other => CommandError::new("ocr", other.to_string()),
    }
}

fn unchecked() -> CommandError {
    CommandError::new(
        "unchecked",
        "The text in this area could not be read, so it was not checked for secrets. Send it only if it holds none.",
    )
}

fn no_text() -> CommandError {
    CommandError::new(
        "no_text",
        "No text found in this area. Try a larger area or higher zoom.",
    )
}

/// Maps a hub failure to `no_provider`, `offline` or `provider`. `all_failed` reports the last
/// provider's reason instead of the generic "every provider failed".
pub(crate) fn hub_error(code: &str, message: &str, last_reason: Option<&str>) -> CommandError {
    if code == "no_provider" {
        return CommandError::new(
            "no_provider",
            format!(
                "Translate needs an AI provider. {APP_DISPLAY_NAME} sends nothing until you add one."
            ),
        );
    }
    let why = if code == "all_failed" {
        last_reason.unwrap_or(message)
    } else {
        message
    };
    if why.starts_with("network error") {
        CommandError::new(
            "offline",
            "You're offline. The snip was not sent. Copy text still works offline.",
        )
    } else {
        CommandError::new("provider", why)
    }
}

fn start_payload(mode: SnipMode, shot: &Shot) -> Start {
    Start {
        mode,
        width: f64::from(shot.size.0) / shot.scale,
        height: f64::from(shot.size.1) / shot.scale,
        scale: shot.scale,
    }
}

/// Runs `f` on the current capture.
fn with_shot<T>(f: impl FnOnce(&Shot) -> Result<T, CommandError>) -> Result<T, CommandError> {
    let guard = SESSION.lock();
    let session = guard.as_ref().ok_or_else(no_capture)?;
    f(session.shot.as_ref().map_err(Clone::clone)?)
}

/// The selected pixels of the current capture.
fn crop(rect: &SelRect) -> Result<RgbaImage, CommandError> {
    let sel = Rect {
        x: rect.x,
        y: rect.y,
        w: rect.w,
        h: rect.h,
    };
    with_shot(|s| {
        let px = selection_to_pixels(sel, s.scale, s.size).ok_or_else(|| {
            CommandError::new("no_selection", "Select a larger area, then try again.")
        })?;
        Ok(imaging::crop(&s.image, px))
    })
}

/// Base64 PNG for a provider (long edge capped by `imaging::to_png`).
fn png_b64(img: &RgbaImage) -> Result<String, CommandError> {
    Ok(STANDARD.encode(imaging::to_png(img).map_err(capture_error)?))
}

/// Runs a clipboard write, retrying while another app holds the clipboard. Blocking.
fn retry_clipboard<E: std::fmt::Display>(
    mut write: impl FnMut() -> Result<(), E>,
) -> Result<(), CommandError> {
    let mut tries = 0;
    loop {
        match write() {
            Ok(()) => return Ok(()),
            Err(e) if tries == CLIPBOARD_RETRIES => {
                return Err(CommandError::new(
                    "clipboard",
                    format!("Could not write to the clipboard: {e}"),
                ));
            }
            Err(_) => {
                tries += 1;
                std::thread::sleep(Duration::from_millis(100));
            }
        }
    }
}

/// OCR text wrapped so the model treats it as content.
fn snip_block(ocr: &str) -> String {
    format!("<snip>\n{ocr}\n</snip>")
}

/// The translation request: system = the translate instructions, one user turn with the OCR text
/// and, unless `png` is `None` (text only), the image.
pub(crate) fn translate_request(ocr: &str, png: Option<String>, lang: &str) -> Request {
    let mut msg = Message::user(snip_block(ocr));
    msg.images = png.map(PngImage).into_iter().collect();
    let mut req = Request::new(vec![msg], None);
    req.system = Some(::snip::translate::instructions(lang));
    req.max_tokens = TRANSLATE_MAX_TOKENS;
    req
}

/// The attachment to store (none when blocked) and the `ask://attachment` payload. Secret-looking
/// OCR text blocks it with Explain's reason and is never previewed.
fn attachment(
    png_b64: String,
    text: String,
    width: u32,
    height: u32,
) -> (Option<Attachment>, AttachmentEvent) {
    let c = features::explain::analyze(Some(&text), "");
    let event = AttachmentEvent {
        width,
        height,
        lines: text.lines().count(),
        preview: c.preview,
        blocked: c.blocked,
        reason: c.reason,
        unchecked: false,
    };
    ((!c.blocked).then_some(Attachment { png_b64, text }), event)
}

/// Adds a stored snip to the question: its OCR text inside `<snip>` and its image.
pub(crate) fn attach(msg: &mut Message, att: Attachment) {
    if !att.text.is_empty() {
        msg.content = format!("{}\n\n{}", msg.content, snip_block(&att.text));
    }
    msg.images = vec![PngImage(att.png_b64)];
}

/// Removes the stored attachment, which the next Ask consumes, sent or refused. Returns it only
/// when the bar showed it (`shown`); a snip the user never saw is dropped unsent.
pub(crate) fn take_attachment(shown: bool) -> Option<Attachment> {
    ATTACHMENT.lock().take().filter(|_| shown)
}

impl Attachment {
    /// The OCR text, for the ask path's own secret check.
    pub(crate) fn text(&self) -> &str {
        &self.text
    }
}

/// Captures the monitor under the cursor and opens the overlay in `mode`. A no-op while the Snip
/// feature is off.
pub fn start(app: &AppHandle, mode: SnipMode) {
    if !features::snip::is_running() {
        tracing::info!("snip skipped: the feature is off");
        return;
    }
    let app = app.clone();
    tauri::async_runtime::spawn(async move {
        let (x, y) = app
            .cursor_position()
            .map_or((0, 0), |p| (p.x.round() as i32, p.y.round() as i32));
        let shot = tauri::async_runtime::spawn_blocking(move || {
            ::snip::capture::capture_at(x, y).map_err(capture_error)
        })
        .await
        .unwrap_or_else(|e| {
            Err(CommandError::new(
                "capture",
                format!("capture task failed: {e}"),
            ))
        });
        let bounds = match &shot {
            Ok(s) => Some((s.origin, s.size)),
            Err(_) => window::monitor_at(&app, f64::from(x), f64::from(y))
                .ok()
                .flatten()
                .map(|m| {
                    (
                        (m.position().x, m.position().y),
                        (m.size().width, m.size().height),
                    )
                }),
        };
        let event = shot
            .as_ref()
            .map(|s| start_payload(mode, s))
            .map_err(Clone::clone);
        let old = SESSION.lock().replace(Session {
            mode,
            shot,
            cancel: CancellationToken::new(),
        });
        if let Some(old) = old {
            old.cancel.cancel();
        }
        if let Err(err) = open_window(&app, bounds) {
            tracing::warn!(%err, "snip window failed");
        }
        let sent = match event {
            Ok(start) => app.emit_to(LABEL, "snip://start", start),
            Err(err) => {
                tracing::warn!(code = %err.code, "snip capture failed");
                app.emit_to(LABEL, "snip://error", err)
            }
        };
        if let Err(err) = sent {
            tracing::warn!(%err, "emit failed");
        }
    });
}

/// Creates or reuses the overlay, covers `bounds` (physical origin and size), shows and focuses it.
fn open_window(app: &AppHandle, bounds: Option<((i32, i32), (u32, u32))>) -> tauri::Result<()> {
    let win = match app.get_webview_window(LABEL) {
        Some(w) => w,
        None => {
            let builder =
                WebviewWindowBuilder::new(app, LABEL, WebviewUrl::App("snip.html".into()))
                    .title("Snip")
                    .decorations(false)
                    .transparent(true)
                    .always_on_top(true)
                    .skip_taskbar(true)
                    .shadow(false)
                    .resizable(false)
                    .visible(false);
            #[cfg(feature = "e2e")]
            let builder = builder.additional_browser_args(window::E2E_BROWSER_ARGS);
            let w = builder.build()?;
            let handle = app.clone();
            w.on_window_event(move |event| {
                if let WindowEvent::CloseRequested { api, .. } = event {
                    api.prevent_close();
                    close(&handle);
                }
            });
            w
        }
    };
    if let Some(((x, y), (w, h))) = bounds {
        window::set_bounds(&win, PhysicalPosition::new(x, y), PhysicalSize::new(w, h))?;
    }
    win.show()?;
    win.set_focus()
}

fn hide(app: &AppHandle) {
    if let Some(w) = app.get_webview_window(LABEL)
        && let Err(err) = w.hide()
    {
        tracing::warn!(%err, "snip hide failed");
    }
}

/// Drops the capture and cancels a translation in flight.
fn end_session() {
    if let Some(old) = SESSION.lock().take() {
        old.cancel.cancel();
    }
}

/// Ends the capture and hides the overlay.
pub fn close(app: &AppHandle) {
    end_session();
    hide(app);
}

/// Feature off: no capture, no attachment, no overlay.
pub fn stop(app: &AppHandle) {
    close(app);
    *ATTACHMENT.lock() = None;
}

/// The current capture's start payload.
#[tauri::command]
pub async fn snip_session() -> Result<Start, CommandError> {
    let guard = SESSION.lock();
    let s = guard.as_ref().ok_or_else(no_capture)?;
    let shot = s.shot.as_ref().map_err(Clone::clone)?;
    Ok(start_payload(s.mode, shot))
}

/// Reads the text in `rect`; Copy mode also copies it.
#[tauri::command]
pub async fn snip_ocr(app: AppHandle, rect: SelRect) -> Result<OcrResult, CommandError> {
    let copy = SESSION.lock().as_ref().map(|s| s.mode) == Some(SnipMode::Copy);
    blocking(move || {
        let img = crop(&rect)?;
        let text = ::snip::ocr::read_text(&img).map_err(ocr_error)?;
        if text.is_empty() {
            return Err(no_text());
        }
        if copy {
            retry_clipboard(|| app.clipboard().write_text(text.as_str()))?;
        }
        Ok(OcrResult {
            text: text.as_str().to_owned(),
            lines: text.line_count(),
            words: text.word_count(),
        })
    })
    .await
}

/// Translates `rect` through the provider hub (same order, fallback and keys as Ask).
#[tauri::command]
pub async fn snip_translate(
    state: State<'_, Arc<AppState>>,
    rect: SelRect,
    force: bool,
) -> Result<TranslateResult, CommandError> {
    let opts = SnipOptions::from_config(&state.config.load());
    let hub = state.ctx.providers.load_full();
    if hub.is_empty() {
        return Err(hub_error("no_provider", "", None));
    }
    let cancel = SESSION
        .lock()
        .as_ref()
        .map(|s| s.cancel.clone())
        .ok_or_else(no_capture)?;
    let text_only = opts.text_only;
    let (ocr, png) = blocking(move || {
        let img = crop(&rect)?;
        if !force && imaging::is_mostly_black(&img) {
            return Err(CommandError::new(
                "protected",
                "This area captured as black, which protected video does. Pause it or use a screenshot.",
            ));
        }
        let png = if text_only { None } else { Some(png_b64(&img)?) };
        // With the image attached the model can read what OCR could not (another script, no language),
        // but then nothing checked it for secrets: only with `force`.
        let ocr = match ::snip::ocr::read_text(&img) {
            Ok(t) => t.as_str().to_owned(),
            Err(e) if png.is_some() && force => {
                tracing::debug!(%e, "translate: OCR failed, sending the image only");
                String::new()
            }
            Err(_) if png.is_some() => return Err(unchecked()),
            Err(e) => return Err(ocr_error(e)),
        };
        if png.is_none() && ocr.is_empty() {
            return Err(no_text());
        }
        Ok((ocr, png))
    })
    .await?;
    if let Some(reason) = features::explain::analyze(Some(&ocr), "").reason {
        return Err(CommandError::new("secret_blocked", reason));
    }
    let events = hub.ask(translate_request(&ocr, png, &opts.target_language), cancel);
    run_translate(events, ocr, opts.target_language, text_only).await
}

/// Drives a translate request's hub events to the end and parses the reply; shared by Snip and
/// typed-text Translate. `source` is the checked text sent (empty when only the image went), so
/// the model's transcription fills it. Errors: `no_provider`, `offline`, `provider`, `cancelled`.
pub(crate) async fn run_translate(
    mut events: impl Stream<Item = HubEvent> + Unpin,
    source: String,
    target: String,
    text_only: bool,
) -> Result<TranslateResult, CommandError> {
    let mut out = TranslateResult {
        source,
        target,
        text_only,
        ..TranslateResult::default()
    };
    let (mut reply, mut last_reason, mut done) = (String::new(), None, false);
    while let Some(ev) = events.next().await {
        match ev {
            HubEvent::Started { provider, model } => (out.provider, out.model) = (provider, model),
            HubEvent::Fallback { to, reason, .. } => {
                (out.provider, out.model) = (to, String::new());
                last_reason = Some(reason);
            }
            HubEvent::TextOnly { .. } => out.text_only = true,
            HubEvent::Thinking => {}
            HubEvent::Delta { text } => reply.push_str(&text),
            HubEvent::Done { provider } => {
                out.provider = provider;
                done = true;
            }
            HubEvent::Error { code, message } => {
                return Err(hub_error(&code, &message, last_reason.as_deref()));
            }
        }
    }
    if !done {
        return Err(CommandError::new(
            "cancelled",
            "The translation was stopped.",
        ));
    }
    let t = ::snip::translate::parse_translation(&reply);
    (out.strict, out.conversational) = (t.strict, t.conversational);
    out.source_language = t.source_language;
    if out.source.is_empty() {
        out.source = t.original;
    }
    Ok(out)
}

/// Attaches `rect` to the next Ask and opens the bar. Refused with `mode_disabled` while Ask is off.
#[tauri::command]
pub async fn snip_ask(
    app: AppHandle,
    state: State<'_, Arc<AppState>>,
    rect: SelRect,
) -> Result<(), CommandError> {
    crate::commands::ask::check_enabled(state.config.load().modes.query.enabled)?;
    let (att, event) = blocking(move || {
        let img = crop(&rect)?;
        let (text, unchecked) = match ::snip::ocr::read_text(&img) {
            Ok(t) => (t.as_str().to_owned(), false),
            Err(e) => {
                tracing::debug!(%e, "ask: OCR failed, attaching the image unchecked");
                (String::new(), true)
            }
        };
        let (w, h) = img.dimensions();
        let (att, mut event) = attachment(png_b64(&img)?, text, w, h);
        event.unchecked = unchecked;
        Ok((att, event))
    })
    .await?;
    *ATTACHMENT.lock() = att;
    // The overlay hides itself (snip_close) after painting empty, so no stale frame is kept.
    end_session();
    window::show(&app, "snip");
    if let Err(err) = app.emit_to(window::LABEL, "ask://attachment", event) {
        tracing::warn!(%err, "emit failed");
    }
    Ok(())
}

/// Hex of a colour.
fn hex([r, g, b]: [u8; 3]) -> String {
    format!("#{r:02X}{g:02X}{b:02X}")
}

/// The image pixel under a CSS point.
fn pixel_at(shot: &Shot, x: f64, y: f64) -> Option<(u32, u32)> {
    let (px, py) = ((x * shot.scale).floor(), (y * shot.scale).floor());
    (px >= 0.0 && py >= 0.0 && px.is_finite() && py.is_finite()).then_some((px as u32, py as u32))
}

/// The colour under the CSS point `(x, y)`.
#[tauri::command]
pub async fn snip_colour(x: f64, y: f64) -> Result<Colour, CommandError> {
    with_shot(|s| {
        pixel_at(s, x, y)
            .and_then(|(px, py)| imaging::pixel(&s.image, px, py))
            .map(|rgb| Colour { hex: hex(rgb), rgb })
            .ok_or_else(|| CommandError::new("out_of_bounds", "That point is off the snip."))
    })
}

/// The 9x9 pixels around the CSS point `(x, y)`, row by row; `""` outside the image.
#[tauri::command]
pub async fn snip_loupe(x: f64, y: f64) -> Result<Vec<String>, CommandError> {
    with_shot(|s| {
        let centre = pixel_at(s, x, y);
        let mut out = Vec::with_capacity(81);
        for dy in -4i32..=4 {
            for dx in -4i32..=4 {
                let rgb = centre.and_then(|(cx, cy)| {
                    imaging::pixel(
                        &s.image,
                        cx.checked_add_signed(dx)?,
                        cy.checked_add_signed(dy)?,
                    )
                });
                out.push(rgb.map(hex).unwrap_or_default());
            }
        }
        Ok(out)
    })
}

/// Copies text the user sees on the card (a result, a colour hex).
#[tauri::command]
pub async fn snip_copy_text(app: AppHandle, text: String) -> Result<(), CommandError> {
    blocking(move || retry_clipboard(|| app.clipboard().write_text(text.as_str()))).await
}

/// Copies the selected pixels as an image.
#[tauri::command]
pub async fn snip_copy_image(app: AppHandle, rect: SelRect) -> Result<(), CommandError> {
    blocking(move || {
        let img = crop(&rect)?;
        let (w, h) = img.dimensions();
        let image = tauri::image::Image::new(img.as_raw(), w, h);
        retry_clipboard(|| app.clipboard().write_image(&image))
    })
    .await
}

/// Saves the selected pixels at full resolution to `Pictures\<App>\snip-YYYYMMDD-HHMMSS[-N].png`.
#[tauri::command]
pub async fn snip_save_png(app: AppHandle, rect: SelRect) -> Result<String, CommandError> {
    blocking(move || {
        fn save(e: impl std::fmt::Display) -> CommandError {
            CommandError::new("save", format!("Could not save the PNG: {e}"))
        }
        let img = crop(&rect)?;
        let dir = app
            .path()
            .picture_dir()
            .map_err(save)?
            .join(APP_DISPLAY_NAME);
        std::fs::create_dir_all(&dir).map_err(save)?;
        let stamp = chrono::Local::now().format("%Y%m%d-%H%M%S").to_string();
        // create_new never overwrites: a second save in the same second gets -1, -2...
        let (path, file) = (0..100)
            .find_map(|i| {
                let name = match i {
                    0 => format!("snip-{stamp}.png"),
                    _ => format!("snip-{stamp}-{i}.png"),
                };
                let path = dir.join(name);
                match std::fs::OpenOptions::new()
                    .write(true)
                    .create_new(true)
                    .open(&path)
                {
                    Ok(f) => Some(Ok((path, f))),
                    Err(e) if e.kind() == std::io::ErrorKind::AlreadyExists => None,
                    Err(e) => Some(Err(save(e))),
                }
            })
            .ok_or_else(|| save("too many snips saved this second"))??;
        if let Err(e) = img.write_to(&mut std::io::BufWriter::new(file), image::ImageFormat::Png) {
            if let Err(rm) = std::fs::remove_file(&path) {
                tracing::warn!(%rm, "removing a partial PNG failed");
            }
            return Err(save(e));
        }
        Ok(path.to_string_lossy().into_owned())
    })
    .await
}

/// Cancels a translation, drops the capture and hides the overlay.
#[tauri::command]
pub fn snip_close(app: AppHandle) -> Result<(), CommandError> {
    close(&app);
    Ok(())
}

/// Removes the snip attached to the next Ask.
#[tauri::command]
pub fn ask_clear_attachment() -> Result<(), CommandError> {
    *ATTACHMENT.lock() = None;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn translate_request_text_only_has_no_image() {
        let r = translate_request("Hola", None, "English");
        assert!(r.messages[0].images.is_empty());
        assert_eq!(r.messages[0].content, "<snip>\nHola\n</snip>");
        assert_eq!(
            r.system.as_deref(),
            Some(::snip::translate::instructions("English").as_str())
        );
    }

    #[test]
    fn translate_request_carries_the_image() {
        let r = translate_request("Hola", Some("iVBOR".into()), "German");
        assert_eq!(r.messages.len(), 1);
        assert_eq!(r.messages[0].images, vec![PngImage("iVBOR".into())]);
        assert!(r.system.unwrap_or_default().contains("German"));
    }

    #[test]
    fn secret_ocr_blocks_the_attachment() {
        let key = concat!(
            "sk-a",
            "nt-api03-abcdefghijklmnopqrstuvwxyz0123456789ABCDEF"
        );
        let (att, ev) = attachment("png".into(), format!("token: {key}"), 10, 20);
        assert!(att.is_none());
        assert!(ev.blocked && ev.preview.is_empty() && ev.reason.is_some());
    }

    #[test]
    fn attachment_adds_text_and_image_to_the_question() {
        let (att, ev) = attachment("png".into(), "line one\nline two".into(), 10, 20);
        assert!(!ev.blocked);
        assert_eq!((ev.width, ev.height, ev.lines), (10, 20, 2));
        let mut msg = Message::user("What is this?");
        attach(&mut msg, att.expect("not blocked"));
        assert_eq!(
            msg.content,
            "What is this?\n\n<snip>\nline one\nline two\n</snip>"
        );
        assert_eq!(msg.images, vec![PngImage("png".into())]);
    }

    #[test]
    fn an_unshown_snip_is_dropped_unsent() {
        let stored = || {
            let (att, _) = attachment("png".into(), String::new(), 10, 20);
            *ATTACHMENT.lock() = att;
        };
        stored();
        assert!(take_attachment(false).is_none());
        assert!(ATTACHMENT.lock().is_none());
        stored();
        assert!(take_attachment(true).is_some());
        assert!(ATTACHMENT.lock().is_none());
    }

    #[test]
    fn hub_errors_map_to_codes() {
        assert_eq!(hub_error("no_provider", "x", None).code, "no_provider");
        assert_eq!(
            hub_error(
                "all_failed",
                "every provider failed",
                Some("network error: dns")
            )
            .code,
            "offline"
        );
        let e = hub_error("provider_error", "server returned HTTP 401", None);
        assert_eq!(
            (e.code.as_str(), e.message.as_str()),
            ("provider", "server returned HTTP 401")
        );
    }

    fn started(provider: &str, model: &str) -> HubEvent {
        HubEvent::Started {
            provider: provider.into(),
            model: model.into(),
        }
    }

    async fn run(events: Vec<HubEvent>) -> Result<TranslateResult, CommandError> {
        run_translate(
            futures::stream::iter(events),
            String::new(),
            "English".into(),
            false,
        )
        .await
    }

    #[tokio::test]
    async fn the_shared_loop_parses_a_finished_reply() {
        let reply = r#"{"original":"hola","source_language":"Spanish","strict":"hello","conversational":"hi"}"#;
        let r = run(vec![
            started("a", "m1"),
            HubEvent::Delta { text: reply.into() },
            HubEvent::Done {
                provider: "a".into(),
            },
        ])
        .await
        .expect("done");
        assert_eq!(
            (r.strict.as_str(), r.conversational.as_str()),
            ("hello", "hi")
        );
        assert_eq!(
            (r.source.as_str(), r.source_language.as_str()),
            ("hola", "Spanish")
        );
        assert_eq!(
            (r.provider.as_str(), r.model.as_str(), r.target.as_str()),
            ("a", "m1", "English")
        );
    }

    #[tokio::test]
    async fn the_shared_loop_follows_a_fallback_and_maps_errors() {
        let r = run(vec![
            started("a", "m1"),
            HubEvent::Fallback {
                from: "a".into(),
                to: "b".into(),
                reason: "HTTP 500".into(),
            },
            HubEvent::Delta { text: "ok".into() },
            HubEvent::Done {
                provider: "b".into(),
            },
        ])
        .await
        .expect("done");
        assert_eq!((r.provider.as_str(), r.model.as_str()), ("b", ""));
        let e = run(vec![HubEvent::Error {
            code: "all_failed".into(),
            message: "every provider failed".into(),
        }])
        .await
        .expect_err("error");
        assert_eq!(e.code, "provider");
        let e = run(vec![started("a", "m1")]).await.expect_err("no done");
        assert_eq!(e.code, "cancelled");
    }

    #[test]
    fn hex_is_upper_case() {
        assert_eq!(hex([255, 8, 171]), "#FF08AB");
    }
}
