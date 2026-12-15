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
//! - `snip://start` `{ kind, width, height, scale }`: a capture is ready. `kind` is
//!   `"text" | "shot" | "colour"`; `width`/`height` in CSS px.
//! - `snip://error` `{ code, message }`: the capture failed (`"permission" | "capture" |
//!   "no_monitor"`). The window is shown anyway so the message can be toasted.
//!
//! Commands (allowed for the `snip` window only):
//! - `snip_session() -> { kind, width, height, scale }`: the current capture, for a freshly loaded
//!   page that missed `snip://start`. Errors: the capture error, `no_capture`.
//! - `snip_ocr(rect) -> { text, lines, words }`: Copy text also writes `text` to the clipboard.
//!   Errors: `no_text`, `no_language`, `ocr`, `clipboard`, `no_selection`, `no_capture`.
//! - `snip_colour(x, y) -> { hex: "#RRGGBB", rgb: [r, g, b] }`. Errors: `out_of_bounds`, `no_capture`.
//! - `snip_loupe(x, y) -> string[]`: 81 hex colours, the 9x9 pixels around the point, row by row;
//!   `""` outside the image. Errors: `no_capture`.
//! - `snip_copy_text(text) -> ()`: for the card's Copy and the colour hex. Errors: `clipboard`.
//! - `snip_copy_image(rect) -> ()`. Errors: `clipboard`, `no_selection`, `no_capture`.
//! - `snip_save_png(rect) -> string` (the saved path, `Pictures\<App>\snip-YYYYMMDD-HHMMSS[-N].png`).
//!   Errors: `save`, `no_selection`, `no_capture`.
//! - `snip_close() -> ()`: drops the capture, hides the overlay.
use crate::commands::blocking;
use crate::error::CommandError;
use crate::state::AppState;
use crate::window;
use ::snip::capture::Shot;
use ::snip::geometry::{Rect, selection_to_pixels};
use ::snip::{OcrError, SnipError, imaging};
use features::snip::{SnipFn, SnipOptions};
use image::RgbaImage;
use launcher_core::brand::APP_DISPLAY_NAME;
use parking_lot::Mutex;
use serde::{Deserialize, Serialize};
use std::sync::Arc;
use std::time::Duration;
use tauri::{
    AppHandle, Emitter, Manager, PhysicalPosition, PhysicalSize, WebviewUrl, WebviewWindowBuilder,
    WindowEvent,
};
use tauri_plugin_clipboard_manager::ClipboardExt;

/// Label of the overlay window.
pub const LABEL: &str = "snip";
/// Clipboard retries when another app holds it, 100 ms apart.
const CLIPBOARD_RETRIES: u32 = 5;

/// One capture, from the hotkey until `snip_close` (or the next capture).
struct Session {
    kind: SnipFn,
    shot: Result<Shot, CommandError>,
}

static SESSION: Mutex<Option<Session>> = Mutex::new(None);

/// Payload of `snip://start` and `snip_session`.
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Start {
    kind: SnipFn,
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

fn no_text() -> CommandError {
    CommandError::new(
        "no_text",
        "No text found in this area. Try a larger area or higher zoom.",
    )
}

fn start_payload(kind: SnipFn, shot: &Shot) -> Start {
    Start {
        kind,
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

/// The saved Snip options.
fn options(app: &AppHandle) -> SnipOptions {
    SnipOptions::from_config(&app.state::<Arc<AppState>>().config.load())
}

/// Captures the monitor under the cursor and opens the overlay for `kind`. A no-op while the Snip
/// feature or the function is off.
pub fn start(app: &AppHandle, kind: SnipFn) {
    if !features::snip::is_running() {
        tracing::info!("snip skipped: the feature is off");
        return;
    }
    if !options(app).enabled(kind) {
        tracing::info!(kind = kind.id(), "snip skipped: the function is off");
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
            .map(|s| start_payload(kind, s))
            .map_err(Clone::clone);
        *SESSION.lock() = Some(Session { kind, shot });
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

/// Drops the capture and hides the overlay.
pub fn close(app: &AppHandle) {
    *SESSION.lock() = None;
    hide(app);
}

/// Feature off: no capture, no overlay.
pub fn stop(app: &AppHandle) {
    close(app);
}

/// The current capture's start payload.
#[tauri::command]
pub async fn snip_session() -> Result<Start, CommandError> {
    let guard = SESSION.lock();
    let s = guard.as_ref().ok_or_else(no_capture)?;
    let shot = s.shot.as_ref().map_err(Clone::clone)?;
    Ok(start_payload(s.kind, shot))
}

/// Reads the text in `rect`; Copy text also copies it.
#[tauri::command]
pub async fn snip_ocr(app: AppHandle, rect: SelRect) -> Result<OcrResult, CommandError> {
    let copy = SESSION.lock().as_ref().map(|s| s.kind) == Some(SnipFn::Text);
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

/// Drops the capture and hides the overlay.
#[tauri::command]
pub fn snip_close(app: AppHandle) -> Result<(), CommandError> {
    close(&app);
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn hex_is_upper_case() {
        assert_eq!(hex([255, 8, 171]), "#FF08AB");
    }
}
