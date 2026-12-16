//! Snip: a hotkey (or a Commands row) captures the monitor under the cursor, keeps the pixels here,
//! and shows the transparent `snip` overlay window. The WebView never receives screen pixels: it
//! sends back a rectangle (or a window index) and Rust crops, reads, copies and saves it.
//! Screenshot with the area `screen` skips the overlay: it saves at once and reports through a
//! notification.
//!
//! # Front-end contract (`snip.html`, window label `snip`)
//!
//! Rectangles and points are CSS px relative to the overlay's top-left (= the captured monitor's
//! top-left). `Rect = { x: number, y: number, w: number, h: number }`. Every command fails with
//! `{ code, message }`; `message` is the copy to show.
//!
//! Events (emitted to the `snip` window only):
//! - `snip://start` `Start`: a capture is ready. `Start = { kind, area, width, height, scale,
//!   colourFormat, windows }`: `kind` is `"text" | "shot" | "colour" | "record"`; `area` is
//!   `"rectangle" | "window" | "screen"`, the area to start with; `width`/`height` in CSS px;
//!   `colourFormat` is `"hex" | "rgb" | "oklch"`; `windows` is `Rect[]`, the capturable windows
//!   front first, clipped to the monitor (empty for `colour`).
//! - `snip://error` `{ code, message }`: the capture failed (`"permission" | "capture" |
//!   "no_monitor"`). The window is shown anyway so the message can be toasted.
//!
//! Commands (allowed for the `snip` window only):
//! - `snip_session() -> Start`: the current capture, for a freshly loaded page that missed
//!   `snip://start`. Errors: the capture error, `no_capture`.
//! - `snip_text(rect) -> { text, lines, words }`: reads the text and copies it.
//!   Errors: `no_text`, `no_language`, `ocr`, `clipboard`, `no_selection`, `no_capture`.
//! - `snip_shot(target) -> { path, width, height }`: copies the image and saves it to the capture
//!   folder (`shot-YYYYMMDD-HHMMSS[-N].<ext>`, the format from Settings). `target` is
//!   `{ rect: Rect }`, `{ window: number }` (an index into `windows`) or `"screen"`.
//!   Errors: `save`, `encode`, `clipboard`, `invalid_folder`, `no_selection`, `no_capture`.
//! - `snip_colour(x, y) -> { hex: "#RRGGBB", rgb: [r, g, b] }`. Errors: `out_of_bounds`, `no_capture`.
//! - `snip_loupe(x, y) -> string[]`: 81 hex colours, the 9x9 pixels around the point, row by row;
//!   `""` outside the image. Errors: `no_capture`.
//! - `snip_copy_text(text) -> ()`: for the colour value and the card's Copy. Errors: `clipboard`.
//! - `snip_record_start(target) -> ()` (in `recording.rs`): hides the overlay and starts
//!   recording `target` (as for `snip_shot`) to `rec-YYYYMMDD-HHMMSS[-N].<ext>`; on success the
//!   capture is dropped, on failure the overlay comes back. Errors: `no_audio_device`, `hevc`,
//!   `unsupported`, `record`, `save`, `recording`, `invalid_folder`, `no_selection`, `no_capture`.
//! - `snip_ai_text(rect)` and `snip_ai_shot(target, force)` (in `snip_ai.rs`): Text to AI and
//!   Screenshot to AI; `kind` is then `"ai_text" | "ai_shot"`. Recording to AI (`"ai_video"`)
//!   picks its area like Record; once stopped, the overlay shows a card of its own driven by
//!   `snip://ai-progress` and `snip://ai-result` (see `snip_ai.rs`).
//! - `snip_close() -> ()`: drops the capture, cancels an AI request in flight, hides the overlay.
use crate::commands::{blocking, snip_files};
use crate::error::CommandError;
use crate::recording;
use crate::state::AppState;
use crate::window;
use ::snip::capture::Shot;
use ::snip::encode::{Format, encode};
use ::snip::geometry::{PixelRect, Rect, selection_to_pixels};
use ::snip::record::Area as RecArea;
use ::snip::{OcrError, SnipError, imaging};
use chrono::{Datelike, Timelike};
use features::snip::{Area, SnipFn, SnipOptions};
use image::RgbaImage;
use launcher_core::brand::APP_DISPLAY_NAME;
use parking_lot::Mutex;
use serde::{Deserialize, Serialize};
use std::fs::File;
use std::io::Write;
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::time::Duration;
use tauri::{
    AppHandle, Emitter, Manager, PhysicalPosition, PhysicalSize, WebviewUrl, WebviewWindowBuilder,
    WindowEvent,
};
use tauri_plugin_clipboard_manager::ClipboardExt;
use tauri_plugin_notification::NotificationExt;

/// Label of the overlay window.
pub const LABEL: &str = "snip";
/// Clipboard retries when another app holds it, 100 ms apart.
const CLIPBOARD_RETRIES: u32 = 5;

/// One capture, from the hotkey until `snip_close` (or the next capture).
struct Session {
    kind: SnipFn,
    area: Area,
    colour_format: String,
    shot: Result<Shot, CommandError>,
    /// Window frames in image pixels, front first, clipped to the monitor.
    frames: Vec<PixelRect>,
    /// The window handle of each frame, same order.
    hwnds: Vec<isize>,
}

static SESSION: Mutex<Option<Session>> = Mutex::new(None);

/// Payload of `snip://start` and `snip_session`.
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Start {
    kind: SnipFn,
    area: Area,
    width: f64,
    height: f64,
    scale: f64,
    colour_format: String,
    windows: Vec<SelRect>,
}

/// A rectangle in CSS px.
#[derive(Debug, Clone, Copy, PartialEq, Serialize, Deserialize)]
pub struct SelRect {
    x: f64,
    y: f64,
    w: f64,
    h: f64,
}

/// What `snip_shot` takes.
#[derive(Debug, Clone, Copy, PartialEq, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum Target {
    /// A selection in CSS px.
    Rect(SelRect),
    /// An index into `Start.windows`.
    Window(usize),
    /// The whole monitor.
    Screen,
}

/// Result of `snip_text`.
#[derive(Debug, Serialize)]
pub struct TextResult {
    text: String,
    lines: usize,
    words: usize,
}

/// Result of `snip_shot`.
#[derive(Debug, Serialize)]
pub struct ShotResult {
    path: String,
    width: u32,
    height: u32,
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

fn no_selection() -> CommandError {
    CommandError::new("no_selection", "Select a larger area, then try again.")
}

fn save_error(e: impl std::fmt::Display) -> CommandError {
    CommandError::new("save", format!("Could not save the screenshot: {e}"))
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

pub(crate) fn ocr_error(e: OcrError) -> CommandError {
    match e {
        OcrError::NoLanguage => CommandError::new(
            "no_language",
            "Windows has no text-recognition language. Add one in Settings > Time & language > Language & region.",
        ),
        other => CommandError::new("ocr", other.to_string()),
    }
}

pub(crate) fn no_text() -> CommandError {
    CommandError::new(
        "no_text",
        "No text found in this area. Try a larger area or higher zoom.",
    )
}

/// A window frame (physical screen px) as image pixels of a monitor at `origin` with `size`,
/// clipped to the monitor; `None` when nothing of it is on the monitor.
fn clip(frame: (i32, i32, u32, u32), origin: (i32, i32), size: (u32, u32)) -> Option<PixelRect> {
    let (fx, fy, fw, fh) = frame;
    let x0 = (i64::from(fx) - i64::from(origin.0)).max(0);
    let y0 = (i64::from(fy) - i64::from(origin.1)).max(0);
    let x1 = (i64::from(fx) + i64::from(fw) - i64::from(origin.0)).min(i64::from(size.0));
    let y1 = (i64::from(fy) + i64::from(fh) - i64::from(origin.1)).min(i64::from(size.1));
    (x1 > x0 && y1 > y0).then(|| PixelRect {
        x: x0 as u32,
        y: y0 as u32,
        w: (x1 - x0) as u32,
        h: (y1 - y0) as u32,
    })
}

/// The image pixels a target covers on a shot of `size` at `scale`.
fn target_pixels(
    target: Target,
    scale: f64,
    size: (u32, u32),
    frames: &[PixelRect],
) -> Option<PixelRect> {
    match target {
        Target::Rect(r) => selection_to_pixels(
            Rect {
                x: r.x,
                y: r.y,
                w: r.w,
                h: r.h,
            },
            scale,
            size,
        ),
        Target::Window(i) => frames.get(i).copied(),
        Target::Screen => (size.0 > 0 && size.1 > 0).then_some(PixelRect {
            x: 0,
            y: 0,
            w: size.0,
            h: size.1,
        }),
    }
}

fn css(p: PixelRect, scale: f64) -> SelRect {
    SelRect {
        x: f64::from(p.x) / scale,
        y: f64::from(p.y) / scale,
        w: f64::from(p.w) / scale,
        h: f64::from(p.h) / scale,
    }
}

fn start_payload(s: &Session, shot: &Shot) -> Start {
    Start {
        kind: s.kind,
        area: s.area,
        width: f64::from(shot.size.0) / shot.scale,
        height: f64::from(shot.size.1) / shot.scale,
        scale: shot.scale,
        colour_format: s.colour_format.clone(),
        windows: s.frames.iter().map(|f| css(*f, shot.scale)).collect(),
    }
}

/// Runs `f` on the current session and its capture.
fn with_shot<T>(
    f: impl FnOnce(&Session, &Shot) -> Result<T, CommandError>,
) -> Result<T, CommandError> {
    let guard = SESSION.lock();
    let session = guard.as_ref().ok_or_else(no_capture)?;
    f(session, session.shot.as_ref().map_err(Clone::clone)?)
}

/// The pixels of `target` in the current capture.
pub(crate) fn crop(target: Target) -> Result<RgbaImage, CommandError> {
    with_shot(|session, s| {
        let px =
            target_pixels(target, s.scale, s.size, &session.frames).ok_or_else(no_selection)?;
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

/// `shot-YYYYMMDD-HHMMSS` for now, local time.
fn shot_stem() -> String {
    let n = chrono::Local::now();
    let stamp = ::snip::files::stamp([
        n.year().unsigned_abs(),
        n.month(),
        n.day(),
        n.hour(),
        n.minute(),
        n.second(),
    ]);
    format!("shot-{stamp}")
}

/// Creates a new file `dir/stem[-N].ext` and fills it with `write`; a file left half written is
/// removed. Blocking.
fn write_new(
    dir: &Path,
    stem: &str,
    ext: &str,
    write: impl FnOnce(&mut File) -> std::io::Result<()>,
) -> Result<PathBuf, CommandError> {
    std::fs::create_dir_all(dir).map_err(save_error)?;
    let (path, mut file) = ::snip::files::unique_file(dir, stem, ext).map_err(save_error)?;
    let done = write(&mut file).and_then(|()| file.sync_all());
    drop(file);
    if let Err(e) = done {
        if let Err(rm) = std::fs::remove_file(&path) {
            tracing::warn!(%rm, "removing a partial screenshot failed");
        }
        return Err(save_error(e));
    }
    Ok(path)
}

/// Copies `img` and saves it to the capture folder in the chosen format. Blocking.
fn copy_and_save(app: &AppHandle, img: &RgbaImage) -> Result<ShotResult, CommandError> {
    let opts = options(app);
    let format = Format::parse(&opts.shot_format).unwrap_or(Format::Png);
    let bytes = encode(img, format, opts.shot_quality).map_err(capture_error)?;
    let dir = snip_files::current_folder(app)?;
    let (w, h) = img.dimensions();
    let image = tauri::image::Image::new(img.as_raw(), w, h);
    retry_clipboard(|| app.clipboard().write_image(&image))?;
    let path = write_new(&dir, &shot_stem(), format.ext(), |f| f.write_all(&bytes))?;
    Ok(ShotResult {
        path: path.to_string_lossy().into_owned(),
        width: w,
        height: h,
    })
}

/// A desktop notification; failures are only logged.
pub(crate) fn notify(app: &AppHandle, body: &str) {
    let shown = app
        .notification()
        .builder()
        .title(APP_DISPLAY_NAME)
        .body(body)
        .show();
    if let Err(err) = shown {
        tracing::warn!(%err, "snip notification failed");
    }
}

/// Window frames on the shot's monitor with their handles, front first. Blocking.
fn frames_on(shot: &Shot, exclude: &[isize]) -> Vec<(PixelRect, isize)> {
    match win::windows::visible_frames(exclude) {
        Ok(frames) => frames
            .iter()
            .filter_map(|f| Some((clip((f.x, f.y, f.w, f.h), shot.origin, shot.size)?, f.hwnd)))
            .collect(),
        Err(err) => {
            tracing::warn!(%err, "window list failed");
            Vec::new()
        }
    }
}

/// Captures the monitor under the cursor and opens the overlay for `kind`; a screenshot or a
/// recording of the whole screen starts at once instead. Record while recording stops it; Record
/// while its overlay is open does nothing. A no-op while the Snip feature or the function is off.
pub fn start(app: &AppHandle, kind: SnipFn) {
    if !features::snip::is_running() {
        tracing::info!("snip skipped: the feature is off");
        return;
    }
    if kind.records() {
        let choosing = SESSION.lock().as_ref().is_some_and(|s| s.kind.records());
        match recording::press(recording::is_recording(), choosing) {
            recording::Press::Stop => return recording::stop(app),
            recording::Press::Ignore => return,
            recording::Press::Choose => {}
        }
    }
    let opts = options(app);
    if !opts.enabled(kind) {
        tracing::info!(kind = kind.id(), "snip skipped: the function is off");
        return;
    }
    let area = match kind {
        SnipFn::Shot => opts.shot_area,
        SnipFn::Record => opts.record_area,
        SnipFn::AiShot => opts.ai_shot_area,
        SnipFn::AiVideo => opts.ai_video_area,
        SnipFn::Text | SnipFn::Colour | SnipFn::AiText => Area::Rectangle,
    };
    let app = app.clone();
    tauri::async_runtime::spawn(async move {
        let (x, y) = app
            .cursor_position()
            .map_or((0, 0), |p| (p.x.round() as i32, p.y.round() as i32));
        let exclude: Vec<isize> = app
            .get_webview_window(LABEL)
            .and_then(|w| w.hwnd().ok())
            .map(|h| h.0 as isize)
            .into_iter()
            .collect();
        let want_frames = kind != SnipFn::Colour && area != Area::Screen;
        let captured = tauri::async_runtime::spawn_blocking(move || {
            let shot = ::snip::capture::capture_at(x, y).map_err(capture_error)?;
            let frames = if want_frames {
                frames_on(&shot, &exclude)
            } else {
                Vec::new()
            };
            Ok::<_, CommandError>((shot, frames))
        })
        .await
        .unwrap_or_else(|e| {
            Err(CommandError::new(
                "capture",
                format!("capture task failed: {e}"),
            ))
        });
        // Text and Screenshot to AI show their answer in the overlay, so their screen area opens it.
        if area == Area::Screen && (kind.records() || !kind.is_ai()) {
            let shot = captured.map(|(shot, _)| shot);
            if kind.records() {
                record_screen(&app, shot, kind == SnipFn::AiVideo).await;
            } else {
                screen_shot(&app, shot).await;
            }
            return;
        }
        let (shot, (frames, hwnds)) = match captured {
            Ok((shot, frames)) => (Ok(shot), frames.into_iter().unzip()),
            Err(e) => (Err(e), (Vec::new(), Vec::new())),
        };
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
        let session = Session {
            kind,
            area,
            colour_format: opts.colour_format,
            shot,
            frames,
            hwnds,
        };
        let event = session
            .shot
            .as_ref()
            .map(|s| start_payload(&session, s))
            .map_err(Clone::clone);
        *SESSION.lock() = Some(session);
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

/// Screenshot of the whole monitor without the overlay; the result is a notification.
async fn screen_shot(app: &AppHandle, captured: Result<Shot, CommandError>) {
    let handle = app.clone();
    let result = match captured {
        Ok(shot) => blocking(move || copy_and_save(&handle, &shot.image)).await,
        Err(e) => Err(e),
    };
    match result {
        Ok(r) => {
            let name = Path::new(&r.path)
                .file_name()
                .map_or_else(|| r.path.clone(), |n| n.to_string_lossy().into_owned());
            notify(app, &format!("Screenshot copied and saved: {name}"));
        }
        Err(e) => {
            tracing::warn!(code = %e.code, "screen shot failed");
            notify(app, &e.message);
        }
    }
}

/// Records the whole monitor without the overlay; a failure is a notification.
async fn record_screen(app: &AppHandle, captured: Result<Shot, CommandError>, ai: bool) {
    let handle = app.clone();
    let result = match captured {
        Ok(shot) => {
            blocking(move || recording::begin(&handle, shot.origin, RecArea::Screen, ai)).await
        }
        Err(e) => Err(e),
    };
    if let Err(e) = result {
        tracing::warn!(code = %e.code, "screen recording failed to start");
        notify(app, &e.message);
    }
}

/// The monitor origin and recording area for `target` in the current capture.
pub(crate) fn record_area(target: Target) -> Result<((i32, i32), RecArea), CommandError> {
    with_shot(|session, s| {
        let area = match target {
            Target::Screen => RecArea::Screen,
            Target::Window(i) => RecArea::Window(*session.hwnds.get(i).ok_or_else(no_selection)?),
            Target::Rect(_) => RecArea::Rect(
                target_pixels(target, s.scale, s.size, &session.frames).ok_or_else(no_selection)?,
            ),
        };
        Ok((s.origin, area))
    })
}

/// The function of the overlay's current capture.
pub(crate) fn session_kind() -> Option<SnipFn> {
    SESSION.lock().as_ref().map(|s| s.kind)
}

/// Shows the overlay, with no capture, over the monitor at `origin` for a card of its own
/// (Recording to AI).
pub(crate) fn show_card(app: &AppHandle, origin: (i32, i32)) {
    *SESSION.lock() = None;
    let bounds = window::monitor_at(app, f64::from(origin.0), f64::from(origin.1))
        .ok()
        .flatten()
        .map(|m| {
            (
                (m.position().x, m.position().y),
                (m.size().width, m.size().height),
            )
        });
    if let Err(err) = open_window(app, bounds) {
        tracing::warn!(%err, "snip window failed");
    }
}

/// Shows the overlay again (after a recording failed to start), keeping its capture.
pub(crate) fn reshow(app: &AppHandle) {
    if let Err(err) = open_window(app, None) {
        tracing::warn!(%err, "snip window failed");
    }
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

pub(crate) fn hide(app: &AppHandle) {
    if let Some(w) = app.get_webview_window(LABEL)
        && let Err(err) = w.hide()
    {
        tracing::warn!(%err, "snip hide failed");
    }
}

/// Drops the capture, cancels an AI request in flight and hides the overlay.
pub fn close(app: &AppHandle) {
    crate::snip_ai::cancel();
    *SESSION.lock() = None;
    hide(app);
}

/// Feature off: no capture, no overlay, and a running recording is stopped and saved.
pub fn stop(app: &AppHandle) {
    close(app);
    recording::stop_with(app, recording::Stop::Off);
}

/// The current capture's start payload.
#[tauri::command]
pub async fn snip_session() -> Result<Start, CommandError> {
    with_shot(|session, shot| Ok(start_payload(session, shot)))
}

/// Reads the text in `rect` and copies it.
#[tauri::command]
pub async fn snip_text(app: AppHandle, rect: SelRect) -> Result<TextResult, CommandError> {
    blocking(move || {
        let img = crop(Target::Rect(rect))?;
        let text = ::snip::ocr::read_text(&img).map_err(ocr_error)?;
        if text.is_empty() {
            return Err(no_text());
        }
        retry_clipboard(|| app.clipboard().write_text(text.as_str()))?;
        Ok(TextResult {
            text: text.as_str().to_owned(),
            lines: text.line_count(),
            words: text.word_count(),
        })
    })
    .await
}

/// Copies the pixels of `target` and saves them to the capture folder.
#[tauri::command]
pub async fn snip_shot(app: AppHandle, target: Target) -> Result<ShotResult, CommandError> {
    blocking(move || {
        let img = crop(target)?;
        copy_and_save(&app, &img)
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
    with_shot(|_, s| {
        pixel_at(s, x, y)
            .and_then(|(px, py)| imaging::pixel(&s.image, px, py))
            .map(|rgb| Colour { hex: hex(rgb), rgb })
            .ok_or_else(|| CommandError::new("out_of_bounds", "That point is off the snip."))
    })
}

/// The 9x9 pixels around the CSS point `(x, y)`, row by row; `""` outside the image.
#[tauri::command]
pub async fn snip_loupe(x: f64, y: f64) -> Result<Vec<String>, CommandError> {
    with_shot(|_, s| {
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

/// Copies text the user sees (a colour value, a result).
#[tauri::command]
pub async fn snip_copy_text(app: AppHandle, text: String) -> Result<(), CommandError> {
    blocking(move || retry_clipboard(|| app.clipboard().write_text(text.as_str()))).await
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

    fn px(x: u32, y: u32, w: u32, h: u32) -> PixelRect {
        PixelRect { x, y, w, h }
    }

    #[test]
    fn hex_is_upper_case() {
        assert_eq!(hex([255, 8, 171]), "#FF08AB");
    }

    #[test]
    fn start_is_camel_case_with_kind() {
        let s = Start {
            kind: SnipFn::Shot,
            area: Area::Window,
            width: 960.0,
            height: 540.0,
            scale: 2.0,
            colour_format: "hex".into(),
            windows: vec![css(px(20, 40, 200, 100), 2.0)],
        };
        let v = serde_json::to_value(s).unwrap();
        assert_eq!(v["kind"], "shot");
        assert_eq!(v["area"], "window");
        assert_eq!(v["colourFormat"], "hex");
        assert_eq!(
            v["windows"][0],
            serde_json::json!({ "x": 10.0, "y": 20.0, "w": 100.0, "h": 50.0 })
        );
        assert!(v.get("mode").is_none());
    }

    #[test]
    fn window_frames_are_clipped_to_the_monitor() {
        // Monitor 2 at x = 1920, 1920 x 1080.
        let (origin, size) = ((1920, 0), (1920, 1080));
        assert_eq!(
            clip((2000, 100, 400, 300), origin, size),
            Some(px(80, 100, 400, 300))
        );
        // Partly off the left and bottom edges.
        assert_eq!(
            clip((1800, 1000, 400, 300), origin, size),
            Some(px(0, 1000, 280, 80))
        );
        // Wholly on the other monitor.
        assert_eq!(clip((0, 0, 800, 600), origin, size), None);
        assert_eq!(
            clip((-50, -50, 100, 100), (0, 0), size),
            Some(px(0, 0, 50, 50))
        );
    }

    #[test]
    fn targets_map_to_pixels() {
        let size = (1000, 800);
        let frames = [px(10, 20, 300, 200)];
        let rect = Target::Rect(SelRect {
            x: 10.0,
            y: 10.0,
            w: 50.0,
            h: 40.0,
        });
        assert_eq!(
            target_pixels(rect, 2.0, size, &frames),
            Some(px(20, 20, 100, 80))
        );
        assert_eq!(
            target_pixels(Target::Window(0), 2.0, size, &frames),
            Some(frames[0])
        );
        assert_eq!(target_pixels(Target::Window(1), 2.0, size, &frames), None);
        assert_eq!(
            target_pixels(Target::Screen, 2.0, size, &frames),
            Some(px(0, 0, 1000, 800))
        );
    }

    #[test]
    fn target_json_shapes() {
        let t: Target = serde_json::from_str(r#"{"rect":{"x":1,"y":2,"w":3,"h":4}}"#).unwrap();
        let r = SelRect {
            x: 1.0,
            y: 2.0,
            w: 3.0,
            h: 4.0,
        };
        assert_eq!(t, Target::Rect(r));
        let t: Target = serde_json::from_str(r#"{"window":2}"#).unwrap();
        assert_eq!(t, Target::Window(2));
        let t: Target = serde_json::from_str(r#""screen""#).unwrap();
        assert_eq!(t, Target::Screen);
    }

    fn temp_dir(tag: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("snip-test-{tag}-{}", std::process::id()));
        std::fs::create_dir_all(&dir).unwrap();
        dir
    }

    #[test]
    fn save_error_removes_the_partial_file() {
        let dir = temp_dir("partial");
        let err = write_new(&dir, "shot-20261215-093000", "png", |f| {
            f.write_all(b"half")?;
            Err(std::io::Error::other("disk full"))
        })
        .unwrap_err();
        assert_eq!(err.code, "save");
        assert_eq!(std::fs::read_dir(&dir).unwrap().count(), 0);
        std::fs::remove_dir_all(&dir).unwrap();
    }

    #[test]
    fn file_names_follow_the_pattern() {
        let dir = temp_dir("names");
        let write = |f: &mut File| f.write_all(b"x");
        let a = write_new(&dir, "shot-20261215-093000", "jpg", write).unwrap();
        let b = write_new(&dir, "shot-20261215-093000", "jpg", write).unwrap();
        assert_eq!(a.file_name().unwrap(), "shot-20261215-093000.jpg");
        assert_eq!(b.file_name().unwrap(), "shot-20261215-093000-1.jpg");
        let stem = shot_stem();
        assert!(stem.starts_with("shot-") && stem.len() == "shot-YYYYMMDD-HHMMSS".len());
        std::fs::remove_dir_all(&dir).unwrap();
    }
}
