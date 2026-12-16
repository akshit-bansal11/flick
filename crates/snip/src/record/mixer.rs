//! Software audio: mixing two sources and keeping audio on the video clock. Samples are
//! interleaved stereo `f32` at 48 kHz.

/// Sample rate of every audio stream in a recording.
pub const RATE: u32 = 48_000;
/// Channels of every audio stream in a recording (interleaved).
pub const CHANNELS: usize = 2;
/// 100-ns units per second, the unit of every timestamp here.
pub const HNS: i64 = 10_000_000;

/// Gaps or overlaps up to this many frames (10 ms) are clock jitter and are ignored.
const TOLERANCE: i64 = RATE as i64 / 100;

/// Longest silence one push may pad (5 s), so a timestamp jump cannot allocate hours of audio.
const MAX_GAP: i64 = RATE as i64 * 5;

/// Sums two sample buffers and clamps to [-1, 1]. The shorter one counts as silence past its end.
pub fn mix(a: &[f32], b: &[f32]) -> Vec<f32> {
    (0..a.len().max(b.len()))
        .map(|i| {
            let s = a.get(i).copied().unwrap_or(0.0) + b.get(i).copied().unwrap_or(0.0);
            s.clamp(-1.0, 1.0)
        })
        .collect()
}

/// Places audio chunks on the recording clock: a gap is filled with silence, an overlap is
/// dropped, so the output is one contiguous stream that starts at time 0.
#[derive(Debug, Default)]
pub struct AudioTimeline {
    /// Frames emitted so far (one frame = one sample per channel).
    cursor: i64,
}

impl AudioTimeline {
    /// A timeline at time 0.
    pub fn new() -> Self {
        Self::default()
    }

    /// Time of the next sample that [`push`](Self::push) returns, in 100-ns units.
    pub fn position_hns(&self) -> i64 {
        frames_to_hns(self.cursor)
    }

    /// Takes a chunk captured at `ts_hns` (relative to the recording start) and returns the
    /// samples to append: leading silence for a gap, minus the part that overlaps what was already
    /// emitted. An empty `samples` only pads up to `ts_hns`.
    pub fn push(&mut self, ts_hns: i64, samples: &[f32]) -> Vec<f32> {
        let frames = samples.len() / CHANNELS;
        let diff = hns_to_frames(ts_hns) - self.cursor;
        let mut out = Vec::new();
        if diff > TOLERANCE {
            out.resize(frame_len(diff.min(MAX_GAP)), 0.0);
        }
        let skip = if diff < -TOLERANCE {
            usize::try_from(-diff).unwrap_or(usize::MAX).min(frames)
        } else {
            0
        };
        out.extend_from_slice(&samples[skip * CHANNELS..frames * CHANNELS]);
        self.cursor += i64::try_from(out.len() / CHANNELS).unwrap_or(i64::MAX);
        out
    }
}

/// Frames to 100-ns units.
pub fn frames_to_hns(frames: i64) -> i64 {
    (i128::from(frames) * i128::from(HNS) / i128::from(RATE)) as i64
}

fn hns_to_frames(hns: i64) -> i64 {
    (i128::from(hns) * i128::from(RATE) / i128::from(HNS)) as i64
}

fn frame_len(frames: i64) -> usize {
    usize::try_from(frames).unwrap_or(0) * CHANNELS
}

#[cfg(test)]
mod tests {
    use super::*;

    const MS: i64 = 10_000;

    fn chunk(ms: usize, v: f32) -> Vec<f32> {
        vec![v; ms * 48 * CHANNELS]
    }

    #[test]
    fn mix_sums_and_clamps() {
        assert_eq!(
            mix(&[0.25, 0.9, -0.9], &[0.25, 0.5, -0.5]),
            [0.5, 1.0, -1.0]
        );
    }

    #[test]
    fn mix_pads_the_shorter_side() {
        assert_eq!(mix(&[0.1], &[0.2, 0.3]), [0.1 + 0.2, 0.3]);
        assert_eq!(mix(&[], &[0.4]), [0.4]);
        assert!(mix(&[], &[]).is_empty());
    }

    #[test]
    fn timeline_pads_a_gap_with_silence() {
        let mut t = AudioTimeline::new();
        assert_eq!(t.push(0, &chunk(10, 0.5)).len(), 480 * CHANNELS);
        let out = t.push(50 * MS, &chunk(10, 0.5));
        // 40 ms of zeros, then the chunk.
        assert_eq!(out.len(), (1920 + 480) * CHANNELS);
        assert!(out[..1920 * CHANNELS].iter().all(|s| *s == 0.0));
        assert!(out[1920 * CHANNELS..].iter().all(|s| *s == 0.5));
        assert_eq!(t.position_hns(), 60 * MS);
    }

    #[test]
    fn timeline_caps_a_huge_gap() {
        let mut t = AudioTimeline::new();
        let out = t.push(3_600_000 * MS, &chunk(10, 0.5));
        assert_eq!(out.len(), (5 * 48_000 + 480) * CHANNELS);
    }

    #[test]
    fn timeline_drops_an_overlap() {
        let mut t = AudioTimeline::new();
        t.push(0, &chunk(20, 0.5));
        assert!(t.push(0, &chunk(20, 0.7)).is_empty());
        let out = t.push(0, &chunk(30, 0.9));
        assert_eq!(out.len(), 480 * CHANNELS);
        assert_eq!(t.position_hns(), 30 * MS);
    }

    #[test]
    fn timeline_ignores_jitter() {
        let mut t = AudioTimeline::new();
        t.push(0, &chunk(10, 0.5));
        assert_eq!(t.push(13 * MS, &chunk(10, 0.5)).len(), 480 * CHANNELS);
        assert_eq!(t.push(15 * MS, &chunk(10, 0.5)).len(), 480 * CHANNELS);
    }

    #[test]
    fn timeline_empty_push_pads_only() {
        let mut t = AudioTimeline::new();
        assert_eq!(t.push(100 * MS, &[]).len(), 4800 * CHANNELS);
        assert!(t.push(100 * MS, &[]).is_empty());
    }
}
