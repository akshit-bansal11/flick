//! The file writer: a Media Foundation sink writer that encodes BGRA frames and PCM audio into
//! fragmented MP4 (H.264 or H.265 with AAC) or ASF (WMV9 with WMA). Fragmented MP4 writes a `moof`
//! per coded sequence (one GOP of about 1 s here), so a crash keeps everything up to the last one.

/// Rounds a side down to an even number of pixels (encoders need even sides), at least 2.
pub fn even(n: u32) -> u32 {
    (n & !1).max(2)
}

/// Video bit rate in bits per second for a size and frame rate: 0.1 bit per pixel per frame,
/// clamped to 1 to 40 Mbit/s.
pub fn bitrate_for(w: u32, h: u32, fps: u32) -> u32 {
    let bits = u64::from(w) * u64::from(h) * u64::from(fps) / 10;
    u32::try_from(bits.clamp(1_000_000, 40_000_000)).unwrap_or(40_000_000)
}

#[cfg(windows)]
pub use imp::{MfSink, probe_hevc};

#[cfg(windows)]
mod imp {
    use std::path::Path;

    use windows::Win32::Media::MediaFoundation::{
        CODECAPI_AVEncMPVGOPSize, ICodecAPI, IMFActivate, IMFAttributes, IMFByteStream,
        IMFMediaType, IMFSinkWriter, MF_MPEG4SINK_MAX_CODED_SEQUENCES_PER_FRAGMENT,
        MF_MT_AUDIO_AVG_BYTES_PER_SECOND, MF_MT_AUDIO_BITS_PER_SAMPLE, MF_MT_AUDIO_BLOCK_ALIGNMENT,
        MF_MT_AUDIO_NUM_CHANNELS, MF_MT_AUDIO_SAMPLES_PER_SECOND, MF_MT_AVG_BITRATE,
        MF_MT_DEFAULT_STRIDE, MF_MT_FRAME_RATE, MF_MT_FRAME_SIZE, MF_MT_INTERLACE_MODE,
        MF_MT_MAJOR_TYPE, MF_MT_MAX_KEYFRAME_SPACING, MF_MT_PIXEL_ASPECT_RATIO, MF_MT_SUBTYPE,
        MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, MF_TRANSCODE_CONTAINERTYPE, MF_VERSION,
        MFAudioFormat_AAC, MFAudioFormat_PCM, MFAudioFormat_WMAudioV9, MFCreateAttributes,
        MFCreateMediaType, MFCreateMemoryBuffer, MFCreateSample, MFCreateSinkWriterFromURL,
        MFMediaType_Audio, MFMediaType_Video, MFSTARTUP_LITE, MFShutdown, MFStartup,
        MFT_CATEGORY_VIDEO_ENCODER, MFT_ENUM_FLAG_ASYNCMFT, MFT_ENUM_FLAG_HARDWARE,
        MFT_ENUM_FLAG_SORTANDFILTER, MFT_ENUM_FLAG_SYNCMFT, MFT_REGISTER_TYPE_INFO, MFTEnumEx,
        MFTranscodeContainerType_ASF, MFTranscodeContainerType_FMPEG4,
        MFTranscodeGetAudioOutputAvailableTypes, MFVideoFormat_H264, MFVideoFormat_HEVC,
        MFVideoFormat_RGB32, MFVideoFormat_WMV3, MFVideoInterlace_Progressive,
    };
    use windows::Win32::System::Com::CoTaskMemFree;
    use windows::Win32::System::Variant::{VARIANT, VT_UI4};
    use windows::core::{GUID, HSTRING, Interface};

    use super::{bitrate_for, even};
    use crate::error::RecordError;
    use crate::record::mixer::{CHANNELS, HNS, RATE, frames_to_hns};
    use crate::record::types::Format;

    /// `HRESULT_FROM_WIN32(ERROR_DISK_FULL)` and `HRESULT_FROM_WIN32(ERROR_HANDLE_DISK_FULL)`.
    const DISK_FULL: [u32; 2] = [0x8007_0070, 0x8007_0027];
    /// AAC at 192 kbit/s (one of the four rates the AAC encoder accepts).
    const AAC_BYTES_PER_SEC: u32 = 24_000;

    pub(crate) fn mf_err(e: windows::core::Error) -> RecordError {
        if DISK_FULL.contains(&(e.code().0 as u32)) {
            RecordError::DiskFull
        } else {
            RecordError::Encoder(e.message())
        }
    }

    fn pack(hi: u32, lo: u32) -> u64 {
        (u64::from(hi) << 32) | u64::from(lo)
    }

    /// Balances one successful `MFStartup`.
    struct MfGuard;

    impl MfGuard {
        fn start() -> Result<Self, RecordError> {
            // SAFETY: MFStartup is reference-counted per process; the guard's Drop balances it.
            unsafe { MFStartup(MF_VERSION, MFSTARTUP_LITE) }.map_err(mf_err)?;
            Ok(Self)
        }
    }

    impl Drop for MfGuard {
        fn drop(&mut self) {
            // SAFETY: paired with the MFStartup in `MfGuard::start`.
            let _ = unsafe { MFShutdown() };
        }
    }

    /// An open recording file. Create, write and finalize on one thread (the caller's, which
    /// must have COM initialised).
    pub struct MfSink {
        writer: IMFSinkWriter,
        video: u32,
        audio: Option<u32>,
        frame_len: usize,
        frame_hns: i64,
        finalized: bool,
        // Declared last so Media Foundation shuts down after the writer is released.
        _mf: MfGuard,
    }

    impl MfSink {
        /// Opens `path` for a `width` x `height` (made even) BGRA video at `fps`, with a
        /// 48 kHz stereo audio track when `with_audio`.
        pub fn create(
            path: &Path,
            width: u32,
            height: u32,
            fps: u32,
            format: Format,
            with_audio: bool,
        ) -> Result<Self, RecordError> {
            let (w, h, fps) = (even(width), even(height), fps.max(1));
            let mf = MfGuard::start()?;
            // SAFETY: plain Media Foundation calls on objects created in this block; every pointer
            // passed (GUIDs, the path string) outlives the call it is passed to.
            unsafe {
                let mut attrs: Option<IMFAttributes> = None;
                MFCreateAttributes(&mut attrs, 3).map_err(mf_err)?;
                let attrs =
                    attrs.ok_or_else(|| RecordError::Encoder("no attribute store".into()))?;
                let container = if format == Format::Wmv {
                    MFTranscodeContainerType_ASF
                } else {
                    MFTranscodeContainerType_FMPEG4
                };
                attrs
                    .SetGUID(&MF_TRANSCODE_CONTAINERTYPE, &container)
                    .map_err(mf_err)?;
                attrs
                    .SetUINT32(&MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, 1)
                    .map_err(mf_err)?;
                // One GOP per fragment: the shortest crash-loss window the sink allows.
                attrs
                    .SetUINT32(&MF_MPEG4SINK_MAX_CODED_SEQUENCES_PER_FRAGMENT, 1)
                    .map_err(mf_err)?;
                let url = HSTRING::from(path.as_os_str());
                let writer = MFCreateSinkWriterFromURL(&url, None::<&IMFByteStream>, &attrs)
                    .map_err(mf_err)?;

                let subtype = match format {
                    Format::Mp4 => MFVideoFormat_H264,
                    Format::Mp4Hevc => MFVideoFormat_HEVC,
                    Format::Wmv => MFVideoFormat_WMV3,
                };
                let out = video_type(subtype, w, h, fps)?;
                out.SetUINT32(&MF_MT_AVG_BITRATE, bitrate_for(w, h, fps))
                    .map_err(mf_err)?;
                out.SetUINT32(&MF_MT_MAX_KEYFRAME_SPACING, fps)
                    .map_err(mf_err)?;
                let video = writer.AddStream(&out).map_err(mf_err)?;
                let input = video_type(MFVideoFormat_RGB32, w, h, fps)?;
                // Positive stride: top-down rows, as Graphics Capture delivers them.
                input
                    .SetUINT32(&MF_MT_DEFAULT_STRIDE, w * 4)
                    .map_err(mf_err)?;
                writer
                    .SetInputMediaType(video, &input, None::<&IMFAttributes>)
                    .map_err(mf_err)?;
                set_gop(&writer, video, fps);

                let audio = if with_audio {
                    let out = if format == Format::Wmv {
                        wma_type()?
                    } else {
                        aac_type()?
                    };
                    let idx = writer.AddStream(&out).map_err(mf_err)?;
                    let pcm = audio_type(MFAudioFormat_PCM)?;
                    let block = CHANNELS as u32 * 2;
                    pcm.SetUINT32(&MF_MT_AUDIO_BLOCK_ALIGNMENT, block)
                        .map_err(mf_err)?;
                    pcm.SetUINT32(&MF_MT_AUDIO_AVG_BYTES_PER_SECOND, block * RATE)
                        .map_err(mf_err)?;
                    writer
                        .SetInputMediaType(idx, &pcm, None::<&IMFAttributes>)
                        .map_err(mf_err)?;
                    Some(idx)
                } else {
                    None
                };
                writer.BeginWriting().map_err(mf_err)?;
                Ok(Self {
                    writer,
                    video,
                    audio,
                    frame_len: w as usize * h as usize * 4,
                    frame_hns: HNS / i64::from(fps),
                    finalized: false,
                    _mf: mf,
                })
            }
        }

        /// Writes one top-down BGRA frame of the sink's (even) size at `ts_hns`.
        pub fn write_video(&mut self, ts_hns: i64, bgra: &[u8]) -> Result<(), RecordError> {
            let frame = bgra
                .get(..self.frame_len)
                .ok_or_else(|| RecordError::Encoder("frame is smaller than the video".into()))?;
            self.write(self.video, ts_hns, self.frame_hns, frame)
        }

        /// Writes interleaved stereo `f32` samples at `ts_hns`. A no-op without an audio track.
        pub fn write_audio(&mut self, ts_hns: i64, samples: &[f32]) -> Result<(), RecordError> {
            let Some(stream) = self.audio else {
                return Ok(());
            };
            if samples.is_empty() {
                return Ok(());
            }
            let pcm: Vec<u8> = samples
                .iter()
                .flat_map(|s| ((s.clamp(-1.0, 1.0) * 32767.0) as i16).to_le_bytes())
                .collect();
            let frames = i64::try_from(samples.len() / CHANNELS).unwrap_or(0);
            self.write(stream, ts_hns, frames_to_hns(frames), &pcm)
        }

        /// Finishes the file. Safe to call more than once; only the first call does anything.
        pub fn finalize(&mut self) -> Result<(), RecordError> {
            if std::mem::replace(&mut self.finalized, true) {
                return Ok(());
            }
            // SAFETY: the writer is valid and was started with BeginWriting.
            unsafe { self.writer.Finalize() }.map_err(mf_err)
        }

        fn write(&self, stream: u32, ts: i64, dur: i64, bytes: &[u8]) -> Result<(), RecordError> {
            let n = u32::try_from(bytes.len())
                .map_err(|_| RecordError::Encoder("sample too large".into()))?;
            // SAFETY: the buffer is created with room for `n` bytes and locked while `bytes` is
            // copied into it; the copy is exactly `n` bytes and the regions cannot overlap.
            unsafe {
                let buf = MFCreateMemoryBuffer(n).map_err(mf_err)?;
                let mut dst = std::ptr::null_mut();
                buf.Lock(&mut dst, None, None).map_err(mf_err)?;
                std::ptr::copy_nonoverlapping(bytes.as_ptr(), dst, bytes.len());
                buf.Unlock().map_err(mf_err)?;
                buf.SetCurrentLength(n).map_err(mf_err)?;
                let sample = MFCreateSample().map_err(mf_err)?;
                sample.AddBuffer(&buf).map_err(mf_err)?;
                sample.SetSampleTime(ts).map_err(mf_err)?;
                sample.SetSampleDuration(dur).map_err(mf_err)?;
                self.writer.WriteSample(stream, &sample).map_err(mf_err)
            }
        }
    }

    impl Drop for MfSink {
        fn drop(&mut self) {
            let _ = self.finalize();
        }
    }

    fn video_type(subtype: GUID, w: u32, h: u32, fps: u32) -> Result<IMFMediaType, RecordError> {
        // SAFETY: a fresh media type; the GUID pointers outlive each call.
        unsafe {
            let t = MFCreateMediaType().map_err(mf_err)?;
            t.SetGUID(&MF_MT_MAJOR_TYPE, &MFMediaType_Video)
                .map_err(mf_err)?;
            t.SetGUID(&MF_MT_SUBTYPE, &subtype).map_err(mf_err)?;
            t.SetUINT32(&MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive.0 as u32)
                .map_err(mf_err)?;
            t.SetUINT64(&MF_MT_FRAME_SIZE, pack(w, h)).map_err(mf_err)?;
            t.SetUINT64(&MF_MT_FRAME_RATE, pack(fps, 1))
                .map_err(mf_err)?;
            t.SetUINT64(&MF_MT_PIXEL_ASPECT_RATIO, pack(1, 1))
                .map_err(mf_err)?;
            Ok(t)
        }
    }

    fn audio_type(subtype: GUID) -> Result<IMFMediaType, RecordError> {
        // SAFETY: a fresh media type; the GUID pointers outlive each call.
        unsafe {
            let t = MFCreateMediaType().map_err(mf_err)?;
            t.SetGUID(&MF_MT_MAJOR_TYPE, &MFMediaType_Audio)
                .map_err(mf_err)?;
            t.SetGUID(&MF_MT_SUBTYPE, &subtype).map_err(mf_err)?;
            t.SetUINT32(&MF_MT_AUDIO_NUM_CHANNELS, CHANNELS as u32)
                .map_err(mf_err)?;
            t.SetUINT32(&MF_MT_AUDIO_SAMPLES_PER_SECOND, RATE)
                .map_err(mf_err)?;
            t.SetUINT32(&MF_MT_AUDIO_BITS_PER_SAMPLE, 16)
                .map_err(mf_err)?;
            Ok(t)
        }
    }

    fn aac_type() -> Result<IMFMediaType, RecordError> {
        let t = audio_type(MFAudioFormat_AAC)?;
        // SAFETY: `t` is a valid media type; the GUID pointer outlives the call.
        unsafe { t.SetUINT32(&MF_MT_AUDIO_AVG_BYTES_PER_SECOND, AAC_BYTES_PER_SEC) }
            .map_err(mf_err)?;
        Ok(t)
    }

    /// WMA output types must be one the encoder lists; take the first 48 kHz stereo one.
    fn wma_type() -> Result<IMFMediaType, RecordError> {
        // SAFETY: the collection and its elements are COM objects owned by this block; the GUID
        // pointers outlive each call.
        unsafe {
            let flags = (MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER).0 as u32;
            let list = MFTranscodeGetAudioOutputAvailableTypes(
                &MFAudioFormat_WMAudioV9,
                flags,
                None::<&IMFAttributes>,
            )
            .map_err(mf_err)?;
            for i in 0..list.GetElementCount().map_err(mf_err)? {
                let Ok(t) = list.GetElement(i).and_then(|u| u.cast::<IMFMediaType>()) else {
                    continue;
                };
                let rate = t.GetUINT32(&MF_MT_AUDIO_SAMPLES_PER_SECOND).unwrap_or(0);
                let ch = t.GetUINT32(&MF_MT_AUDIO_NUM_CHANNELS).unwrap_or(0);
                if rate == RATE && ch == CHANNELS as u32 {
                    return Ok(t);
                }
            }
            Err(RecordError::Encoder(
                "no 48 kHz stereo WMA encoder setting".into(),
            ))
        }
    }

    /// Asks the encoder for a key frame every `frames` frames, so each MP4 fragment is about 1 s.
    /// Best effort: an encoder without `ICodecAPI` keeps its own GOP (`MF_MT_MAX_KEYFRAME_SPACING`
    /// on the output type asks for the same).
    fn set_gop(writer: &IMFSinkWriter, stream: u32, frames: u32) {
        let mut raw = std::ptr::null_mut();
        // SAFETY: GetServiceForStream writes an AddRef'd ICodecAPI pointer into `raw` on success,
        // which `from_raw` takes ownership of. The VARIANT is zeroed and only its VT_UI4 fields are
        // set, so it owns nothing that needs clearing.
        unsafe {
            if writer
                .GetServiceForStream(stream, &GUID::zeroed(), &ICodecAPI::IID, &mut raw)
                .is_err()
                || raw.is_null()
            {
                return;
            }
            let api = ICodecAPI::from_raw(raw);
            let mut v = VARIANT::default();
            (*v.Anonymous.Anonymous).vt = VT_UI4;
            (*v.Anonymous.Anonymous).Anonymous.ulVal = frames;
            let _ = api.SetValue(&CODECAPI_AVEncMPVGOPSize, &v);
        }
    }

    /// Whether this PC has an HEVC (H.265) video encoder, hardware or software.
    pub fn probe_hevc() -> bool {
        let Ok(_mf) = MfGuard::start() else {
            return false;
        };
        let info = MFT_REGISTER_TYPE_INFO {
            guidMajorType: MFMediaType_Video,
            guidSubtype: MFVideoFormat_HEVC,
        };
        let flags = MFT_ENUM_FLAG_SYNCMFT
            | MFT_ENUM_FLAG_ASYNCMFT
            | MFT_ENUM_FLAG_HARDWARE
            | MFT_ENUM_FLAG_SORTANDFILTER;
        let mut list: *mut Option<IMFActivate> = std::ptr::null_mut();
        let mut count = 0u32;
        // SAFETY: MFTEnumEx fills `list` with `count` activation objects in a CoTaskMemAlloc'd
        // array; each is released by drop_in_place and the array is freed with CoTaskMemFree.
        unsafe {
            let ok = MFTEnumEx(
                MFT_CATEGORY_VIDEO_ENCODER,
                flags,
                None,
                Some(&raw const info),
                &mut list,
                &mut count,
            )
            .is_ok();
            if list.is_null() {
                return false;
            }
            for i in 0..count as usize {
                std::ptr::drop_in_place(list.add(i));
            }
            CoTaskMemFree(Some(list as *const _));
            ok && count > 0
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn even_rounds_down() {
        assert_eq!(even(1921), 1920);
        assert_eq!(even(1080), 1080);
        assert_eq!(even(1), 2);
        assert_eq!(even(0), 2);
    }

    #[test]
    fn bitrate_grows_with_size_and_rate() {
        let sizes = [
            (320, 240),
            (1280, 720),
            (1920, 1080),
            (3840, 2160),
            (7680, 4320),
        ];
        let rates: Vec<u32> = sizes.iter().map(|(w, h)| bitrate_for(*w, *h, 30)).collect();
        assert!(rates.windows(2).all(|p| p[0] <= p[1]));
        assert!(bitrate_for(1920, 1080, 30) < bitrate_for(1920, 1080, 60));
        assert_eq!(bitrate_for(16, 16, 1), 1_000_000);
        assert_eq!(bitrate_for(7680, 4320, 60), 40_000_000);
    }

    /// Real encoder check, run on a device: `FLICK_MF_TESTS=1 cargo test -p snip -- --ignored`.
    #[cfg(windows)]
    #[test]
    #[ignore = "needs a Media Foundation H.264 encoder; set FLICK_MF_TESTS=1"]
    fn writes_fragmented_mp4() {
        use crate::record::{mixer::HNS, mp4, types::Format};
        if std::env::var("FLICK_MF_TESTS").as_deref() != Ok("1") {
            return;
        }
        use windows::Win32::System::WinRT::{RO_INIT_MULTITHREADED, RoInitialize};
        // SAFETY: apartment init on this test thread; an error means it is already initialised.
        let _ = unsafe { RoInitialize(RO_INIT_MULTITHREADED) };
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("t.mp4");
        let (w, h, fps) = (320u32, 240u32, 30u32);
        let mut sink = MfSink::create(&path, w, h, fps, Format::Mp4, true).unwrap();
        for i in 0..60u32 {
            let frame = vec![(i * 4) as u8; (w * h * 4) as usize];
            let ts = i64::from(i) * HNS / i64::from(fps);
            sink.write_video(ts, &frame).unwrap();
            sink.write_audio(ts, &vec![0.1; 1600 * 2]).unwrap();
            if i == 45 {
                let partial = std::fs::read(&path).unwrap();
                let half = &partial[..partial.len() / 2];
                assert!(!mp4::boxes(half).is_empty(), "a mid-write prefix parses");
            }
        }
        sink.finalize().unwrap();
        drop(sink);
        let data = std::fs::read(&path).unwrap();
        assert!(mp4::is_fragmented(&data));
    }
}
