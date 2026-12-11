import XCTest

@testable import FlickCore

/// A fixed window list that records focus and close calls.
private final class FakeWindows: WindowSource, @unchecked Sendable {
    private struct State {
        let list: [WindowInfo]
        let allowed: Bool
        var lists = 0
        var calls: [String] = []
    }

    private let state: Locked<State>

    init(_ list: [WindowInfo], allowed: Bool = true) {
        state = Locked(State(list: list, allowed: allowed))
    }

    var lists: Int { state.withLock { $0.lists } }
    var calls: [String] { state.withLock { $0.calls } }

    func allowed() -> Bool { state.withLock { $0.allowed } }

    func list() -> [WindowInfo]? {
        state.withLock {
            $0.lists += 1
            return $0.list
        }
    }

    func focus(pid: Int32, number: Int) throws {
        guard number != 99 else { throw WindowError.gone }
        state.withLock { $0.calls.append("focus \(pid)-\(number)") }
    }

    func close(pid: Int32, number: Int) throws {
        state.withLock { $0.calls.append("close \(pid)-\(number)") }
    }
}

final class WindowsTests: XCTestCase {
    private func window(_ number: Int, _ title: String, _ app: String, minimised: Bool = false) -> WindowInfo {
        WindowInfo(pid: 7, number: number, title: title, app: app, minimised: minimised)
    }

    private func sample() -> [WindowInfo] {
        [
            window(1, "main.swift - Xcode", "Xcode"),
            window(2, "Inbox - Mail", "Mail", minimised: true),
            window(3, "Untitled - TextEdit", "TextEdit"),
        ]
    }

    private func windowsInput(_ text: String) -> Input {
        Input(raw: "@" + text, text: text, mode: .windows, seq: 1)
    }

    private func feature(
        _ source: FakeWindows, settings: FakeSettingsOpener = FakeSettingsOpener(), clock: FakeClock = FakeClock()
    ) throws -> WindowsFeature {
        let feature = WindowsFeature(source: source, settings: settings, clock: clock)
        try feature.start(makeCtx())
        return feature
    }

    func testEmptyTextListsFrontFirstWithNumberIds() async throws {
        let windows = try feature(FakeWindows(sample()))
        await windows.prepare(windowsInput(""))
        let rows = windows.query(windowsInput(""))
        XCTAssertEqual(rows.map(\.id), ["win:7-1", "win:7-2", "win:7-3"])
        XCTAssertEqual(rows[0].subtitle, "Xcode")
        XCTAssertEqual(rows[1].subtitle, "Mail - Minimised")
        XCTAssertEqual(rows[0].kind, .window)
        XCTAssertEqual(rows[0].actions, [.primary, .custom("close")])
        XCTAssertFalse(rows.contains { $0.id.contains("Xcode") })
    }

    func testSubtitleWithoutAppName() {
        XCTAssertEqual(WindowsFeature.subtitle(window(1, "A", "", minimised: true)), "Minimised")
        XCTAssertEqual(WindowsFeature.subtitle(window(1, "A", "")), "")
    }

    func testFiltersByTitleOrAppAndRanks() {
        let windows = WindowsFeature(source: FakeWindows([]), settings: FakeSettingsOpener())
        windows.install(sample())
        let rows = windows.query(windowsInput("textedit"))
        XCTAssertEqual(rows.map(\.id), ["win:7-3"])
        XCTAssertEqual(windows.query(windowsInput("xcode")).first?.id, "win:7-1")
        XCTAssertTrue(windows.query(windowsInput("zzzz")).isEmpty)
        XCTAssertEqual(windows.query(windowsInput("mail")).first?.id, "win:7-2")
    }

    func testCapsAtSixteenRows() {
        let windows = WindowsFeature(source: FakeWindows([]), settings: FakeSettingsOpener())
        windows.install((0..<40).map { window($0, "App", "App") })
        XCTAssertEqual(windows.query(windowsInput("")).count, 16)
        XCTAssertEqual(windows.query(windowsInput("app")).count, 16)
    }

    func testStopClearsTheSnapshot() async throws {
        let windows = try feature(FakeWindows(sample()))
        await windows.prepare(windowsInput(""))
        windows.stop()
        XCTAssertTrue(windows.query(windowsInput("")).isEmpty)
        await windows.prepare(windowsInput(""))
        XCTAssertTrue(windows.query(windowsInput("")).isEmpty)
    }

    func testPrepareKeepsAFreshSnapshot() async throws {
        let source = FakeWindows(sample())
        let clock = FakeClock()
        let windows = try feature(source, clock: clock)
        await windows.prepare(windowsInput(""))
        await windows.prepare(windowsInput("x"))
        XCTAssertEqual(source.lists, 1)
        clock.set(1000 + 750)
        await windows.prepare(windowsInput(""))
        XCTAssertEqual(source.lists, 2)
        XCTAssertEqual(windows.query(windowsInput("")).count, 3)
    }

    func testMissingAccessibilityShowsOnePermissionRow() async throws {
        let source = FakeWindows(sample(), allowed: false)
        let settings = FakeSettingsOpener()
        let windows = try feature(source, settings: settings)
        await windows.prepare(windowsInput(""))
        let rows = windows.query(windowsInput("mail"))
        XCTAssertEqual(rows.map(\.id), ["windows:permission"])
        XCTAssertEqual(source.lists, 0)
        let outcome = try await windows.execute(rows[0], Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(settings.opened, [WindowsFeature.accessibilityPane])
    }

    func testEnterFocusesAndHides() async throws {
        let source = FakeWindows(sample())
        let windows = try feature(source)
        await windows.prepare(windowsInput(""))
        let row = try XCTUnwrap(windows.query(windowsInput("textedit")).first)
        let outcome = try await windows.execute(row, Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(source.calls, ["focus 7-3"])
    }

    func testClosingRemovesTheRow() async throws {
        let source = FakeWindows(sample())
        let windows = try feature(source)
        await windows.prepare(windowsInput(""))
        let row = try XCTUnwrap(windows.query(windowsInput("")).first { $0.id == "win:7-2" })
        let outcome = try await windows.execute(row, Action(kind: .custom("close")))
        guard case .showItems(let rows) = outcome else { return XCTFail("expected rows") }
        XCTAssertEqual(rows.map(\.id), ["win:7-1", "win:7-3"])
        XCTAssertEqual(source.calls, ["close 7-2"])
        XCTAssertTrue(windows.query(windowsInput("inbox")).isEmpty)
    }

    func testClosingKeepsTheTypedFilter() async throws {
        let list = [
            window(1, "Docs - Safari", "Safari"),
            window(2, "Untitled - TextEdit", "TextEdit"),
            window(3, "Mail - Safari", "Safari"),
        ]
        let windows = try feature(FakeWindows(list))
        await windows.prepare(windowsInput(""))
        let rows = windows.query(windowsInput("safari"))
        XCTAssertEqual(rows.map(\.id), ["win:7-1", "win:7-3"])
        let outcome = try await windows.execute(rows[0], Action(kind: .custom("close")))
        guard case .showItems(let left) = outcome else { return XCTFail("expected rows") }
        XCTAssertEqual(left.map(\.id), ["win:7-3"])
    }

    func testAGoneWindowSaysSo() async throws {
        let windows = try feature(FakeWindows([window(99, "Old", "Gone")]))
        await windows.prepare(windowsInput(""))
        let row = try XCTUnwrap(windows.query(windowsInput("")).first)
        do {
            _ = try await windows.execute(row, Action(kind: .primary))
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertEqual(error, .other("That window is gone."))
        }
    }

    func testWindowsQuerySpeed() {
        let windows = WindowsFeature(source: FakeWindows([]), settings: FakeSettingsOpener())
        let apps = ["Safari", "Xcode", "Notes"]
        windows.install((0..<60).map { window($0, "Document \($0) - Project folder \($0 % 7)", apps[$0 % 3]) })
        let inputs = ["safari", "document 42", "zzz"].map(windowsInput)
        var times: [Double] = []
        for round in 0..<1000 {
            times.append(milliseconds { _ = windows.query(inputs[round % inputs.count]) })
        }
        // The 0.5 ms budget is asserted by the release step in macos.yml; a debug build is several times slower.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: windows query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}

final class WindowPairingTests: XCTestCase {
    /// Two windows of one app with the same frame get different entries, in front-to-back order.
    func testSameFrameWindowsGetDistinctEntries() {
        let frames: [String?] = ["a", "a", "b", nil]
        XCTAssertEqual(WindowPairing.pair(frames, ["a", "b", "a"]), [0, 2, 1, nil])
    }

    func testAWindowWithoutAnEntryLeftGetsNone() {
        XCTAssertEqual(WindowPairing.pair(["a", "a"], ["a"]), [0, nil])
    }
}
