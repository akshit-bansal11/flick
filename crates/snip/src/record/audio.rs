//! The audio sources: the default microphone and the default speakers' loopback through WASAPI,
//! in shared mode, converted by the audio engine to 48 kHz stereo `f32`. Chunks carry
//! performance-counter timestamps, the same clock as the video frames. Loopback sends nothing
//! while nothing plays; the writer's [`AudioTimeline`](super::mixer::AudioTimeline) fills the gap.

/// Little-endian `f32` samples from raw bytes; a trailing partial sample is ignored.
pub fn f32_from_bytes(bytes: &[u8]) -> Vec<f32> {
    bytes
        .as_chunks::<4>()
        .0
        .iter()
        .map(|b| f32::from_le_bytes(*b))
        .collect()
}

#[cfg(windows)]
pub use imp::AudioSource;

#[cfg(windows)]
mod imp {
    use std::sync::Arc;
    use std::sync::atomic::{AtomicBool, Ordering};
    use std::sync::mpsc::{SyncSender, TrySendError, sync_channel};
    use std::thread::JoinHandle;
    use std::time::Duration;

    use windows::Win32::Media::Audio::{
        AUDCLNT_BUFFERFLAGS_SILENT, AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM,
        AUDCLNT_STREAMFLAGS_LOOPBACK, AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY, EDataFlow,
        IAudioCaptureClient, IAudioClient, IMMDeviceEnumerator, MMDeviceEnumerator, WAVEFORMATEX,
        eCapture, eConsole, eRender,
    };
    use windows::Win32::System::Com::{CLSCTX_ALL, CoCreateInstance};
    use windows::Win32::System::WinRT::{RO_INIT_MULTITHREADED, RoInitialize};
    use windows::core::IUnknown;

    use super::f32_from_bytes;
    use crate::error::RecordError;
    use crate::record::mixer::{CHANNELS, RATE};
    use crate::record::{Chunk, Msg};

    /// `WAVE_FORMAT_IEEE_FLOAT`.
    const FLOAT_TAG: u16 = 3;
    /// Engine buffer: 200 ms, so a 10 ms poll never overflows it.
    const BUFFER_HNS: i64 = 2_000_000;
    const POLL: Duration = Duration::from_millis(10);

    fn audio_err(e: windows::core::Error) -> RecordError {
        RecordError::Encoder(e.message())
    }

    /// A running audio capture. Dropping it stops the capture and joins its thread.
    pub struct AudioSource {
        stop: Arc<AtomicBool>,
        thread: Option<JoinHandle<()>>,
    }

    impl AudioSource {
        /// Captures the default microphone, sending [`Msg::Audio`] chunks tagged `source` and
        /// stamped against `base_hns` to `tx`.
        pub fn mic(source: usize, base_hns: i64, tx: SyncSender<Msg>) -> Result<Self, RecordError> {
            Self::start(eCapture, false, source, base_hns, tx)
        }

        /// Captures what the default speakers play (loopback), like [`mic`](Self::mic).
        pub fn loopback(
            source: usize,
            base_hns: i64,
            tx: SyncSender<Msg>,
        ) -> Result<Self, RecordError> {
            Self::start(eRender, true, source, base_hns, tx)
        }

        fn start(
            flow: EDataFlow,
            loopback: bool,
            source: usize,
            base: i64,
            tx: SyncSender<Msg>,
        ) -> Result<Self, RecordError> {
            let stop = Arc::new(AtomicBool::new(false));
            let (ready_tx, ready_rx) = sync_channel(1);
            let flag = Arc::clone(&stop);
            let thread = std::thread::Builder::new()
                .name("record-audio".into())
                .spawn(move || {
                    // SAFETY: apartment init for this thread; an error means it is already
                    // initialised.
                    let _ = unsafe { RoInitialize(RO_INIT_MULTITHREADED) };
                    let stream = match Stream::open(flow, loopback) {
                        Ok(s) => s,
                        Err(e) => {
                            let _ = ready_tx.send(Err(e));
                            return;
                        }
                    };
                    let _ = ready_tx.send(Ok(()));
                    stream.run(source, base, &tx, &flag);
                })
                .map_err(|e| RecordError::Encoder(e.to_string()))?;
            ready_rx
                .recv()
                .map_err(|_| RecordError::Encoder("the audio thread ended".into()))??;
            Ok(Self {
                stop,
                thread: Some(thread),
            })
        }
    }

    impl Drop for AudioSource {
        fn drop(&mut self) {
            self.stop.store(true, Ordering::Relaxed);
            if let Some(t) = self.thread.take() {
                let _ = t.join();
            }
        }
    }

    struct Stream {
        client: IAudioClient,
        capture: IAudioCaptureClient,
    }

    impl Stream {
        fn open(flow: EDataFlow, loopback: bool) -> Result<Self, RecordError> {
            let missing = if loopback { "speakers" } else { "microphone" };
            let block = (CHANNELS * 4) as u16;
            let format = WAVEFORMATEX {
                wFormatTag: FLOAT_TAG,
                nChannels: CHANNELS as u16,
                nSamplesPerSec: RATE,
                nAvgBytesPerSec: RATE * u32::from(block),
                nBlockAlign: block,
                wBitsPerSample: 32,
                cbSize: 0,
            };
            let mut flags =
                AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
            if loopback {
                flags |= AUDCLNT_STREAMFLAGS_LOOPBACK;
            }
            // SAFETY: COM calls on objects created here; `format` outlives Initialize, which
            // copies it.
            unsafe {
                let devices: IMMDeviceEnumerator =
                    CoCreateInstance(&MMDeviceEnumerator, None::<&IUnknown>, CLSCTX_ALL)
                        .map_err(audio_err)?;
                let device = devices
                    .GetDefaultAudioEndpoint(flow, eConsole)
                    .map_err(|_| RecordError::NoAudioDevice(missing))?;
                let client: IAudioClient = device.Activate(CLSCTX_ALL, None).map_err(audio_err)?;
                client
                    .Initialize(
                        AUDCLNT_SHAREMODE_SHARED,
                        flags,
                        BUFFER_HNS,
                        0,
                        &format,
                        None,
                    )
                    .map_err(audio_err)?;
                let capture: IAudioCaptureClient = client.GetService().map_err(audio_err)?;
                client.Start().map_err(audio_err)?;
                Ok(Self { client, capture })
            }
        }

        fn run(&self, source: usize, base: i64, tx: &SyncSender<Msg>, stop: &AtomicBool) {
            while !stop.load(Ordering::Relaxed) {
                std::thread::sleep(POLL);
                match self.drain(source, base, tx) {
                    Ok(true) => {}
                    Ok(false) => break,
                    Err(e) => {
                        let _ = tx.send(Msg::Lost(e));
                        break;
                    }
                }
            }
            // SAFETY: the client was started in `open`.
            let _ = unsafe { self.client.Stop() };
        }

        /// Sends every waiting packet. `Ok(false)` when the writer has gone.
        fn drain(
            &self,
            source: usize,
            base: i64,
            tx: &SyncSender<Msg>,
        ) -> Result<bool, RecordError> {
            // SAFETY: GetBuffer hands out `frames` frames of `CHANNELS` f32 samples at `data`,
            // valid until ReleaseBuffer, and they are copied out before it is called.
            unsafe {
                while self.capture.GetNextPacketSize().map_err(audio_err)? > 0 {
                    let mut data = std::ptr::null_mut();
                    let (mut frames, mut flags, mut qpc) = (0u32, 0u32, 0u64);
                    self.capture
                        .GetBuffer(&mut data, &mut frames, &mut flags, None, Some(&mut qpc))
                        .map_err(audio_err)?;
                    let len = frames as usize * CHANNELS;
                    let samples =
                        if (flags & AUDCLNT_BUFFERFLAGS_SILENT.0 as u32) != 0 || data.is_null() {
                            vec![0.0; len]
                        } else {
                            f32_from_bytes(std::slice::from_raw_parts(data, len * 4))
                        };
                    self.capture.ReleaseBuffer(frames).map_err(audio_err)?;
                    let chunk = Chunk {
                        source,
                        ts_hns: qpc as i64 - base,
                        samples,
                    };
                    // A full queue drops the chunk; the timeline pads the gap with silence.
                    if let Err(TrySendError::Disconnected(_)) = tx.try_send(Msg::Audio(chunk)) {
                        return Ok(false);
                    }
                }
            }
            Ok(true)
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::record::mixer::{AudioTimeline, CHANNELS};

    #[test]
    fn bytes_become_samples() {
        let mut bytes = Vec::new();
        for s in [0.5f32, -1.0, 0.25] {
            bytes.extend_from_slice(&s.to_le_bytes());
        }
        bytes.push(7);
        assert_eq!(f32_from_bytes(&bytes), [0.5, -1.0, 0.25]);
        assert!(f32_from_bytes(&[1, 2]).is_empty());
    }

    #[test]
    fn loopback_silence_becomes_a_padded_gap() {
        // Loopback sends 10 ms, then nothing for 1 s while nothing plays, then 10 ms more.
        let mut t = AudioTimeline::new();
        let ten_ms = vec![0.3f32; 480 * CHANNELS];
        let first = t.push(0, &ten_ms);
        let second = t.push(10_100_000, &ten_ms);
        assert_eq!(first.len() + second.len(), (480 + 48_000 + 480) * CHANNELS);
        assert!(second[..48_000 * CHANNELS].iter().all(|s| *s == 0.0));
    }

    /// Device check: `cargo test -p snip -- --ignored audio_smoke`.
    #[cfg(windows)]
    #[test]
    #[ignore = "needs a default microphone"]
    fn audio_smoke() {
        use crate::record::{Msg, now_hns};
        let (tx, rx) = std::sync::mpsc::sync_channel(1024);
        let src = AudioSource::mic(0, now_hns(), tx).unwrap();
        std::thread::sleep(std::time::Duration::from_millis(500));
        drop(src);
        assert!(rx.try_iter().any(|m| matches!(m, Msg::Audio(_))));
    }
}
