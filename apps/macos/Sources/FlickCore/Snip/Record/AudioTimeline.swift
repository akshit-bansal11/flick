import Foundation

/// Places audio chunks on the recording clock (`crates/snip/src/record/mixer.rs`): a gap is filled with silence, an
/// overlap is dropped, so the output is one contiguous stream that starts at time 0. Samples are interleaved stereo
/// `Float` at 48 kHz; times are in 100-ns units (hns).
public struct AudioTimeline: Equatable, Sendable {
    /// Sample rate of every audio stream in a recording.
    public static let rate: Int64 = 48_000
    /// Channels of every audio stream in a recording (interleaved).
    public static let channels = 2
    /// 100-ns units per second, the unit of every timestamp here.
    public static let hns: Int64 = 10_000_000
    /// Gaps or overlaps up to this many frames (10 ms) are clock jitter and are ignored.
    static let tolerance: Int64 = rate / 100

    /// Frames emitted so far (one frame = one sample per channel).
    private var cursor: Int64 = 0

    /// A timeline at time 0.
    public init() {}

    /// Time of the next sample that `push` returns, in hns.
    public var positionHns: Int64 { Self.framesToHns(cursor) }

    /// Takes a chunk captured at `tsHns` (relative to the recording start) and returns the samples to append: leading
    /// silence for a gap, minus the part that overlaps what was already emitted. Empty `samples` only pads up to
    /// `tsHns`.
    public mutating func push(tsHns: Int64, samples: [Float]) -> [Float] {
        let frames = samples.count / Self.channels
        let diff = Self.hnsToFrames(tsHns) - cursor
        var out: [Float] = []
        if diff > Self.tolerance {
            out = [Float](repeating: 0, count: Int(diff) * Self.channels)
        }
        let skip = diff < -Self.tolerance ? Int(min(-diff, Int64(frames))) : 0
        out.append(contentsOf: samples[(skip * Self.channels)..<(frames * Self.channels)])
        cursor += Int64(out.count / Self.channels)
        return out
    }

    /// Frames to hns, rounded toward zero.
    public static func framesToHns(_ frames: Int64) -> Int64 {
        scale(frames, by: hns, over: rate)
    }

    static func hnsToFrames(_ value: Int64) -> Int64 {
        scale(value, by: rate, over: hns)
    }

    /// `value * by / over` without overflow (the Rust code widens to i128), rounded toward zero.
    private static func scale(_ value: Int64, by factor: Int64, over divisor: Int64) -> Int64 {
        let wide = value.multipliedFullWidth(by: factor)
        return divisor.dividingFullWidth(wide).quotient
    }
}
