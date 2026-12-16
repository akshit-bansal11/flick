import Foundation

/// Software audio mixing (`crates/snip/src/record/mixer.rs` and `Mixdown` of `recorder.rs`).
public enum Mixer {
    /// Sums two sample buffers and clamps to [-1, 1]. The shorter one counts as silence past its end.
    public static func mix(_ a: [Float], _ b: [Float]) -> [Float] {
        (0..<max(a.count, b.count)).map { i in
            let sum = (i < a.count ? a[i] : 0) + (i < b.count ? b[i] : 0)
            return min(1, max(-1, sum))
        }
    }
}

/// Mixes any number of audio sources onto one track on the recording clock.
public struct Mixdown: Sendable {
    private var lines: [(timeline: AudioTimeline, buffer: [Float])]
    private var written: Int64 = 0

    /// A mixdown of `sources` sources, numbered from 0.
    public init(sources: Int) {
        lines = (0..<sources).map { _ in (AudioTimeline(), []) }
    }

    /// Adds a chunk from `source` captured at `tsHns`. Unknown sources are ignored.
    public mutating func push(source: Int, tsHns: Int64, samples: [Float]) {
        guard lines.indices.contains(source) else { return }
        lines[source].buffer += lines[source].timeline.push(tsHns: tsHns, samples: samples)
    }

    /// Fills every source that has nothing up to `tsHns` with silence.
    public mutating func advance(tsHns: Int64) {
        for index in lines.indices {
            lines[index].buffer += lines[index].timeline.push(tsHns: tsHns, samples: [])
        }
    }

    /// The mixed samples every source has reached, with their start time in hns.
    public mutating func take() -> (tsHns: Int64, samples: [Float])? {
        guard let shortest = lines.map({ $0.buffer.count }).min() else { return nil }
        let count = shortest - shortest % AudioTimeline.channels
        guard count > 0 else { return nil }
        var out: [Float] = []
        for index in lines.indices {
            let head = Array(lines[index].buffer.prefix(count))
            lines[index].buffer.removeFirst(count)
            out = index == 0 ? head : Mixer.mix(out, head)
        }
        let ts = AudioTimeline.framesToHns(written)
        written += Int64(count / AudioTimeline.channels)
        return (ts, out)
    }
}
