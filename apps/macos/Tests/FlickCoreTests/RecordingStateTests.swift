import XCTest

@testable import FlickCore

/// Fake active recording for testing `RecordingController` without ScreenCaptureKit.
private final class FakeRecording: ActiveRecording, @unchecked Sendable {
    let url: URL
    private let lock = NSLock()
    private var running: Bool
    private var error: RecordError?
    private let result: Result<SavedRecording, RecordError>
    private(set) var stops = 0

    init(
        url: URL = URL(fileURLWithPath: "/tmp/rec-20261216-093000.mp4"), running: Bool = true,
        error: RecordError? = nil, result: Result<SavedRecording, RecordError>? = nil
    ) {
        self.url = url
        self.running = running
        self.error = error
        self.result = result ?? .success(SavedRecording(url: url, duration: 2.5, bytes: 1024))
    }

    var isRunning: Bool { lock.withLock { running } }

    func endEarly(with error: RecordError) {
        lock.withLock {
            running = false
            self.error = error
        }
    }

    func takeError() -> RecordError? {
        lock.withLock {
            defer { error = nil }
            return error
        }
    }

    func stop() async -> Result<SavedRecording, RecordError> {
        lock.withLock {
            running = false
            stops += 1
            return result
        }
    }
}

/// Tests for `RecordingState`, upload consent rules and `RecordingController`'s Esc/tray/error lifecycle.
final class RecordingStateTests: XCTestCase {
    func testStateTransitionsFollowIdleChoosingRecordingIdle() {
        var state = RecordingState()
        XCTAssertEqual(state.phase, .idle)
        XCTAssertEqual(state.handlePress(), .choose)
        XCTAssertEqual(state.phase, .choosing)
        XCTAssertEqual(state.handlePress(), .ignore)
        XCTAssertEqual(state.phase, .choosing)
        XCTAssertTrue(state.begin())
        XCTAssertEqual(state.phase, .recording)
        XCTAssertFalse(state.begin())
        XCTAssertEqual(state.handlePress(), .stop)
        XCTAssertEqual(state.phase, .idle)
    }

    func testDoubleStopAndCancelChoosing() {
        var state = RecordingState()
        XCTAssertNil(state.stop(.user))
        XCTAssertEqual(state.handlePress(ai: true), .choose)
        XCTAssertTrue(state.ai)
        state.cancelChoosing()
        XCTAssertEqual(state.phase, .idle)
        XCTAssertFalse(state.ai)
        XCTAssertTrue(state.begin(ai: true))
        XCTAssertEqual(state.stop(.off), .off)
        XCTAssertNil(state.stop(.user))
    }

    func testPressStaticHelper() {
        XCTAssertEqual(RecordingState.press(recording: false, choosing: false), .choose)
        XCTAssertEqual(RecordingState.press(recording: false, choosing: true), .ignore)
        XCTAssertEqual(RecordingState.press(recording: true, choosing: false), .stop)
        XCTAssertEqual(RecordingState.press(recording: true, choosing: true), .stop)
    }

    func testOnlyAUserStopMayUploadToAI() {
        XCTAssertTrue(RecordingState.uploads(.user, ai: true))
        XCTAssertFalse(RecordingState.uploads(.off, ai: true))
        XCTAssertFalse(RecordingState.uploads(.ended, ai: true))
        XCTAssertFalse(RecordingState.uploads(.user, ai: false))
        XCTAssertFalse(RecordingState.uploads(.off, ai: false))
        XCTAssertFalse(RecordingState.uploads(.ended, ai: false))
    }

    func testRecorderErrorForcesEndedStopCause() {
        XCTAssertEqual(RecordingState.effectiveStop(.user, hasError: false), .user)
        XCTAssertEqual(RecordingState.effectiveStop(.off, hasError: false), .off)
        XCTAssertEqual(RecordingState.effectiveStop(.user, hasError: true), .ended)
        XCTAssertEqual(RecordingState.effectiveStop(.off, hasError: true), .ended)
    }

    func testFormatFallsBackToMp4AndAiForcesMp4() {
        let hevc = SnipOptions(TomlTable(["record_format": .string("mp4-hevc")]))
        XCTAssertEqual(RecordingState.format(hevc, ai: false), .mp4Hevc)
        XCTAssertEqual(RecordingState.format(hevc, ai: true), .mp4)
        let wmv = SnipOptions(TomlTable(["record_format": .string("wmv")]))
        XCTAssertEqual(RecordingState.format(wmv, ai: false), .mp4)
    }

    func testTipSavedStemAndErrorMapping() {
        XCTAssertEqual(
            RecordingState.tip(hotkey: "Option+Shift+R", esc: true),
            "Recording. Option+Shift+R, Esc or Stop recording in this menu stops it.")
        XCTAssertEqual(
            RecordingState.tip(hotkey: "Option+Shift+R", esc: false),
            "Recording. Option+Shift+R or Stop recording in this menu stops it.")
        XCTAssertEqual(
            RecordingState.tip(hotkey: " ", esc: false),
            "Recording. Stop recording in this menu stops it.")
        XCTAssertEqual(RecordingState.saved(name: "rec-1.mp4"), "Saved rec-1.mp4")
        XCTAssertEqual(
            RecordingState.saved(name: "rec-1.mp4", cause: RecordError.diskFull.message),
            "\(RecordError.diskFull.message) Saved rec-1.mp4")
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(secondsFromGMT: 0) ?? .current
        let date = Date(timeIntervalSince1970: 1_765_791_000)
        XCTAssertEqual(RecordingState.stem(date, calendar: calendar), "rec-20251215-093000")

        let noMic = RecordingState.snipError(.noAudioDevice("microphone"))
        XCTAssertEqual(noMic.code, "no_audio_device")
        XCTAssertEqual(noMic.message, "No microphone found. Connect one or choose another sound option.")
        let denied = RecordingState.snipError(.unsupported("Microphone access is off."))
        XCTAssertEqual(denied.code, "unsupported")
        XCTAssertTrue(denied.message.contains("Microphone access is off."))
        XCTAssertEqual(RecordingState.snipError(.diskFull).code, "save")
        XCTAssertEqual(RecordingState.snipError(.stopped).code, "record")
    }

    func testEscIsHeldOnlyWhileRecordingAndReleasesOnStop() async {
        let held = Locked(0)
        let released = Locked(0)
        let escAction = Locked<(@Sendable () -> Void)?>(nil)
        let tips = Locked<[String?]>([])
        let notices = Locked<[(String, Bool)]>([])
        let recorded = Locked<[(RecordedFile, Bool)]>([])

        let controller = RecordingController(
            holdEsc: { action in
                held.withLock { $0 += 1 }
                escAction.withLock { $0 = action }
                return { released.withLock { $0 += 1 } }
            },
            setTray: { tip in tips.withLock { $0.append(tip) } },
            notify: { message, isError in notices.withLock { $0.append((message, isError)) } },
            onRecorded: { file, upload in recorded.withLock { $0.append((file, upload)) } })

        XCTAssertEqual(held.withLock { $0 }, 0)
        XCTAssertTrue(controller.beginStart())
        XCTAssertFalse(controller.beginStart())
        XCTAssertEqual(controller.press(), .ignore)

        let fake = FakeRecording()
        let token = controller.attach(fake, ai: true, hotkey: "Option+Shift+R")
        XCTAssertNotNil(token)
        XCTAssertTrue(controller.isRecording)
        XCTAssertEqual(held.withLock { $0 }, 1)
        XCTAssertEqual(released.withLock { $0 }, 0)
        XCTAssertEqual(
            tips.withLock { $0.last ?? nil },
            "Recording. Option+Shift+R, Esc or Stop recording in this menu stops it.")

        escAction.withLock { $0 }?()
        for _ in 0..<50 where controller.isRecording {
            try? await Task.sleep(nanoseconds: 10_000_000)
        }
        XCTAssertFalse(controller.isRecording)
        XCTAssertEqual(released.withLock { $0 }, 1)
        XCTAssertNil(tips.withLock { $0.last ?? "unexpected" })
        XCTAssertEqual(fake.stops, 1)
        XCTAssertEqual(notices.withLock { $0.first?.0 }, "Saved rec-20261216-093000.mp4")
        XCTAssertEqual(recorded.withLock { $0.first?.1 }, true)

        // Second stop is a no-op.
        let again = await controller.stop(.user)
        XCTAssertNil(again)
        XCTAssertEqual(fake.stops, 1)
        XCTAssertEqual(released.withLock { $0 }, 1)
    }

    func testFailedEscRegistrationStillRecordsAndErrorPreventsUpload() async throws {
        let tips = Locked<[String?]>([])
        let recorded = Locked<[(RecordedFile, Bool)]>([])
        let controller = RecordingController(
            holdEsc: { _ in nil },
            setTray: { tip in tips.withLock { $0.append(tip) } },
            notify: { _, _ in },
            onRecorded: { file, upload in recorded.withLock { $0.append((file, upload)) } })

        let first = FakeRecording()
        first.endEarly(with: .diskFull)
        let firstToken = try XCTUnwrap(controller.attach(first, ai: true, hotkey: "Option+Shift+R"))
        XCTAssertEqual(
            tips.withLock { $0.last ?? nil },
            "Recording. Option+Shift+R or Stop recording in this menu stops it.")

        // Even when the user asks to stop, the recorder error forces `.ended` and blocks upload.
        let outcome = await controller.stop(.user)
        XCTAssertEqual(outcome?.cause, .ended)
        XCTAssertEqual(outcome?.upload, false)
        XCTAssertEqual(outcome?.isError, true)
        XCTAssertEqual(recorded.withLock { $0.first?.1 }, false)

        // A late end check for the first recording does not stop the second one.
        let second = FakeRecording()
        let secondToken = try XCTUnwrap(controller.attach(second, ai: false, hotkey: "Option+Shift+R"))
        XCTAssertNotEqual(firstToken, secondToken)
        let stale = await controller.stopIfEnded(token: firstToken)
        XCTAssertNil(stale)
        XCTAssertTrue(controller.isRecording)
        _ = await controller.stop(.off)
        XCTAssertFalse(controller.isRecording)
        XCTAssertEqual(recorded.withLock { $0.last?.1 }, false)
    }
}
