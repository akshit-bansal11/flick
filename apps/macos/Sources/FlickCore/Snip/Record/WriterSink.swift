import AVFoundation
import CoreMedia
import Foundation
import UniformTypeIdentifiers

/// Writes a recording as fragmented MP4 while it runs, so a crash keeps everything up to the last fragment.
///
/// The writer runs in segment mode (`AVAssetWriter(contentType:)` with the `mpeg4AppleHLS` profile): it hands its
/// output to `assetWriter(_:didOutputSegmentData:...)` as an initialization segment (`ftyp`, `moov`) and then one
/// `moof` + `mdat` segment about every second, and each one is appended to the file and synced to disk at once. The
/// file is therefore a valid fragmented MP4 at every segment boundary, and nothing is rewritten at the end. Video is
/// H.264 (or HEVC) with a key frame every second, so segments can cut there; audio is one AAC track.
public final class WriterSink: NSObject, RecordSink, AVAssetWriterDelegate, @unchecked Sendable {
    public typealias Frame = CVPixelBuffer

    /// Target length of one fragment, in seconds.
    static let fragmentSeconds = 1

    private let writer: AVAssetWriter
    private let video: AVAssetWriterInput
    private let pixels: AVAssetWriterInputPixelBufferAdaptor
    private let audio: AVAssetWriterInput?
    private let audioFormat: CMAudioFormatDescription?
    private let file: FileHandle
    private let lock = NSLock()
    private var fileError: RecordError?
    private var reported = false
    private var lastVideoHns = Int64.min

    /// Whether this Mac's fragmented MP4 writer can encode HEVC.
    public static func supportsHevc() -> Bool {
        guard let type = UTType(AVFileType.mp4.rawValue) else { return false }
        let writer = AVAssetWriter(contentType: type)
        writer.outputFileTypeProfile = .mpeg4AppleHLS
        return writer.canApply(
            outputSettings: videoSettings(width: 1920, height: 1080, format: .mp4Hevc), forMediaType: .video)
    }

    private static func videoSettings(width: Int, height: Int, format: RecordFormat) -> [String: Any] {
        [
            AVVideoCodecKey: format == .mp4Hevc ? AVVideoCodecType.hevc : AVVideoCodecType.h264,
            AVVideoWidthKey: width,
            AVVideoHeightKey: height,
            AVVideoCompressionPropertiesKey: [
                AVVideoMaxKeyFrameIntervalDurationKey: WriterSink.fragmentSeconds,
                AVVideoExpectedSourceFrameRateKey: 30,
            ],
        ]
    }

    /// Creates `url` (empty) and starts a writer for `width` by `height` frames (even), with an audio track when
    /// `audio` is set. Throws `RecordError`.
    public init(url: URL, width: Int, height: Int, format: RecordFormat, audio hasAudio: Bool) throws {
        guard let type = UTType(AVFileType.mp4.rawValue) else {
            throw RecordError.encoder("this Mac cannot write MP4")
        }
        let assetWriter = AVAssetWriter(contentType: type)
        assetWriter.outputFileTypeProfile = .mpeg4AppleHLS
        assetWriter.preferredOutputSegmentInterval = CMTime(
            value: CMTimeValue(WriterSink.fragmentSeconds), timescale: 1)
        assetWriter.initialSegmentStartTime = .zero

        let settings = WriterSink.videoSettings(width: width, height: height, format: format)
        guard assetWriter.canApply(outputSettings: settings, forMediaType: .video) else {
            throw format == .mp4Hevc
                ? RecordError.unsupported("this Mac has no HEVC encoder. Choose MP4 (H.264).")
                : RecordError.encoder("the H.264 settings were refused")
        }
        let videoInput = AVAssetWriterInput(mediaType: .video, outputSettings: settings)
        videoInput.expectsMediaDataInRealTime = true
        let adaptor = AVAssetWriterInputPixelBufferAdaptor(
            assetWriterInput: videoInput,
            sourcePixelBufferAttributes: [
                kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
                kCVPixelBufferWidthKey as String: width,
                kCVPixelBufferHeightKey as String: height,
            ])
        guard assetWriter.canAdd(videoInput) else { throw RecordError.encoder("the video track was refused") }
        assetWriter.add(videoInput)

        var audioInput: AVAssetWriterInput?
        var floatFormat: CMAudioFormatDescription?
        if hasAudio {
            let input = AVAssetWriterInput(
                mediaType: .audio,
                outputSettings: [
                    AVFormatIDKey: kAudioFormatMPEG4AAC,
                    AVSampleRateKey: Double(AudioTimeline.rate),
                    AVNumberOfChannelsKey: AudioTimeline.channels,
                    AVEncoderBitRateKey: 128_000,
                ])
            input.expectsMediaDataInRealTime = true
            guard assetWriter.canAdd(input) else { throw RecordError.encoder("the audio track was refused") }
            assetWriter.add(input)
            audioInput = input
            floatFormat = try WriterSink.floatFormat()
        }

        guard FileManager.default.createFile(atPath: url.path, contents: nil) else {
            throw RecordError.io("\(url.lastPathComponent) could not be created")
        }
        let handle: FileHandle
        do {
            handle = try FileHandle(forWritingTo: url)
        } catch {
            throw RecordError.file(error)
        }
        writer = assetWriter
        video = videoInput
        pixels = adaptor
        audio = audioInput
        audioFormat = floatFormat
        file = handle
        super.init()
        assetWriter.delegate = self
        guard assetWriter.startWriting() else {
            try? handle.close()
            throw RecordError.encoder(assetWriter.error?.localizedDescription ?? "the writer did not start")
        }
        assetWriter.startSession(atSourceTime: .zero)
    }

    /// Appends a frame. A frame the encoder is not ready for, or one not after the last, is dropped.
    public func writeVideo(_ frame: CVPixelBuffer, tsHns: Int64) throws {
        try check()
        guard tsHns > lastVideoHns, video.isReadyForMoreMediaData else { return }
        lastVideoHns = tsHns
        guard pixels.append(frame, withPresentationTime: CMTime(value: tsHns, timescale: Int32(AudioTimeline.hns)))
        else { throw failure() }
    }

    /// Appends interleaved stereo 48 kHz samples. Dropped when the encoder is not ready.
    public func writeAudio(_ samples: [Float], tsHns: Int64) throws {
        try check()
        guard let audio, let audioFormat, !samples.isEmpty, audio.isReadyForMoreMediaData else { return }
        let buffer = try Self.sampleBuffer(samples, tsHns: tsHns, format: audioFormat)
        guard audio.append(buffer) else { throw failure() }
    }

    /// Ends both tracks, waits for the last segment and closes the file. Blocking.
    public func finish() throws {
        if writer.status == .writing {
            video.markAsFinished()
            audio?.markAsFinished()
            let done = DispatchSemaphore(value: 0)
            writer.finishWriting { done.signal() }
            done.wait()
        }
        let closeError = Result { try file.close() }
        if writer.status == .failed {
            throw failure()
        }
        if let pending = lock.withLock({ reported ? nil : fileError }) {
            throw pending
        }
        if case .failure(let error) = closeError {
            throw RecordError.file(error)
        }
    }

    /// Appends one segment to the file and syncs it, so a crash keeps it.
    public func assetWriter(
        _ writer: AVAssetWriter, didOutputSegmentData segmentData: Data, segmentType: AVAssetSegmentType,
        segmentReport: AVAssetSegmentReport?
    ) {
        lock.withLock {
            guard fileError == nil else { return }
            do {
                try file.write(contentsOf: segmentData)
                try file.synchronize()
            } catch {
                fileError = RecordError.file(error)
            }
        }
    }

    /// Throws a file error the delegate saw, once.
    private func check() throws {
        let pending = lock.withLock { () -> RecordError? in
            guard !reported, let fileError else { return nil }
            reported = true
            return fileError
        }
        if let pending {
            throw pending
        }
        if writer.status == .failed {
            throw failure()
        }
    }

    private func failure() -> RecordError {
        if let error = writer.error {
            return RecordError.file(error)
        }
        return .encoder("the writer stopped")
    }

    /// Interleaved stereo Float32 at 48 kHz, the format of every chunk the session writes.
    private static func floatFormat() throws -> CMAudioFormatDescription {
        let bytes = UInt32(MemoryLayout<Float>.size * AudioTimeline.channels)
        var description = AudioStreamBasicDescription(
            mSampleRate: Double(AudioTimeline.rate), mFormatID: kAudioFormatLinearPCM,
            mFormatFlags: kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked, mBytesPerPacket: bytes,
            mFramesPerPacket: 1, mBytesPerFrame: bytes, mChannelsPerFrame: UInt32(AudioTimeline.channels),
            mBitsPerChannel: 32, mReserved: 0)
        var format: CMAudioFormatDescription?
        let status = CMAudioFormatDescriptionCreate(
            allocator: kCFAllocatorDefault, asbd: &description, layoutSize: 0, layout: nil, magicCookieSize: 0,
            magicCookie: nil, extensions: nil, formatDescriptionOut: &format)
        guard status == noErr, let format else { throw RecordError.encoder("audio format error \(status)") }
        return format
    }

    private static func sampleBuffer(_ samples: [Float], tsHns: Int64, format: CMAudioFormatDescription) throws
        -> CMSampleBuffer
    {
        let length = samples.count * MemoryLayout<Float>.size
        var block: CMBlockBuffer?
        var status = CMBlockBufferCreateWithMemoryBlock(
            allocator: kCFAllocatorDefault, memoryBlock: nil, blockLength: length, blockAllocator: kCFAllocatorDefault,
            customBlockSource: nil, offsetToData: 0, dataLength: length, flags: kCMBlockBufferAssureMemoryNowFlag,
            blockBufferOut: &block)
        guard status == noErr, let block else { throw RecordError.encoder("audio buffer error \(status)") }
        status = samples.withUnsafeBytes { raw in
            guard let base = raw.baseAddress else { return kCMBlockBufferBadPointerParameterErr }
            return CMBlockBufferReplaceDataBytes(
                with: base, blockBuffer: block, offsetIntoDestination: 0, dataLength: length)
        }
        guard status == noErr else { throw RecordError.encoder("audio buffer error \(status)") }
        var buffer: CMSampleBuffer?
        status = CMAudioSampleBufferCreateReadyWithPacketDescriptions(
            allocator: kCFAllocatorDefault, dataBuffer: block, formatDescription: format,
            sampleCount: samples.count / AudioTimeline.channels,
            presentationTimeStamp: CMTime(value: tsHns, timescale: Int32(AudioTimeline.hns)), packetDescriptions: nil,
            sampleBufferOut: &buffer)
        guard status == noErr, let buffer else { throw RecordError.encoder("audio sample error \(status)") }
        return buffer
    }
}

extension RecordError {
    /// A file or writer error in plain words: out of space is `diskFull`, anything else `io` with the system's text.
    public static func file(_ error: Error) -> RecordError {
        let ns = error as NSError
        let chain = [ns, ns.userInfo[NSUnderlyingErrorKey] as? NSError].compactMap { $0 }
        let full = chain.contains {
            ($0.domain == NSPOSIXErrorDomain && $0.code == Int(ENOSPC))
                || ($0.domain == NSCocoaErrorDomain && $0.code == NSFileWriteOutOfSpaceError)
        }
        return full ? .diskFull : .io(ns.localizedDescription)
    }
}
