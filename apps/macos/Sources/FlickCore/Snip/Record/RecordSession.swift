import Foundation

/// Where recorded media goes: the fragmented MP4 writer, or a test double.
public protocol RecordSink: AnyObject {
    /// One video frame, such as a `CVPixelBuffer`.
    associatedtype Frame

    /// Writes one frame shown at `tsHns` from the recording start.
    func writeVideo(_ frame: Frame, tsHns: Int64) throws
    /// Writes interleaved stereo 48 kHz samples that start at `tsHns`.
    func writeAudio(_ samples: [Float], tsHns: Int64) throws
    /// Finishes the file. Called once.
    func finalize() throws
}

/// Audio a silent source (system sound with nothing playing) may lag the video before its gap is filled with silence,
/// so the other source keeps flowing.
private let audioLagHns: Int64 = 2_000_000

/// A recording in progress (`crates/snip/src/record/recorder.rs`): capture callbacks hand frames and audio in, each is
/// written to the sink as it arrives, so nothing is held for the whole clip. Stopping, a write error or a lost source
/// finalizes what exists. Thread-safe: video and audio may arrive on different queues.
public final class RecordSession<Sink: RecordSink>: @unchecked Sendable {
    private let lock = NSLock()
    private let sink: Sink
    private let url: URL
    private let started = Date()
    private var mixdown: Mixdown
    private var finalized: Result<Void, RecordError>?
    private var ended = Date()
    private var endError: RecordError?
    private var endHandler: (@Sendable (RecordError) -> Void)?

    /// A session writing to `sink`, which writes `url`, with `audioSources` audio sources mixed onto one track.
    public init(sink: Sink, audioSources: Int, url: URL) {
        self.sink = sink
        self.url = url
        mixdown = Mixdown(sources: audioSources)
    }

    /// Called once, off the lock, when a write error or a lost source ends the recording early.
    public func onEnd(_ handler: @escaping @Sendable (RecordError) -> Void) {
        lock.withLock { endHandler = handler }
    }

    /// Whether the recording is still writing. `false` after a write error or a lost source; `takeError` says why,
    /// and `stop` still returns the file.
    public var isRunning: Bool { lock.withLock { finalized == nil } }

    /// The error that ended the recording early, once.
    public func takeError() -> RecordError? {
        lock.withLock {
            defer { endError = nil }
            return endError
        }
    }

    /// A video frame at `tsHns`; it also pads silent audio sources up to `audioLagHns` behind it.
    public func video(_ frame: Sink.Frame, tsHns: Int64) {
        write { session in
            session.mixdown.advance(tsHns: tsHns - audioLagHns)
            try session.sink.writeVideo(frame, tsHns: tsHns)
        }
    }

    /// An audio chunk from `source`, captured at `tsHns`.
    public func audio(source: Int, tsHns: Int64, samples: [Float]) {
        write { session in session.mixdown.push(source: source, tsHns: tsHns, samples: samples) }
    }

    /// A source failed or went away: the recording stops and keeps what it has.
    public func lost(_ error: RecordError) {
        write { _ in throw error }
    }

    /// Finalizes the file. Calling it again returns the same result. Blocking: call it off the main thread.
    public func stop() -> Result<SavedRecording, RecordError> {
        lock.withLock {
            finalizeLocked().map { _ in
                let size = (try? FileManager.default.attributesOfItem(atPath: url.path)[.size] as? NSNumber) ?? 0
                return SavedRecording(url: url, duration: ended.timeIntervalSince(started), bytes: size.int64Value)
            }
        }
    }

    private func write(_ body: (RecordSession) throws -> Void) {
        let failure = lock.withLock { () -> RecordError? in
            guard finalized == nil else { return nil }
            do {
                try body(self)
                while let chunk = mixdown.take() {
                    try sink.writeAudio(chunk.samples, tsHns: chunk.tsHns)
                }
                return nil
            } catch {
                let cause = error as? RecordError ?? .encoder(String(describing: error))
                endError = cause
                _ = finalizeLocked()
                return cause
            }
        }
        if let failure, let handler = lock.withLock({ endHandler }) {
            handler(failure)
        }
    }

    private func finalizeLocked() -> Result<Void, RecordError> {
        if let finalized {
            return finalized
        }
        let result = Result { try sink.finalize() }.mapError { $0 as? RecordError ?? .encoder(String(describing: $0)) }
        finalized = result
        ended = Date()
        return result
    }
}
