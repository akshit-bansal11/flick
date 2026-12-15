//! Record: one screen recording at a time, written to the capture folder while it runs.
//!
//! The Record hotkey opens the overlay (or, for the area `screen`, starts at once); the overlay's
//! `snip_record_start` starts the recorder. While recording, Esc is held as a global shortcut and
//! the tray tooltip says how to stop. The same hotkey, Esc, a left click on the tray icon,
//! switching Snip off, quitting or a recorder error stops and finalizes the file; the result is a
//! notification and `snip://recorded { path, durationMs, bytes }` (to every window).
//! Recording to AI records the same way, always as mp4, and then hands the saved file to
//! `snip_ai::send_video`.
use crate::commands::{blocking, snip_files};
use crate::error::CommandError;
use crate::snip::{self, Target};
use crate::snip_ai::VideoFile;
use crate::state::AppState;
use ::snip::RecordError;
use ::snip::record::{Area, Format, RecordConfig, Recorder, Saved, Sound};
use chrono::{Datelike, Timelike};
use features::snip::{SnipFn, SnipOptions};
use parking_lot::Mutex;
use serde::Serialize;
use std::sync::Arc;
use std::time::Duration;
use tauri::{AppHandle, Emitter, Manager};

/// Id of the tray icon, whose tooltip shows that a recording runs.
pub const TRAY_ID: &str = "main";
/// How often a running recording is checked for an early end (error, closed window).
const WATCH: Duration = Duration::from_millis(500);
/// Time for the hidden overlay to leave the screen before the first frame is taken.
const HIDE_SETTLE: Duration = Duration::from_millis(120);

/// A recording in progress.
struct Active {
    recorder: Recorder,
    /// Recording to AI: the finished file goes to the video model.
    ai: bool,
    /// Origin of the recorded monitor, where the Recording to AI card shows.
    origin: (i32, i32),
}

/// The recording in progress.
static ACTIVE: Mutex<Option<Active>> = Mutex::new(None);

/// True while a recording runs.
pub fn is_recording() -> bool {
    ACTIVE.lock().is_some()
}

/// The function of the recording in progress: Record or Recording to AI.
pub fn recording_kind() -> Option<SnipFn> {
    ACTIVE.lock().as_ref().map(|a| {
        if a.ai {
            SnipFn::AiVideo
        } else {
            SnipFn::Record
        }
    })
}

/// The file format: the Record setting, but always mp4 for Recording to AI (the video input
/// providers take).
fn record_format(opts: &SnipOptions, ai: bool) -> Format {
    if ai {
        Format::Mp4
    } else {
        Format::parse(&opts.record_format).unwrap_or_default()
    }
}

/// What a Record press does.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Press {
    /// Open the overlay to choose the area (or start the screen at once).
    Choose,
    /// Stop the recording.
    Stop,
    /// Nothing: the overlay is still choosing.
    Ignore,
}

/// What a Record press does while `recording`, or while the overlay is `choosing` for Record.
pub fn press(recording: bool, choosing: bool) -> Press {
    if recording {
        Press::Stop
    } else if choosing {
        Press::Ignore
    } else {
        Press::Choose
    }
}

/// Payload of `snip://recorded`.
#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
struct Recorded {
    path: String,
    duration_ms: u64,
    bytes: u64,
}

fn record_error(e: RecordError) -> CommandError {
    let code = match &e {
        RecordError::NoAudioDevice(_) => "no_audio_device",
        RecordError::Unsupported(_) | RecordError::NoCaptureSupport => "unsupported",
        RecordError::Io(_) | RecordError::DiskFull => "save",
        RecordError::Encoder(_) | RecordError::Stopped => "record",
    };
    CommandError::new(code, e.to_string())
}

/// `rec-YYYYMMDD-HHMMSS` for now, local time.
fn rec_stem() -> String {
    let n = chrono::Local::now();
    let stamp = ::snip::files::stamp([
        n.year().unsigned_abs(),
        n.month(),
        n.day(),
        n.hour(),
        n.minute(),
        n.second(),
    ]);
    format!("rec-{stamp}")
}

/// The tray tooltip while recording.
fn recording_tip(hotkey: &str) -> String {
    match hotkey.trim() {
        "" => "Recording. Esc or a click here stops".to_owned(),
        h => format!("Recording. {h}, Esc or a click here stops"),
    }
}

/// The notification for a finished recording; `cause` is why it ended early.
fn saved_text(name: &str, folder: &str, cause: Option<&str>) -> String {
    match cause {
        Some(c) => format!("{c} Saved {name} in {folder}"),
        None => format!("Saved {name} in {folder}"),
    }
}

fn set_tip(app: &AppHandle, tip: &str) {
    if let Some(tray) = app.tray_by_id(TRAY_ID)
        && let Err(err) = tray.set_tooltip(Some(tip))
    {
        tracing::warn!(%err, "tray tooltip failed");
    }
}

/// Starts recording `area` of the monitor at `origin` with the saved Record options; `ai` is
/// Recording to AI. Blocking.
pub fn begin(
    app: &AppHandle,
    origin: (i32, i32),
    area: Area,
    ai: bool,
) -> Result<(), CommandError> {
    if is_recording() {
        return Err(CommandError::new(
            "recording",
            "A recording is already running.",
        ));
    }
    let state = app.state::<Arc<AppState>>();
    let opts = SnipOptions::from_config(&state.config.load());
    let format = record_format(&opts, ai);
    if format == Format::Mp4Hevc && !::snip::record::sink::probe_hevc() {
        return Err(CommandError::new(
            "hevc",
            "This PC has no HEVC encoder. Choose mp4 or wmv in Settings > Snip > Record.",
        ));
    }
    let dir = snip_files::current_folder(app)?;
    let save = |e: std::io::Error| {
        CommandError::new("save", format!("Could not create the recording file: {e}"))
    };
    std::fs::create_dir_all(&dir).map_err(save)?;
    let (path, file) = ::snip::files::unique_file(&dir, &rec_stem(), format.ext()).map_err(save)?;
    drop(file);
    let cfg = RecordConfig {
        monitor_origin: origin,
        area,
        sound: Sound::parse(&opts.record_sound).unwrap_or_default(),
        format,
        path: path.clone(),
    };
    let recorder = match Recorder::start(cfg) {
        Ok(r) => r,
        Err(e) => {
            if let Err(rm) = std::fs::remove_file(&path) {
                tracing::warn!(%rm, "removing the unused recording file failed");
            }
            return Err(record_error(e));
        }
    };
    *ACTIVE.lock() = Some(Active {
        recorder,
        ai,
        origin,
    });
    tracing::info!("recording started");
    if let Err(err) = crate::hotkey::sync_record_stop(app, true) {
        tracing::warn!(%err.message, "Esc not held; the Record hotkey still stops");
    }
    let hotkey = if ai {
        &opts.ai_video_hotkey
    } else {
        &opts.record_hotkey
    };
    set_tip(app, &recording_tip(hotkey));
    watch(app.clone());
    Ok(())
}

/// Stops the recording when it ends by itself (a write error, a closed window).
fn watch(app: AppHandle) {
    tauri::async_runtime::spawn(async move {
        loop {
            tokio::time::sleep(WATCH).await;
            let ended = match ACTIVE.lock().as_ref() {
                Some(a) => !a.recorder.is_running(),
                None => return,
            };
            if ended {
                stop_with(&app, Stop::Ended);
                return;
            }
        }
    });
}

/// Why a recording stopped.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Stop {
    /// The user stopped it: the hotkey, Esc or the tray.
    User,
    /// Snip or the recording's function was switched off, or the app is closing it.
    Off,
    /// It ended by itself: a write error or a closed window.
    Ended,
}

/// Whether a stopped recording goes to the video model: only a Recording to AI that the user
/// stopped. A recording stopped by an off switch or an error is saved and never sent.
fn uploads(cause: Stop, ai: bool) -> bool {
    ai && cause == Stop::User
}

/// The user stops the recording (hotkey, Esc, tray); also the Esc stop hook.
pub fn stop(app: &AppHandle) {
    stop_with(app, Stop::User);
}

/// Stops the recording, if any, and finalizes it off the calling thread; the result is a
/// notification and `snip://recorded`, then, per [`uploads`], Recording to AI sends the file.
pub fn stop_with(app: &AppHandle, cause: Stop) {
    let Some(Active {
        mut recorder,
        ai,
        origin,
    }) = ACTIVE.lock().take()
    else {
        return;
    };
    let app = app.clone();
    tauri::async_runtime::spawn(async move {
        let done = tauri::async_runtime::spawn_blocking(move || {
            let saved = recorder.stop();
            (saved, recorder.take_error())
        })
        .await;
        release(&app);
        match done {
            Ok((saved, error)) => {
                // A recorder error means it ended by itself, whatever stopped it.
                let stopped = if error.is_some() { Stop::Ended } else { cause };
                if let Some(file) = report(&app, saved, error)
                    && uploads(stopped, ai)
                {
                    crate::snip_ai::send_video(app, file, origin).await;
                }
            }
            Err(err) => {
                tracing::warn!(%err, "recording stop task failed");
                snip::notify(&app, "The recording could not be finished.");
            }
        }
    });
}

/// Finalizes a running recording on the calling thread; for quitting.
pub fn stop_on_exit() {
    if let Some(mut active) = ACTIVE.lock().take()
        && let Err(err) = active.recorder.stop()
    {
        tracing::warn!(%err, "finalizing the recording on exit failed");
    }
}

/// Releases Esc and restores the tray tooltip.
fn release(app: &AppHandle) {
    if let Err(err) = crate::hotkey::sync_record_stop(app, false) {
        tracing::warn!(%err.message, "releasing Esc failed");
    }
    set_tip(app, &app.package_info().name);
}

/// Notifies and emits `snip://recorded`; the saved file, if any.
fn report(
    app: &AppHandle,
    saved: Result<Saved, RecordError>,
    cause: Option<RecordError>,
) -> Option<VideoFile> {
    let saved = match saved {
        Ok(s) => s,
        Err(e) => {
            tracing::warn!(%e, "recording failed");
            snip::notify(app, &e.to_string());
            return None;
        }
    };
    let name = saved
        .path
        .file_name()
        .map_or_else(String::new, |n| n.to_string_lossy().into_owned());
    let folder = saved
        .path
        .parent()
        .map_or_else(String::new, |p| p.display().to_string());
    let cause = cause.map(|c| c.to_string());
    tracing::info!(early = cause.is_some(), "recording saved");
    snip::notify(app, &saved_text(&name, &folder, cause.as_deref()));
    let event = Recorded {
        path: saved.path.to_string_lossy().into_owned(),
        duration_ms: u64::try_from(saved.duration.as_millis()).unwrap_or(u64::MAX),
        bytes: saved.bytes,
    };
    if let Err(err) = app.emit("snip://recorded", &event) {
        tracing::warn!(%err, "emit failed");
    }
    Some(VideoFile {
        name,
        path: event.path,
        bytes: event.bytes,
        duration_ms: event.duration_ms,
    })
}

/// Starts recording `target` of the overlay's capture: hides the overlay first so it is not
/// recorded, then drops the capture; when the recording cannot start, the overlay comes back.
#[tauri::command]
pub async fn snip_record_start(app: AppHandle, target: Target) -> Result<(), CommandError> {
    let (origin, area) = snip::record_area(target)?;
    let ai = snip::session_kind() == Some(SnipFn::AiVideo);
    snip::hide(&app);
    let handle = app.clone();
    let started = blocking(move || {
        std::thread::sleep(HIDE_SETTLE);
        begin(&handle, origin, area, ai)
    })
    .await;
    match started {
        Ok(()) => {
            snip::close(&app);
            Ok(())
        }
        Err(e) => {
            snip::reshow(&app);
            Err(e)
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn press_moves_idle_choosing_recording_idle() {
        // Idle: the press opens the overlay (choosing).
        assert_eq!(press(false, false), Press::Choose);
        // Choosing: a second press does nothing.
        assert_eq!(press(false, true), Press::Ignore);
        // Recording: the press stops it, even if an overlay is open for another function.
        assert_eq!(press(true, false), Press::Stop);
        assert_eq!(press(true, true), Press::Stop);
    }

    #[test]
    fn only_a_user_stop_sends_a_recording_to_ai() {
        assert!(uploads(Stop::User, true));
        assert!(!uploads(Stop::Off, true));
        assert!(!uploads(Stop::Ended, true));
        assert!(!uploads(Stop::User, false));
    }

    #[test]
    fn recording_to_ai_is_always_mp4() {
        let opts = SnipOptions {
            record_format: "wmv".into(),
            ..SnipOptions::default()
        };
        assert_eq!(record_format(&opts, true), Format::Mp4);
        assert_eq!(record_format(&opts, false), Format::Wmv);
        assert_eq!(recording_kind(), None);
    }

    #[test]
    fn stop_without_a_recording_does_nothing() {
        assert!(!is_recording());
        stop_on_exit();
        assert!(!is_recording());
    }

    #[test]
    fn notification_names_the_file_and_folder() {
        assert_eq!(
            saved_text("rec-20261215-093000.mp4", r"D:\Captures", None),
            r"Saved rec-20261215-093000.mp4 in D:\Captures"
        );
        let full = RecordError::DiskFull.to_string();
        assert_eq!(
            saved_text("a.mp4", r"D:\C", Some(&full)),
            format!(r"{full} Saved a.mp4 in D:\C")
        );
        assert_eq!(
            recording_tip("Alt+Shift+R"),
            "Recording. Alt+Shift+R, Esc or a click here stops"
        );
        assert_eq!(recording_tip(""), "Recording. Esc or a click here stops");
    }

    #[test]
    fn errors_keep_their_plain_message() {
        let e = record_error(RecordError::NoAudioDevice("microphone"));
        assert_eq!(e.code, "no_audio_device");
        assert_eq!(
            e.message,
            "No microphone found. Connect one or choose another sound option."
        );
        assert_eq!(record_error(RecordError::DiskFull).code, "save");
        let v = serde_json::to_value(Recorded {
            path: "x.mp4".into(),
            duration_ms: 1500,
            bytes: 9,
        })
        .unwrap();
        assert_eq!(v["durationMs"], 1500);
        let stem = rec_stem();
        assert!(stem.starts_with("rec-") && stem.len() == "rec-YYYYMMDD-HHMMSS".len());
    }
}
