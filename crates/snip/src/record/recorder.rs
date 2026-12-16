//! The recorder: capture threads feed one writer thread that writes each frame and audio chunk
//! to the file as it arrives (nothing is held for the whole clip). Stopping, a write error or a
//! lost source finalizes what exists.

use std::collections::VecDeque;
use std::path::PathBuf;
use std::sync::mpsc::{Receiver, SyncSender, sync_channel};
use std::sync::{Arc, Mutex, PoisonError};
use std::thread::JoinHandle;
use std::time::{Duration, Instant};

use super::Msg;
use super::mixer::{AudioTimeline, CHANNELS, frames_to_hns, mix};
use super::types::RecordConfig;
use crate::error::RecordError;

/// Messages the capture threads may queue before the newest video frames are dropped.
const QUEUE: usize = 256;
/// How far a silent source (loopback with nothing playing) may lag the video before its gap is
/// filled with silence, so the other source keeps flowing.
const AUDIO_LAG_HNS: i64 = 2_000_000;

/// Where recorded media goes: the Media Foundation file, or a test double.
pub trait Sink {
    /// Writes one top-down BGRA frame.
    fn write_video(&mut self, ts_hns: i64, bgra: &[u8]) -> Result<(), RecordError>;
    /// Writes interleaved stereo `f32` samples.
    fn write_audio(&mut self, ts_hns: i64, samples: &[f32]) -> Result<(), RecordError>;
    /// Finishes the file.
    fn finalize(&mut self) -> Result<(), RecordError>;
}

#[cfg(windows)]
impl Sink for super::sink::MfSink {
    fn write_video(&mut self, ts_hns: i64, bgra: &[u8]) -> Result<(), RecordError> {
        super::sink::MfSink::write_video(self, ts_hns, bgra)
    }
    fn write_audio(&mut self, ts_hns: i64, samples: &[f32]) -> Result<(), RecordError> {
        super::sink::MfSink::write_audio(self, ts_hns, samples)
    }
    fn finalize(&mut self) -> Result<(), RecordError> {
        super::sink::MfSink::finalize(self)
    }
}

/// A finished recording.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Saved {
    /// The file.
    pub path: PathBuf,
    /// How long the recording ran.
    pub duration: Duration,
    /// File size.
    pub bytes: u64,
}

/// Mixes any number of audio sources onto one track on the recording clock.
#[derive(Debug)]
pub struct Mixdown {
    lines: Vec<(AudioTimeline, VecDeque<f32>)>,
    written: i64,
}

impl Mixdown {
    /// A mixdown of `sources` sources, numbered from 0.
    pub fn new(sources: usize) -> Self {
        Self {
            lines: (0..sources)
                .map(|_| (AudioTimeline::new(), VecDeque::new()))
                .collect(),
            written: 0,
        }
    }

    /// Adds a chunk from `source` captured at `ts_hns`. Unknown sources are ignored.
    pub fn push(&mut self, source: usize, ts_hns: i64, samples: &[f32]) {
        if let Some((t, buf)) = self.lines.get_mut(source) {
            buf.extend(t.push(ts_hns, samples));
        }
    }

    /// Fills every source that has nothing up to `ts_hns` with silence.
    pub fn advance(&mut self, ts_hns: i64) {
        for (t, buf) in &mut self.lines {
            buf.extend(t.push(ts_hns, &[]));
        }
    }

    /// The mixed samples every source has reached, with their start time.
    pub fn take(&mut self) -> Option<(i64, Vec<f32>)> {
        let n = self.lines.iter().map(|(_, b)| b.len()).min()?;
        let n = n - n % CHANNELS;
        if n == 0 {
            return None;
        }
        let out = self
            .lines
            .iter_mut()
            .map(|(_, b)| b.drain(..n).collect::<Vec<f32>>())
            .reduce(|a, b| mix(&a, &b))?;
        let ts = frames_to_hns(self.written);
        self.written += i64::try_from(n / CHANNELS).unwrap_or(0);
        Some((ts, out))
    }
}

/// The queue the capture threads send to; give the receiver to [`Recorder::from_parts`].
pub fn channel() -> (SyncSender<Msg>, Receiver<Msg>) {
    sync_channel(QUEUE)
}

/// A recording in progress. Stop it with [`stop`](Self::stop); dropping it stops it too.
pub struct Recorder {
    writer: Option<JoinHandle<Result<(), RecordError>>>,
    sources: Vec<Box<dyn Send>>,
    error: Arc<Mutex<Option<RecordError>>>,
    path: PathBuf,
    started: Instant,
    saved: Option<Result<Saved, RecordError>>,
}

impl Recorder {
    /// Starts recording `cfg`: the capture and audio sources first (a missing microphone refuses
    /// to start and writes nothing), then the file.
    #[cfg(windows)]
    pub fn start(cfg: RecordConfig) -> Result<Self, RecordError> {
        use super::audio::AudioSource;
        use super::capture::{FPS, FrameSource};
        use super::now_hns;
        use super::sink::MfSink;

        let base = now_hns();
        let (tx, rx) = channel();
        let video = FrameSource::start(cfg.area, cfg.monitor_origin, base, tx.clone())?;
        let (w, h) = video.size();
        let mut sources: Vec<Box<dyn Send>> = vec![Box::new(video)];
        let mut audio = 0;
        if cfg.sound.mic() {
            sources.push(Box::new(AudioSource::mic(audio, base, tx.clone())?));
            audio += 1;
        }
        if cfg.sound.system() {
            sources.push(Box::new(AudioSource::loopback(audio, base, tx.clone())?));
            audio += 1;
        }
        drop(tx);
        let (path, format) = (cfg.path.clone(), cfg.format);
        let make = move || {
            use windows::Win32::System::WinRT::{RO_INIT_MULTITHREADED, RoInitialize};
            // SAFETY: apartment init for the writer thread; an error means it is already
            // initialised.
            let _ = unsafe { RoInitialize(RO_INIT_MULTITHREADED) };
            MfSink::create(&path, w, h, FPS, format, audio > 0)
        };
        let mut rec = Self::from_parts(make, rx, audio, cfg.path)?;
        rec.sources = sources;
        Ok(rec)
    }

    /// Recording is Windows-only for now.
    #[cfg(not(windows))]
    pub fn start(_cfg: RecordConfig) -> Result<Self, RecordError> {
        Err(RecordError::Unsupported(
            "recording is only built for Windows so far".into(),
        ))
    }

    /// Starts the writer thread: `make` opens the sink on that thread, then everything sent on
    /// the [`channel`] whose receiver is `rx` is written, with `audio_sources` audio sources
    /// mixed. Writing ends when every sender is gone, a source reports [`Msg::Lost`] or a write
    /// fails; the file is then finalized.
    pub fn from_parts<S, F>(
        make: F,
        rx: Receiver<Msg>,
        audio_sources: usize,
        path: PathBuf,
    ) -> Result<Self, RecordError>
    where
        S: Sink,
        F: FnOnce() -> Result<S, RecordError> + Send + 'static,
    {
        let error = Arc::new(Mutex::new(None));
        let slot = Arc::clone(&error);
        let (ready_tx, ready_rx) = sync_channel(1);
        let writer = std::thread::Builder::new()
            .name("record-writer".into())
            .spawn(move || match make() {
                Ok(sink) => {
                    let _ = ready_tx.send(Ok(()));
                    write_all(sink, rx, audio_sources, &slot)
                }
                Err(e) => {
                    let _ = ready_tx.send(Err(e.clone()));
                    Err(e)
                }
            })
            .map_err(|e| RecordError::Encoder(e.to_string()))?;
        ready_rx
            .recv()
            .map_err(|_| RecordError::Encoder("the writer thread ended".into()))??;
        Ok(Self {
            writer: Some(writer),
            sources: Vec::new(),
            error,
            path,
            started: Instant::now(),
            saved: None,
        })
    }

    /// Whether the recording is still writing. `false` after a write error or a lost source;
    /// [`take_error`](Self::take_error) says why, and [`stop`](Self::stop) still returns the file.
    pub fn is_running(&self) -> bool {
        self.writer.as_ref().is_some_and(|w| !w.is_finished())
    }

    /// The error that ended the recording early, once.
    pub fn take_error(&self) -> Option<RecordError> {
        self.error
            .lock()
            .unwrap_or_else(PoisonError::into_inner)
            .take()
    }

    /// Stops capturing and finalizes the file. Calling it again returns the same result.
    pub fn stop(&mut self) -> Result<Saved, RecordError> {
        if let Some(saved) = &self.saved {
            return saved.clone();
        }
        // Dropping the sources stops and joins their threads, which closes the queue.
        self.sources.clear();
        let done = match self.writer.take() {
            Some(w) => w
                .join()
                .unwrap_or_else(|_| Err(RecordError::Encoder("the writer stopped".into()))),
            None => Err(RecordError::Stopped),
        };
        let saved = done.map(|()| Saved {
            bytes: std::fs::metadata(&self.path).map_or(0, |m| m.len()),
            path: self.path.clone(),
            duration: self.started.elapsed(),
        });
        self.saved = Some(saved.clone());
        saved
    }
}

impl Drop for Recorder {
    fn drop(&mut self) {
        let _ = self.stop();
    }
}

/// The writer thread: writes until the queue closes or something fails, then finalizes.
fn write_all<S: Sink>(
    mut sink: S,
    rx: Receiver<Msg>,
    audio_sources: usize,
    error: &Mutex<Option<RecordError>>,
) -> Result<(), RecordError> {
    let mut mixdown = Mixdown::new(audio_sources);
    if let Err(e) = write_loop(&mut sink, &rx, &mut mixdown) {
        *error.lock().unwrap_or_else(PoisonError::into_inner) = Some(e);
    }
    // Closing the queue tells the capture threads to stop.
    drop(rx);
    sink.finalize()
}

fn write_loop<S: Sink>(
    sink: &mut S,
    rx: &Receiver<Msg>,
    mixdown: &mut Mixdown,
) -> Result<(), RecordError> {
    for msg in rx {
        match msg {
            Msg::Video(f) => {
                mixdown.advance(f.ts_hns - AUDIO_LAG_HNS);
                sink.write_video(f.ts_hns, &f.bgra)?;
            }
            Msg::Audio(c) => mixdown.push(c.source, c.ts_hns, &c.samples),
            Msg::Lost(e) => return Err(e),
        }
        while let Some((ts, samples)) = mixdown.take() {
            sink.write_audio(ts, &samples)?;
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::record::mixer::HNS;
    use crate::record::{Chunk, Frame};

    const MS: i64 = 10_000;

    #[derive(Default)]
    struct Log {
        video: Vec<i64>,
        audio: Vec<(i64, usize)>,
        finalized: usize,
    }

    struct FakeSink {
        log: Arc<Mutex<Log>>,
        fail_at: Option<usize>,
    }

    impl Sink for FakeSink {
        fn write_video(&mut self, ts: i64, _: &[u8]) -> Result<(), RecordError> {
            let mut log = self.log.lock().unwrap();
            if self.fail_at == Some(log.video.len()) {
                return Err(RecordError::DiskFull);
            }
            log.video.push(ts);
            Ok(())
        }
        fn write_audio(&mut self, ts: i64, s: &[f32]) -> Result<(), RecordError> {
            self.log.lock().unwrap().audio.push((ts, s.len()));
            Ok(())
        }
        fn finalize(&mut self) -> Result<(), RecordError> {
            self.log.lock().unwrap().finalized += 1;
            Ok(())
        }
    }

    fn start(fail_at: Option<usize>, audio: usize) -> (Recorder, SyncSender<Msg>, Arc<Mutex<Log>>) {
        let log = Arc::new(Mutex::new(Log::default()));
        let (tx, rx) = channel();
        let sink_log = Arc::clone(&log);
        let make = move || {
            Ok(FakeSink {
                log: sink_log,
                fail_at,
            })
        };
        let rec = Recorder::from_parts(make, rx, audio, PathBuf::from("none.mp4")).unwrap();
        (rec, tx, log)
    }

    fn video(i: i64) -> Msg {
        Msg::Video(Frame {
            ts_hns: i * HNS / 30,
            bgra: vec![0; 16],
        })
    }

    fn audio(source: usize, ts_hns: i64, ms: usize) -> Msg {
        Msg::Audio(Chunk {
            source,
            ts_hns,
            samples: vec![0.1; ms * 48 * CHANNELS],
        })
    }

    #[test]
    fn stop_is_idempotent() {
        let (mut rec, tx, log) = start(None, 0);
        tx.send(video(0)).unwrap();
        drop(tx);
        let first = rec.stop().unwrap();
        assert_eq!(rec.stop().unwrap(), first);
        drop(rec);
        assert_eq!(log.lock().unwrap().finalized, 1);
    }

    #[test]
    fn sink_error_stops_and_keeps_the_file() {
        let (mut rec, tx, log) = start(Some(2), 0);
        for i in 0..5 {
            let _ = tx.try_send(video(i));
        }
        drop(tx);
        assert!(rec.stop().is_ok());
        assert_eq!(rec.take_error(), Some(RecordError::DiskFull));
        assert!(!rec.is_running());
        let log = log.lock().unwrap();
        assert_eq!(log.video.len(), 2);
        assert_eq!(log.finalized, 1);
    }

    #[test]
    fn lost_source_ends_the_recording() {
        let (mut rec, tx, log) = start(None, 0);
        tx.send(video(0)).unwrap();
        tx.send(Msg::Lost(RecordError::Stopped)).unwrap();
        let _ = tx.try_send(video(1));
        drop(tx);
        assert!(rec.stop().is_ok());
        assert_eq!(rec.take_error(), Some(RecordError::Stopped));
        assert_eq!(log.lock().unwrap().video, [0]);
    }

    #[test]
    fn frames_and_audio_reach_the_sink_in_order() {
        let (mut rec, tx, log) = start(None, 1);
        for i in 0..6 {
            tx.send(video(i)).unwrap();
            tx.send(audio(0, i * 10 * MS, 10)).unwrap();
        }
        drop(tx);
        rec.stop().unwrap();
        let log = log.lock().unwrap();
        assert_eq!(log.video.len(), 6);
        assert!(log.video.windows(2).all(|p| p[0] < p[1]));
        assert!(!log.audio.is_empty());
        assert!(log.audio.windows(2).all(|p| p[0].0 < p[1].0));
        assert_eq!(log.audio[0].0, 0);
    }

    #[test]
    fn drop_without_stop_finalizes_once() {
        let (rec, tx, log) = start(None, 0);
        tx.send(video(0)).unwrap();
        drop(tx);
        drop(rec);
        assert_eq!(log.lock().unwrap().finalized, 1);
    }

    #[test]
    fn mixdown_mixes_and_pads_a_silent_source() {
        let mut m = Mixdown::new(2);
        m.push(0, 0, &vec![0.25; 480 * CHANNELS]);
        assert!(m.take().is_none(), "waits for the second source");
        m.push(1, 0, &vec![0.5; 480 * CHANNELS]);
        let (ts, out) = m.take().unwrap();
        assert_eq!((ts, out.len()), (0, 480 * CHANNELS));
        assert!(out.iter().all(|s| *s == 0.75));
        // Source 1 goes silent; the video clock pads it.
        m.push(0, 10 * MS, &vec![0.25; 480 * CHANNELS]);
        m.advance(30 * MS);
        let (ts, out) = m.take().unwrap();
        assert_eq!(ts, 10 * MS);
        assert!(out.iter().all(|s| *s == 0.25));
    }
}
