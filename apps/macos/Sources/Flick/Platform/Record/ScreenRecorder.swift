import AppKit
import CoreMedia
import FlickCore
import ScreenCaptureKit

/// Records the screen, one window or a rectangle to a fragmented MP4 while it runs (parity with
/// `crates/snip/src/record/recorder.rs`). ScreenCaptureKit delivers frames and system sound (and, on macOS 15 and
/// later, the microphone; earlier, `MicCapture`); `RecordSession` places audio on the video clock and writes both
/// through `WriterSink`. A crash keeps everything up to the last fragment (about a second). Needs Screen Recording;
/// the caller checks `ScreenCapture.allowed` first.
final class ScreenRecorder: NSObject, SCStreamOutput, SCStreamDelegate, @unchecked Sendable {
    /// Frames per second asked of ScreenCaptureKit.
    static let fps: Int32 = 30
    /// A still screen sends no new frames; the last one is written again after this long (hns), so fragments keep
    /// closing about every second.
    private static let repeatHns: Int64 = 5_000_000

    private let session: RecordSession<WriterSink>
    private let base: CMTime
    private let micSource: Int?
    private let systemSource: Int?
    private let videoQueue = DispatchQueue(label: "record.video")
    private let audioQueue = DispatchQueue(label: "record.audio")
    private let systemAudio = AudioConverter()
    private let micAudio = AudioConverter()
    private let lock = NSLock()
    private var stream: SCStream?
    private var mic: MicCapture?
    private var stopping: Task<Result<SavedRecording, RecordError>, Never>?
    /// The last frame and when it was written; touched on `videoQueue` only.
    private var lastFrame: (pixels: CVPixelBuffer, tsHns: Int64)?

    private init(session: RecordSession<WriterSink>, micSource: Int?, systemSource: Int?) {
        self.session = session
        self.micSource = micSource
        self.systemSource = systemSource
        base = CMClockGetTime(CMClockGetHostTimeClock())
        super.init()
    }

    /// Starts recording `config`. Checks the sources first (a missing microphone refuses to start and writes no file),
    /// then creates the file. Throws `RecordError`.
    static func start(_ config: RecordConfig) async throws -> ScreenRecorder {
        if config.sound.mic {
            try await MicAccess.require()
        }
        let content: SCShareableContent
        do {
            content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        } catch {
            throw captureError(error)
        }
        guard let display = content.displays.first(where: { $0.displayID == config.displayID }) else {
            throw RecordError.notStarted("that screen is not available. Pick it again.")
        }
        let scale = pixelScale(config.displayID)
        let filter: SCContentFilter
        let streamConfig = SCStreamConfiguration()
        switch config.area {
        case .screen:
            let own = content.applications.filter { $0.processID == getpid() }
            filter = SCContentFilter(display: display, excludingApplications: own, exceptingWindows: [])
            streamConfig.width = RecordConfig.even(Int((Double(display.width) * scale).rounded()))
            streamConfig.height = RecordConfig.even(Int((Double(display.height) * scale).rounded()))
        case .rect(let rect):
            let own = content.applications.filter { $0.processID == getpid() }
            filter = SCContentFilter(display: display, excludingApplications: own, exceptingWindows: [])
            let width = RecordConfig.even(rect.w)
            let height = RecordConfig.even(rect.h)
            streamConfig.sourceRect = CGRect(
                x: Double(rect.x) / scale, y: Double(rect.y) / scale, width: Double(width) / scale,
                height: Double(height) / scale)
            streamConfig.width = width
            streamConfig.height = height
        case .window(let id):
            guard let window = content.windows.first(where: { $0.windowID == id }) else {
                throw RecordError.notStarted("that window is gone. Pick it again.")
            }
            filter = SCContentFilter(desktopIndependentWindow: window)
            streamConfig.width = RecordConfig.even(Int((window.frame.width * scale).rounded()))
            streamConfig.height = RecordConfig.even(Int((window.frame.height * scale).rounded()))
        }
        streamConfig.minimumFrameInterval = CMTime(value: 1, timescale: fps)
        streamConfig.pixelFormat = kCVPixelFormatType_32BGRA
        streamConfig.showsCursor = true
        streamConfig.queueDepth = 5
        streamConfig.capturesAudio = config.sound.system
        streamConfig.excludesCurrentProcessAudio = true
        streamConfig.sampleRate = Int(AudioTimeline.rate)
        streamConfig.channelCount = AudioTimeline.channels

        var sources = 0
        let micSource = config.sound.mic ? sources : nil
        sources += config.sound.mic ? 1 : 0
        let systemSource = config.sound.system ? sources : nil
        sources += config.sound.system ? 1 : 0

        let sink: WriterSink
        do {
            sink = try WriterSink(
                url: config.url, width: streamConfig.width, height: streamConfig.height, format: config.format,
                audio: sources > 0)
        } catch {
            // The sink creates the file first; a failed start must not leave it empty in the user's folder.
            try? FileManager.default.removeItem(at: config.url)
            throw error
        }
        let session = RecordSession(sink: sink, audioSources: sources, url: config.url)
        let recorder = ScreenRecorder(session: session, micSource: micSource, systemSource: systemSource)
        session.onEnd { [weak recorder] error in
            Log.error("record: ended early: \(error.message)")
            guard let recorder else { return }
            Task { _ = await recorder.stop() }
        }
        do {
            try await recorder.open(filter, streamConfig, sound: config.sound)
        } catch {
            _ = await recorder.stop()
            try? FileManager.default.removeItem(at: config.url)
            throw error as? RecordError ?? captureError(error)
        }
        return recorder
    }

    /// Whether the recording is still writing. `false` after a write error or a lost source; `takeError` says why and
    /// `stop` still returns the file.
    var isRunning: Bool { session.isRunning }

    /// The error that ended the recording early, once.
    func takeError() -> RecordError? {
        session.takeError()
    }

    /// Stops capturing and finalizes the file. Calling it again returns the same result.
    func stop() async -> Result<SavedRecording, RecordError> {
        let task = lock.withLock { () -> Task<Result<SavedRecording, RecordError>, Never> in
            if let stopping {
                return stopping
            }
            let task = Task { await self.finish() }
            stopping = task
            return task
        }
        return await task.value
    }

    private func open(_ filter: SCContentFilter, _ config: SCStreamConfiguration, sound: RecordSound) async throws {
        let wantsMic = sound.mic
        var micInStream = false
        if wantsMic, #available(macOS 15.0, *) {
            config.captureMicrophone = true
            micInStream = true
        }
        let stream = SCStream(filter: filter, configuration: config, delegate: self)
        lock.withLock { self.stream = stream }
        try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: videoQueue)
        if sound.system {
            try stream.addStreamOutput(self, type: .audio, sampleHandlerQueue: audioQueue)
        }
        if micInStream, #available(macOS 15.0, *) {
            try stream.addStreamOutput(self, type: .microphone, sampleHandlerQueue: audioQueue)
        }
        if wantsMic, !micInStream {
            // Buffers arrive on the microphone's own serial queue; `micAudio` is used there only.
            let capture = try MicCapture { [weak self] buffer, time in
                self?.audio(buffer, at: time, mic: true)
            }
            lock.withLock { mic = capture }
            await onBackground { capture.start() }
        }
        try await stream.startCapture()
    }

    private func finish() async -> Result<SavedRecording, RecordError> {
        let (stream, mic) = lock.withLock { () -> (SCStream?, MicCapture?) in
            defer { (self.stream, self.mic) = (nil, nil) }
            return (self.stream, self.mic)
        }
        // Do not keep the last full-screen frame once capture ends.
        defer { videoQueue.async { self.lastFrame = nil } }
        if let stream {
            do {
                try await stream.stopCapture()
            } catch {
                // Already stopped: the window closed or the stream failed, which `didStopWithError` reported.
                Log.error("record: stopping the stream: \(error.localizedDescription)")
            }
        }
        if let mic {
            await onBackground { mic.stop() }
        }
        let session = self.session
        return await onBackground { session.stop() }
    }

    // MARK: - Capture callbacks

    func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        guard CMSampleBufferIsValid(sampleBuffer) else { return }
        switch type {
        case .screen: video(sampleBuffer)
        case .audio: audio(sampleBuffer, at: CMSampleBufferGetPresentationTimeStamp(sampleBuffer), mic: false)
        default:
            if #available(macOS 15.0, *), type == .microphone {
                audio(sampleBuffer, at: CMSampleBufferGetPresentationTimeStamp(sampleBuffer), mic: true)
            }
        }
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        Log.error("record: the stream stopped: \(error.localizedDescription)")
        session.lost(.stopped)
    }

    /// A new frame is written; an idle one (nothing changed) writes the last frame again once `repeatHns` passed.
    private func video(_ buffer: CMSampleBuffer) {
        let ts = hns(CMSampleBufferGetPresentationTimeStamp(buffer))
        switch Self.status(buffer) {
        case .complete:
            guard let pixels = CMSampleBufferGetImageBuffer(buffer) else { return }
            session.video(pixels, tsHns: ts)
            lastFrame = (pixels, ts)
        case .idle:
            // ponytail: re-writes the last frame on idle callbacks; whether ScreenCaptureKit sends idle buffers
            // steadily while nothing changes is unverified (owner device check). A timer is the upgrade.
            guard let last = lastFrame, ts - last.tsHns >= Self.repeatHns else { return }
            session.video(last.pixels, tsHns: ts)
            lastFrame = (last.pixels, ts)
        default: return
        }
    }

    private func audio(_ buffer: CMSampleBuffer, at time: CMTime, mic: Bool) {
        guard let source = mic ? micSource : systemSource else { return }
        let converter = mic ? micAudio : systemAudio
        guard let samples = converter.samples(buffer) else { return }
        session.audio(source: source, tsHns: hns(time), samples: samples)
    }

    /// Host-clock `time` as hns from the recording start.
    private func hns(_ time: CMTime) -> Int64 {
        CMTimeConvertScale(
            CMTimeSubtract(time, base), timescale: Int32(AudioTimeline.hns), method: .roundTowardZero
        ).value
    }

    private static func status(_ buffer: CMSampleBuffer) -> SCFrameStatus? {
        guard
            let attachments = CMSampleBufferGetSampleAttachmentsArray(buffer, createIfNecessary: false)
                as? [[SCStreamFrameInfo: Any]],
            let raw = attachments.first?[.status] as? Int
        else { return nil }
        return SCFrameStatus(rawValue: raw)
    }

    /// Pixels per point of display `id` (2 on a Retina display).
    private static func pixelScale(_ id: CGDirectDisplayID) -> Double {
        guard let mode = CGDisplayCopyDisplayMode(id), mode.width > 0 else { return 1 }
        return Double(mode.pixelWidth) / Double(mode.width)
    }

    /// A ScreenCaptureKit error in plain words; a refused permission names the setting.
    private static func captureError(_ error: Error) -> RecordError {
        let ns = error as NSError
        if ns.domain == SCStreamErrorDomain, ns.code == SCStreamError.Code.userDeclined.rawValue {
            return .notStarted(
                "Screen Recording is off for \(Brand.displayName). Turn it on in System Settings > Privacy & "
                    + "Security > Screen Recording.")
        }
        return .encoder(ns.localizedDescription)
    }
}
