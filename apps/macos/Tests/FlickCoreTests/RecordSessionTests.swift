import CoreVideo
import XCTest

@testable import FlickCore

/// Records what reached it; fails the write of video frame `failAt` with `diskFull`.
private final class FakeSink: RecordSink, @unchecked Sendable {
    var video: [Int64] = []
    var audio: [(tsHns: Int64, count: Int)] = []
    var finalized = 0
    let failAt: Int?

    init(failAt: Int? = nil) {
        self.failAt = failAt
    }

    func writeVideo(_ frame: Int, tsHns: Int64) throws {
        if failAt == video.count {
            throw RecordError.diskFull
        }
        video.append(tsHns)
    }

    func writeAudio(_ samples: [Float], tsHns: Int64) throws {
        audio.append((tsHns, samples.count))
    }

    func finalize() throws {
        finalized += 1
    }
}

/// The recorder tests of `crates/snip/src/record/recorder.rs`, ported, plus the real writer behind `FLICK_AV_TESTS=1`.
final class RecordSessionTests: XCTestCase {
    private let ms: Int64 = 10_000
    private let url = URL(fileURLWithPath: "/nonexistent/none.mp4")

    private func frameTs(_ index: Int64) -> Int64 {
        index * AudioTimeline.hns / 30
    }

    func testStopIsIdempotent() throws {
        let sink = FakeSink()
        let session = RecordSession(sink: sink, audioSources: 0, url: url)
        session.video(0, tsHns: 0)
        let first = try session.stop().get()
        XCTAssertEqual(try session.stop().get(), first)
        XCTAssertEqual(sink.finalized, 1)
        XCTAssertFalse(session.isRunning)
    }

    func testSinkErrorStopsAndKeepsTheFile() {
        let sink = FakeSink(failAt: 2)
        let session = RecordSession(sink: sink, audioSources: 0, url: url)
        let ended = expectation(description: "onEnd")
        session.onEnd { error in
            XCTAssertEqual(error, .diskFull)
            ended.fulfill()
        }
        for index in 0..<5 {
            session.video(0, tsHns: frameTs(Int64(index)))
        }
        wait(for: [ended], timeout: 1)
        XCTAssertFalse(session.isRunning)
        XCTAssertNoThrow(try session.stop().get())
        XCTAssertEqual(session.takeError(), .diskFull)
        XCTAssertNil(session.takeError(), "reported once")
        XCTAssertEqual(sink.video.count, 2)
        XCTAssertEqual(sink.finalized, 1)
    }

    func testLostSourceEndsTheRecording() {
        let sink = FakeSink()
        let session = RecordSession(sink: sink, audioSources: 0, url: url)
        session.video(0, tsHns: 0)
        session.lost(.stopped)
        session.video(0, tsHns: frameTs(1))
        XCTAssertNoThrow(try session.stop().get())
        XCTAssertEqual(session.takeError(), .stopped)
        XCTAssertEqual(sink.video, [0])
    }

    func testFramesAndAudioReachTheSinkInOrder() throws {
        let sink = FakeSink()
        let session = RecordSession(sink: sink, audioSources: 1, url: url)
        for index in Int64(0)..<6 {
            session.video(0, tsHns: frameTs(index))
            session.audio(source: 0, tsHns: index * 10 * ms, samples: [Float](repeating: 0.1, count: 960))
        }
        _ = try session.stop().get()
        XCTAssertEqual(sink.video.count, 6)
        XCTAssertTrue(zip(sink.video, sink.video.dropFirst()).allSatisfy { $0 < $1 })
        XCTAssertFalse(sink.audio.isEmpty)
        XCTAssertTrue(zip(sink.audio, sink.audio.dropFirst()).allSatisfy { $0.tsHns < $1.tsHns })
        XCTAssertEqual(sink.audio.first?.tsHns, 0)
    }

    func testOutOfSpaceIsDiskFull() {
        XCTAssertEqual(RecordError.file(NSError(domain: NSPOSIXErrorDomain, code: Int(ENOSPC))), .diskFull)
        let wrapped = NSError(
            domain: NSCocoaErrorDomain, code: NSFileWriteUnknownError,
            userInfo: [NSUnderlyingErrorKey: NSError(domain: NSPOSIXErrorDomain, code: Int(ENOSPC))])
        XCTAssertEqual(RecordError.file(wrapped), .diskFull)
        guard case .io = RecordError.file(NSError(domain: NSPOSIXErrorDomain, code: Int(EACCES))) else {
            return XCTFail("a denied write is an io error")
        }
    }

    /// The real encoder: synthetic frames and audio through `WriterSink`, then the file must be fragmented and a copy
    /// cut mid-fragment must still list its whole fragments. Device only: set `FLICK_AV_TESTS=1` (not run in CI; a
    /// hosted runner may have no usable H.264 encoder).
    func testWriterSinkWritesFragmentsAsItGoes() throws {
        try XCTSkipUnless(ProcessInfo.processInfo.environment["FLICK_AV_TESTS"] == "1", "device-only: FLICK_AV_TESTS=1")
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("flick-record-\(UUID()).mp4")
        defer { try? FileManager.default.removeItem(at: file) }
        let sink = try WriterSink(url: file, width: 320, height: 240, format: .mp4, audio: true)
        let session = RecordSession(sink: sink, audioSources: 1, url: file)
        var pixels: CVPixelBuffer?
        CVPixelBufferCreate(kCFAllocatorDefault, 320, 240, kCVPixelFormatType_32BGRA, nil, &pixels)
        let frame = try XCTUnwrap(pixels)
        for index in Int64(0)..<90 {
            session.video(frame, tsHns: frameTs(index))
            session.audio(
                source: 0, tsHns: frameTs(index), samples: [Float](repeating: 0, count: 1600 * AudioTimeline.channels))
            Thread.sleep(forTimeInterval: 0.01)
        }
        let saved = try session.stop().get()
        XCTAssertNil(session.takeError())
        let bytes = [UInt8](try Data(contentsOf: file))
        XCTAssertEqual(Int64(bytes.count), saved.bytes)
        XCTAssertTrue(Mp4Boxes.isFragmented(bytes))
        let cut = Array(bytes.dropLast(7))
        XCTAssertTrue(Mp4Boxes.isFragmented(cut))
        XCTAssertEqual(Mp4Boxes.scan(cut).count, Mp4Boxes.scan(bytes).count - 1)
    }
}
