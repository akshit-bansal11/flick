import AVFoundation
import CoreMedia
import FlickCore

/// Turns any linear PCM sample buffer (ScreenCaptureKit system sound or microphone, `AVCaptureSession` microphone)
/// into interleaved stereo Float32 at 48 kHz, the format the recording mixes. One instance per source; not thread-safe.
final class AudioConverter {
    private let target = AVAudioFormat(
        commonFormat: .pcmFormatFloat32, sampleRate: Double(AudioTimeline.rate),
        channels: AVAudioChannelCount(AudioTimeline.channels), interleaved: true)
    private var source: AVAudioFormat?
    private var converter: AVAudioConverter?
    private var reported = false

    /// The samples of `buffer`, or `nil` when it is not audio this can read. The first failure is logged, so a source
    /// that records silence leaves a trace.
    func samples(_ buffer: CMSampleBuffer) -> [Float]? {
        let result = convert(buffer)
        if result == nil, !reported {
            reported = true
            Log.error("record: an audio buffer could not be read; this source may record silence")
        }
        return result
    }

    private func convert(_ buffer: CMSampleBuffer) -> [Float]? {
        guard let target, let description = CMSampleBufferGetFormatDescription(buffer) else { return nil }
        let format = AVAudioFormat(cmAudioFormatDescription: description)
        let frames = AVAudioFrameCount(CMSampleBufferGetNumSamples(buffer))
        guard frames > 0, let input = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: frames) else { return nil }
        input.frameLength = frames
        let copied = CMSampleBufferCopyPCMDataIntoAudioBufferList(
            buffer, at: 0, frameCount: Int32(frames), into: input.mutableAudioBufferList)
        guard copied == noErr else { return nil }
        if source != format {
            // A nil converter leaves `source` unset, so the next buffer tries again.
            guard let made = AVAudioConverter(from: format, to: target) else { return nil }
            converter = made
            // A mono microphone goes to both ears.
            if format.channelCount == 1 {
                made.channelMap = [0, 0]
            }
            source = format
        }
        let ratio = target.sampleRate / format.sampleRate
        let capacity = AVAudioFrameCount((Double(frames) * ratio).rounded(.up)) + 32
        guard let converter, let output = AVAudioPCMBuffer(pcmFormat: target, frameCapacity: capacity) else {
            return nil
        }
        let feed = Feed(input)
        var error: NSError?
        let status = converter.convert(to: output, error: &error) { _, inputStatus in
            guard let next = feed.take() else {
                inputStatus.pointee = .noDataNow
                return nil
            }
            inputStatus.pointee = .haveData
            return next
        }
        guard status != .error, let data = output.floatChannelData else { return nil }
        return Array(UnsafeBufferPointer(start: data[0], count: Int(output.frameLength) * AudioTimeline.channels))
    }

    /// Hands the converter its one input buffer once.
    private final class Feed: @unchecked Sendable {
        private var buffer: AVAudioPCMBuffer?

        init(_ buffer: AVAudioPCMBuffer) {
            self.buffer = buffer
        }

        func take() -> AVAudioPCMBuffer? {
            defer { buffer = nil }
            return buffer
        }
    }
}

/// The default microphone through `AVCaptureSession`, for macOS 13 and 14 (ScreenCaptureKit captures the microphone
/// only from macOS 15). Buffers arrive on a private queue with host-clock timestamps.
final class MicCapture: NSObject, AVCaptureAudioDataOutputSampleBufferDelegate, @unchecked Sendable {
    private let session = AVCaptureSession()
    private let queue = DispatchQueue(label: "record.mic")
    private let onSamples: @Sendable (CMSampleBuffer, CMTime) -> Void

    /// Opens the default microphone; `onSamples` gets each buffer and its host-clock time. Throws `RecordError`.
    init(onSamples: @escaping @Sendable (CMSampleBuffer, CMTime) -> Void) throws {
        self.onSamples = onSamples
        super.init()
        guard let device = AVCaptureDevice.default(for: .audio) else {
            throw RecordError.noAudioDevice("microphone")
        }
        let input: AVCaptureDeviceInput
        do {
            input = try AVCaptureDeviceInput(device: device)
        } catch {
            throw RecordError.encoder(error.localizedDescription)
        }
        let output = AVCaptureAudioDataOutput()
        output.setSampleBufferDelegate(self, queue: queue)
        guard session.canAddInput(input), session.canAddOutput(output) else {
            throw RecordError.encoder("the microphone could not be opened")
        }
        session.addInput(input)
        session.addOutput(output)
    }

    /// Starts the microphone. Blocking.
    func start() {
        session.startRunning()
    }

    /// Stops the microphone. Blocking.
    func stop() {
        session.stopRunning()
    }

    func captureOutput(
        _ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection
    ) {
        let pts = CMSampleBufferGetPresentationTimeStamp(sampleBuffer)
        let host =
            session.synchronizationClock.map { CMSyncConvertTime(pts, from: $0, to: CMClockGetHostTimeClock()) } ?? pts
        onSamples(sampleBuffer, host)
    }
}

/// Microphone checks before a recording starts, so a missing device or permission writes no file.
enum MicAccess {
    /// Throws `RecordError` unless the default microphone exists and may be used; asks for permission the first time.
    static func require() async throws {
        guard AVCaptureDevice.default(for: .audio) != nil else {
            throw RecordError.noAudioDevice("microphone")
        }
        // macOS ends an app that asks without a usage text, so a build without one refuses instead.
        guard Bundle.main.object(forInfoDictionaryKey: "NSMicrophoneUsageDescription") != nil else {
            throw RecordError.notStarted("this build cannot ask for the microphone. Choose system sound or none.")
        }
        switch AVCaptureDevice.authorizationStatus(for: .audio) {
        case .authorized: return
        case .notDetermined:
            if await AVCaptureDevice.requestAccess(for: .audio) {
                return
            }
        default: break
        }
        throw RecordError.notStarted(
            "Microphone access is off. Turn it on in System Settings > Privacy & Security > Microphone, or choose "
                + "system sound or none.")
    }
}
