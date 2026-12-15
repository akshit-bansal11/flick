//! Snip AI functions: Text to AI and Screenshot to AI from the overlay, and Recording to AI.
//!
//! Text to AI reads the area on this PC and sends that text with the prompt. Screenshot to AI
//! sends the area's full-resolution PNG, as captured, with the prompt; a local text read only
//! blocks secret-looking images and is never sent. Each runs on its own Snip model (Settings >
//! Models): an explicit pick is pinned and its errors are shown as they are, otherwise the
//! cheapest capable model with the other providers as fallback. Model output is shown as text
//! and never acts. Nothing captured is logged, only error codes.
//!
//! Commands (overlay window only), both cancelled by `snip_close`:
//! - `snip_ai_text(rect) -> AiResult`. Errors: `no_text`, `secret_blocked`, `no_language`, `ocr`,
//!   `no_provider`, `offline`, `provider`, `cancelled`, `no_selection`, `no_capture`.
//! - `snip_ai_shot(target, force) -> AiResult`: `force` sends after `protected` or `unchecked`.
//!   Errors: `protected`, `unchecked`, `secret_blocked`, `no_model`, `encode`, `no_provider`,
//!   `offline`, `provider`, `cancelled`, `no_selection`, `no_capture`.
//!
//! Recording to AI has no command: when its recording stops, `send_video` shows the overlay on the
//! recorded monitor and emits `snip://ai-progress { stage, file }` (`"reading" | "sending"`), then
//! `snip://ai-result { file, result, error }` (one of the two is null). `file` is `{ name, path,
//! bytes, durationMs }`. The whole file goes as is (no secret check is possible on video), within
//! the inline size cap; over it is `too_large`, naming the cap and the path. Errors: `too_large`,
//! `read`, `no_model`, `no_provider`, `offline`, `provider`.
use crate::commands::models::{self, Route};
use crate::commands::{blocking, translate};
use crate::error::CommandError;
use crate::snip::{self, SelRect, Target};
use crate::state::AppState;
use ::snip::encode::{Format, encode};
use ::snip::imaging;
use base64::Engine;
use base64::engine::general_purpose::STANDARD;
use features::snip::{SnipFn, SnipOptions};
use futures::{Stream, StreamExt};
use image::RgbaImage;
use launcher_core::models::{Needs, Role};
use parking_lot::Mutex;
use providers::hub::HubEvent;
use providers::{Message, PngImage, Request, VideoClip};
use serde::Serialize;
use std::path::Path;
use std::sync::Arc;
use tauri::{AppHandle, Emitter, Manager, State};
use tokio_util::sync::CancellationToken;

/// System line of every Snip AI request.
const SYSTEM: &str = "Follow the instruction. Markdown is allowed.";
/// Output cap of a Snip AI answer.
const MAX_TOKENS: u32 = 4096;
/// Long edge of the thumbnail the result card shows next to the answer.
pub const THUMB_EDGE: u32 = 480;

/// Cancels the request in flight; a new one or `snip_close` fires it.
static CURRENT: Mutex<Option<CancellationToken>> = Mutex::new(None);

/// What a Snip AI function returns: the original next to the model's answer.
#[derive(Debug, Default, Clone, Serialize)]
pub struct AiResult {
    /// The text read from the area (Text to AI); empty otherwise.
    original: String,
    /// A PNG data URL of the area, at most [`THUMB_EDGE`] px long (Screenshot to AI); empty
    /// otherwise.
    thumbnail: String,
    /// The model's answer, untrusted text.
    result: String,
    /// The provider that answered.
    provider: String,
    /// The model that answered; empty after a fallback.
    model: String,
    /// True when the model was the cheapest capable one, false for the user's pick.
    auto: bool,
}

/// Cancels the request in flight, if any.
pub fn cancel() {
    if let Some(t) = CURRENT.lock().take() {
        t.cancel();
    }
}

/// A new token for the next request; the previous request is cancelled.
fn fresh_token() -> CancellationToken {
    let token = CancellationToken::new();
    if let Some(old) = CURRENT.lock().replace(token.clone()) {
        old.cancel();
    }
    token
}

fn secret_blocked() -> CommandError {
    CommandError::new(
        "secret_blocked",
        "The text looks like a secret or API key, so it was not sent.",
    )
}

/// No model can take the role's media and none is picked.
fn no_model(role: Role) -> CommandError {
    let what = if role == Role::SnipVideo {
        "video"
    } else {
        "images"
    };
    CommandError::new(
        "no_model",
        format!(
            "None of your models reads {what}. Add one in Settings > Providers or pick a model in Settings > Models."
        ),
    )
}

/// The route for `role`, or `no_model` when a media role resolved nothing.
fn usable(route: Route, role: Role) -> Result<Route, CommandError> {
    if route == Route::None && role.needs() != Needs::None {
        Err(no_model(role))
    } else {
        Ok(route)
    }
}

/// One user turn: the rendered prompt, the read text in a `<snip>` block, the media as given.
pub(crate) fn request(
    prompt: &str,
    text: Option<&str>,
    msg_media: impl FnOnce(&mut Message),
) -> Request {
    let content = match text {
        Some(t) => format!("{prompt}\n\n<snip>\n{t}\n</snip>"),
        None => prompt.to_owned(),
    };
    let mut msg = Message::user(content);
    msg_media(&mut msg);
    let mut req = Request::new(vec![msg], None);
    req.system = Some(SYSTEM.to_owned());
    req.max_tokens = MAX_TOKENS;
    req
}

/// Drives the hub events to the end; the answer and who gave it go into `out`.
async fn collect(
    mut events: impl Stream<Item = HubEvent> + Unpin,
    mut out: AiResult,
) -> Result<AiResult, CommandError> {
    let (mut last_reason, mut done) = (None, false);
    while let Some(ev) = events.next().await {
        match ev {
            HubEvent::Started { provider, model } => (out.provider, out.model) = (provider, model),
            HubEvent::Fallback { to, reason, .. } => {
                (out.provider, out.model) = (to, String::new());
                last_reason = Some(reason);
            }
            HubEvent::Thinking => {}
            HubEvent::Delta { text } => out.result.push_str(&text),
            HubEvent::Done { provider } => {
                out.provider = provider;
                done = true;
            }
            HubEvent::Error { code, message } => {
                return Err(translate::hub_error(
                    &code,
                    &message,
                    last_reason.as_deref(),
                ));
            }
        }
    }
    if done {
        Ok(out)
    } else {
        Err(CommandError::new("cancelled", "The request was stopped."))
    }
}

/// Sends `req` on `role`'s model until `cancel` fires. `out` carries the original for the card.
pub(crate) async fn send(
    state: &AppState,
    role: Role,
    req: Request,
    out: AiResult,
    cancel: CancellationToken,
) -> Result<AiResult, CommandError> {
    let hub = state.ctx.providers.load_full();
    if hub.is_empty() {
        return Err(translate::hub_error("no_provider", "", None));
    }
    let route = {
        let (cfg, index) = (state.config.load(), state.models.load());
        usable(models::role_route(&cfg, &index, role, None), role)?
    };
    let auto = !matches!(route, Route::Pinned(..));
    let events = models::ask_along(&hub, &route, req, cancel);
    let result = collect(events, AiResult { auto, ..out }).await;
    if let Err(e) = &result {
        tracing::info!(code = %e.code, role = role.as_str(), "snip ai failed");
    }
    result
}

/// The trimmed text read from the area, or why it must not be sent.
fn checked_text(text: &str) -> Result<String, CommandError> {
    let text = text.trim();
    if text.is_empty() {
        return Err(snip::no_text());
    }
    if features::explain::analyze(Some(text), "snip").blocked {
        return Err(secret_blocked());
    }
    Ok(text.to_owned())
}

/// Whether an image may be sent. `black` = it captured as black (protected video); `read` reads
/// its text, `None` when that failed. A secret is never sent; the other two pass with `force`.
fn image_gate(
    black: bool,
    force: bool,
    read: impl FnOnce() -> Option<String>,
) -> Result<(), CommandError> {
    if black && !force {
        return Err(CommandError::new(
            "protected",
            "This area captured as black, which protected video does.",
        ));
    }
    match read() {
        Some(text) if features::explain::analyze(Some(&text), "snip").blocked => {
            Err(secret_blocked())
        }
        Some(_) => Ok(()),
        None if force => Ok(()),
        None => Err(CommandError::new(
            "unchecked",
            "The text in this area could not be read, so it was not checked for secrets.",
        )),
    }
}

fn png(img: &RgbaImage) -> Result<Vec<u8>, CommandError> {
    encode(img, Format::Png, 100).map_err(|e| CommandError::new("encode", e.to_string()))
}

/// A PNG data URL of `img`, at most [`THUMB_EDGE`] px on its long edge.
fn thumbnail(img: &RgbaImage) -> Result<String, CommandError> {
    let small = imaging::fit_long_edge(img, THUMB_EDGE);
    Ok(format!(
        "data:image/png;base64,{}",
        STANDARD.encode(png(&small)?)
    ))
}

/// Reads the text in `rect` and sends it with the Text to AI prompt.
#[tauri::command]
pub async fn snip_ai_text(
    state: State<'_, Arc<AppState>>,
    rect: SelRect,
) -> Result<AiResult, CommandError> {
    let text = blocking(move || {
        let img = snip::crop(Target::Rect(rect))?;
        let text = ::snip::ocr::read_text(&img).map_err(snip::ocr_error)?;
        checked_text(text.as_str())
    })
    .await?;
    let prompt = SnipOptions::from_config(&state.config.load()).prompt(SnipFn::AiText);
    let req = request(&prompt, Some(&text), |_| {});
    let out = AiResult {
        original: text,
        ..AiResult::default()
    };
    send(&state, Role::SnipText, req, out, fresh_token()).await
}

/// Sends the pixels of `target`, as captured, with the Screenshot to AI prompt.
#[tauri::command]
pub async fn snip_ai_shot(
    state: State<'_, Arc<AppState>>,
    target: Target,
    force: bool,
) -> Result<AiResult, CommandError> {
    let (image, thumbnail) = blocking(move || {
        let img = snip::crop(target)?;
        image_gate(imaging::is_mostly_black(&img), force, || {
            ::snip::ocr::read_text(&img)
                .ok()
                .map(|t| t.as_str().to_owned())
        })?;
        Ok((STANDARD.encode(png(&img)?), thumbnail(&img)?))
    })
    .await?;
    let prompt = SnipOptions::from_config(&state.config.load()).prompt(SnipFn::AiShot);
    let req = request(&prompt, None, |m| m.images.push(PngImage(image)));
    let out = AiResult {
        thumbnail,
        ..AiResult::default()
    };
    send(&state, Role::SnipImage, req, out, fresh_token()).await
}

/// Largest request the OpenAI-compatible video input takes inline, in bytes. Gemini's video guide
/// (https://ai.google.dev/gemini-api/docs/video-understanding, read 2026-12-15) keeps inline video
/// "under 20MB total request size"; OpenRouter's video guide names no number. Anthropic takes no
/// video at all.
const MAX_VIDEO_REQUEST: u64 = 20_000_000;
/// Room in the request for the prompt and the JSON around the video.
const REQUEST_HEADROOM: u64 = 64 * 1024;

/// The largest recording that fits a request once base64-encoded.
fn max_video_bytes() -> u64 {
    (MAX_VIDEO_REQUEST - REQUEST_HEADROOM) / 4 * 3
}

fn too_large(path: &str) -> CommandError {
    CommandError::new(
        "too_large",
        format!(
            "The recording is larger than the {} MB a video request can carry, so it was not sent. It is saved at {path}.",
            max_video_bytes() / 1_000_000
        ),
    )
}

/// A finished recording, as the Recording to AI card shows it.
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct VideoFile {
    /// File name.
    pub name: String,
    /// Full path.
    pub path: String,
    /// Size in bytes.
    pub bytes: u64,
    /// Length in milliseconds.
    pub duration_ms: u64,
}

/// Payload of `snip://ai-progress`: `stage` is `"reading"` or `"sending"`.
#[derive(Debug, Clone, Serialize)]
struct VideoProgress<'a> {
    stage: &'static str,
    file: &'a VideoFile,
}

/// Payload of `snip://ai-result`: the answer or the error, with the file.
#[derive(Debug, Clone, Serialize)]
struct VideoResult {
    file: VideoFile,
    result: Option<AiResult>,
    error: Option<CommandError>,
}

fn emit_card<T: Serialize + Clone>(app: &AppHandle, event: &str, payload: T) {
    if let Err(err) = app.emit_to(snip::LABEL, event, payload) {
        tracing::warn!(%err, "emit failed");
    }
}

/// Whether a recording may go to the video model now: Snip runs and Recording to AI is on.
fn video_allowed(running: bool, opts: &SnipOptions) -> bool {
    running && opts.enabled(SnipFn::AiVideo)
}

/// The recording as base64, or why it cannot be sent. Blocking.
fn read_video(path: &Path, shown: &str) -> Result<String, CommandError> {
    let read =
        |e: std::io::Error| CommandError::new("read", format!("Could not read the recording: {e}"));
    if std::fs::metadata(path).map_err(read)?.len() > max_video_bytes() {
        return Err(too_large(shown));
    }
    Ok(STANDARD.encode(std::fs::read(path).map_err(read)?))
}

async fn run_video(
    app: &AppHandle,
    file: &VideoFile,
    cancel: CancellationToken,
) -> Result<AiResult, CommandError> {
    let (path, shown) = (file.path.clone(), file.path.clone());
    let data = blocking(move || read_video(Path::new(&path), &shown)).await?;
    if cancel.is_cancelled() {
        return Err(CommandError::new("cancelled", "The request was stopped."));
    }
    emit_card(
        app,
        "snip://ai-progress",
        VideoProgress {
            stage: "sending",
            file,
        },
    );
    let state = app.state::<Arc<AppState>>();
    let opts = SnipOptions::from_config(&state.config.load());
    // Switched off while the file was read: nothing is sent; the file stays saved.
    if !video_allowed(features::snip::is_running(), &opts) {
        return Err(CommandError::new("cancelled", "Recording to AI is off."));
    }
    let prompt = opts.prompt(SnipFn::AiVideo);
    let req = request(&prompt, None, |m| m.videos.push(VideoClip(data)));
    send(&state, Role::SnipVideo, req, AiResult::default(), cancel).await
}

/// Recording to AI: shows the overlay's card on the recorded monitor and sends the saved file, as
/// recorded, with the prompt to the video model. Closing the card cancels; the file stays.
pub(crate) async fn send_video(app: AppHandle, file: VideoFile, origin: (i32, i32)) {
    let opts = SnipOptions::from_config(&app.state::<Arc<AppState>>().config.load());
    if !video_allowed(features::snip::is_running(), &opts) {
        tracing::info!("recording to ai skipped: the function is off");
        return;
    }
    let cancel = fresh_token();
    snip::show_card(&app, origin);
    emit_card(
        &app,
        "snip://ai-progress",
        VideoProgress {
            stage: "reading",
            file: &file,
        },
    );
    let (result, error) = match run_video(&app, &file, cancel).await {
        Ok(r) => (Some(r), None),
        // Closed by the user or switched off: the card goes, nothing more is sent.
        Err(e) if e.code == "cancelled" => return snip::close(&app),
        Err(e) => (None, Some(e)),
    };
    emit_card(
        &app,
        "snip://ai-result",
        VideoResult {
            file,
            result,
            error,
        },
    );
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn video_size_cap_leaves_room_for_base64() {
        let max = max_video_bytes();
        assert!(max.div_ceil(3) * 4 + REQUEST_HEADROOM <= MAX_VIDEO_REQUEST);
        assert!(max > 14_000_000);
        let e = too_large(r"D:\Captures\rec-1.mp4");
        assert_eq!(e.code, "too_large");
        assert!(e.message.contains("14 MB") && e.message.contains(r"D:\Captures\rec-1.mp4"));
    }

    #[test]
    fn nothing_is_sent_once_recording_to_ai_or_snip_is_off() {
        let on = SnipOptions {
            ai_video_enabled: true,
            ..SnipOptions::default()
        };
        assert!(video_allowed(true, &on));
        assert!(!video_allowed(false, &on));
        assert!(!video_allowed(true, &SnipOptions::default()));
    }

    #[test]
    fn a_missing_recording_is_a_read_error() {
        let e = read_video(Path::new("no-such-recording.mp4"), "x").unwrap_err();
        assert_eq!(e.code, "read");
    }

    #[test]
    fn video_request_carries_one_clip_and_the_prompt() {
        let r = request("Describe this video.", None, |m| {
            m.videos.push(VideoClip("AAAA".into()));
        });
        let m = &r.messages[0];
        assert_eq!(m.content, "Describe this video.");
        assert_eq!(m.videos.len(), 1);
        assert!(m.images.is_empty());
    }

    #[test]
    fn video_result_payload_shape() {
        let file = VideoFile {
            name: "rec-1.mp4".into(),
            path: r"D:\rec-1.mp4".into(),
            bytes: 2048,
            duration_ms: 1500,
        };
        let v = serde_json::to_value(VideoResult {
            file: file.clone(),
            result: None,
            error: Some(no_model(Role::SnipVideo)),
        })
        .unwrap();
        assert_eq!(v["file"]["durationMs"], 1500);
        assert_eq!(v["file"]["name"], "rec-1.mp4");
        assert!(v["result"].is_null());
        assert_eq!(v["error"]["code"], "no_model");
        let p = serde_json::to_value(VideoProgress {
            stage: "sending",
            file: &file,
        })
        .unwrap();
        assert_eq!(p["stage"], "sending");
        assert_eq!(p["file"]["bytes"], 2048);
    }

    #[test]
    fn text_request_wraps_the_read_text() {
        let r = request("Translate into French.", Some("hola"), |_| {});
        let m = &r.messages[0];
        assert_eq!(m.content, "Translate into French.\n\n<snip>\nhola\n</snip>");
        assert!(m.images.is_empty() && m.videos.is_empty());
        assert_eq!(r.system.as_deref(), Some(SYSTEM));
        assert_eq!(r.max_tokens, MAX_TOKENS);
    }

    #[test]
    fn shot_request_carries_the_image_and_no_read_text() {
        let r = request("Describe.", None, |m| {
            m.images.push(PngImage("QUJD".into()))
        });
        let m = &r.messages[0];
        assert_eq!(m.content, "Describe.");
        assert_eq!(m.images, [PngImage("QUJD".into())]);
    }

    #[test]
    fn media_roles_need_a_model() {
        let e = usable(Route::None, Role::SnipImage).unwrap_err();
        assert_eq!(e.code, "no_model");
        assert!(e.message.starts_with("None of your models reads images."));
        assert!(
            usable(Route::None, Role::SnipVideo)
                .unwrap_err()
                .message
                .contains("video")
        );
        assert_eq!(usable(Route::None, Role::SnipText).ok(), Some(Route::None));
        let pinned = Route::Pinned("p".into(), "m".into());
        assert_eq!(usable(pinned.clone(), Role::SnipImage).ok(), Some(pinned));
    }

    #[test]
    fn secret_text_is_blocked_before_any_provider() {
        let key = format!("sk-{}", "aB3xK9mQ".repeat(5));
        let e = checked_text(&format!("my key {key}")).unwrap_err();
        assert_eq!(e.code, "secret_blocked");
        assert!(!e.message.contains(&key));
        assert_eq!(checked_text("  \n").unwrap_err().code, "no_text");
        assert_eq!(checked_text(" hola ").ok().as_deref(), Some("hola"));
    }

    #[test]
    fn image_gate_retries_with_force_but_never_sends_a_secret() {
        let fine = || Some("hello".to_owned());
        let failed = || None;
        let secret = || Some(format!("sk-{}", "aB3xK9mQ".repeat(5)));
        assert_eq!(image_gate(true, false, fine).unwrap_err().code, "protected");
        assert!(image_gate(true, true, fine).is_ok());
        assert_eq!(
            image_gate(false, false, failed).unwrap_err().code,
            "unchecked"
        );
        assert!(image_gate(false, true, failed).is_ok());
        assert_eq!(
            image_gate(false, true, secret).unwrap_err().code,
            "secret_blocked"
        );
        assert!(image_gate(false, false, fine).is_ok());
    }

    #[test]
    fn thumbnail_is_a_small_png_data_url() {
        let img = RgbaImage::from_pixel(1920, 600, image::Rgba([10, 20, 30, 255]));
        let url = thumbnail(&img).unwrap();
        let data = url.strip_prefix("data:image/png;base64,").unwrap();
        let small = image::load_from_memory(&STANDARD.decode(data).unwrap()).unwrap();
        assert_eq!((small.width(), small.height()), (480, 150));
        let tiny = RgbaImage::from_pixel(40, 30, image::Rgba([0, 0, 0, 255]));
        let small = thumbnail(&tiny).unwrap();
        let data = small.strip_prefix("data:image/png;base64,").unwrap();
        let img = image::load_from_memory(&STANDARD.decode(data).unwrap()).unwrap();
        assert_eq!((img.width(), img.height()), (40, 30));
    }

    #[tokio::test]
    async fn errors_keep_the_provider_message() {
        let events = futures::stream::iter(vec![
            HubEvent::Started {
                provider: "p".into(),
                model: "m".into(),
            },
            HubEvent::Error {
                code: "provider_error".into(),
                message: "HTTP 400: this model does not take images".into(),
            },
        ]);
        let e = collect(events, AiResult::default()).await.unwrap_err();
        assert_eq!(
            (e.code.as_str(), e.message.as_str()),
            ("provider", "HTTP 400: this model does not take images")
        );
        let stopped = futures::stream::iter(vec![HubEvent::Delta { text: "x".into() }]);
        let e = collect(stopped, AiResult::default()).await.unwrap_err();
        assert_eq!(e.code, "cancelled");
    }

    #[tokio::test]
    async fn the_answer_and_its_model_are_kept() {
        let events = futures::stream::iter(vec![
            HubEvent::Started {
                provider: "p".into(),
                model: "m".into(),
            },
            HubEvent::Delta { text: "Bon".into() },
            HubEvent::Delta {
                text: "jour".into(),
            },
            HubEvent::Done {
                provider: "p".into(),
            },
        ]);
        let out = AiResult {
            original: "hello".into(),
            auto: true,
            ..AiResult::default()
        };
        let r = collect(events, out).await.unwrap();
        assert_eq!(
            (r.result.as_str(), r.provider.as_str(), r.model.as_str()),
            ("Bonjour", "p", "m")
        );
        assert!(r.auto);
        let v = serde_json::to_value(&r).unwrap();
        assert_eq!(v["original"], "hello");
        assert_eq!(v["thumbnail"], "");
    }
}
