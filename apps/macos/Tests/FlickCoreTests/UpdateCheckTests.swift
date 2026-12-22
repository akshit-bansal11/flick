import XCTest

@testable import FlickCore

/// A wall clock the test moves.
private final class MovableClock: UnixClock, @unchecked Sendable {
    let ms = Locked<Int64>(1_800_000_000_000)

    func unixMs() -> Int64 { ms.withLock { $0 } }
}

final class UpdateCheckTests: XCTestCase {
    private let page = releasePage

    private func makeChecker(
        on: Bool = true, running: String = "1.2.3", clock: MovableClock = MovableClock(),
        _ answer: @escaping @Sendable (CaptureRequest) -> CaptureReply?
    ) -> (UpdateChecker, FakeTransport) {
        var config = Config()
        config.general.checkUpdates = on
        let transport = FakeTransport(answer)
        let checker = UpdateChecker(
            transport: transport, config: ConfigBox(config), running: running, file: nil, clock: clock)
        return (checker, transport)
    }

    func testVersionCompareMatchesWindows() {
        XCTAssertTrue(ReleaseVersion.isNewer("v1.2.4", than: "1.2.3"))
        XCTAssertTrue(ReleaseVersion.isNewer("2.0.0", than: "1.9.9"))
        XCTAssertTrue(ReleaseVersion.isNewer("0.10.0", than: "0.9.0"))
        XCTAssertFalse(ReleaseVersion.isNewer("1.2.3", than: "1.2.3"))
        XCTAssertFalse(ReleaseVersion.isNewer("1.2.2", than: "1.2.3"))
        XCTAssertFalse(ReleaseVersion.isNewer("v1.3.0-beta.1", than: "1.2.3"))
        XCTAssertTrue(ReleaseVersion.isNewer("1.3.0+build5", than: "1.2.3"))
        XCTAssertFalse(ReleaseVersion.isNewer("9.9.9", than: "0.0.0-dev"))
        for bad in ["", "v", "latest", "1.2", "1.2.3.4", "a.b.c", "1.2.x", "1..3", "١.٢.٣"] {
            XCTAssertFalse(ReleaseVersion.isNewer(bad, than: "0.0.1"), bad)
        }
        XCTAssertEqual(ReleaseVersion.parse(" v10.20.30 "), [10, 20, 30])
    }

    func testReleasePageMustBeOnThisRepository() {
        XCTAssertEqual(ReleaseVersion.safeUrl(page), page)
        let fallback = "https://github.com/\(Brand.repo)/releases/latest"
        XCTAssertEqual(ReleaseVersion.safeUrl("https://evil.example/releases/tag/v9.0.0"), fallback)
        XCTAssertEqual(ReleaseVersion.safeUrl("https://github.com/someone/else/releases/tag/v9.0.0"), fallback)
    }

    func testOffSendsNothing() async {
        let (checker, transport) = makeChecker(on: false) { _ in nil }
        let result = await checker.check(manual: false)
        XCTAssertEqual(result, .skipped)
        XCTAssertTrue(transport.requests.isEmpty)
        XCTAssertNil(checker.available)
    }

    func testFindsANewerReleaseOnceADay() async throws {
        let clock = MovableClock()
        let tag = "v1.3.0"
        let (checker, transport) = makeChecker(clock: clock) { _ in releaseBody(tag) }
        let first = await checker.check(manual: false)
        XCTAssertEqual(first, .found(UpdateFound(version: "1.3.0", url: page)))
        XCTAssertEqual(checker.available?.version, "1.3.0")
        let request = try XCTUnwrap(transport.requests.first)
        XCTAssertEqual(request.method, "GET")
        XCTAssertEqual(request.url.absoluteString, "https://api.github.com/repos/\(Brand.repo)/releases/latest")
        XCTAssertEqual(request.headers["User-Agent"], "flick/1.2.3")
        XCTAssertNil(request.body)
        clock.ms.withLock { $0 += 23 * 3_600_000 }
        let again = await checker.check(manual: false)
        XCTAssertEqual(again, .skipped)
        XCTAssertEqual(transport.requests.count, 1)
        clock.ms.withLock { $0 += 3_600_000 }
        _ = await checker.check(manual: false)
        XCTAssertEqual(transport.requests.count, 2)
    }

    func testManualIgnoresTheSwitchAndTheDailyGate() async {
        let (checker, transport) = makeChecker(on: false) { _ in releaseBody("1.2.3") }
        let first = await checker.check(manual: true)
        let second = await checker.check(manual: true)
        XCTAssertEqual([first, second], [.upToDate, .upToDate])
        XCTAssertEqual(transport.requests.count, 2)
    }

    func testFailuresAndNoReleases() async {
        let (down, _) = makeChecker { _ in nil }
        let failed = await down.check(manual: true)
        XCTAssertEqual(failed, .failed)
        let (none, _) = makeChecker { _ in CaptureReply(status: 404) }
        let missing = await none.check(manual: true)
        XCTAssertEqual(missing, .upToDate)
        let (garbled, _) = makeChecker { _ in CaptureReply(status: 200, body: Data("<html>".utf8)) }
        let bad = await garbled.check(manual: true)
        XCTAssertEqual(bad, .failed)
        let (foreign, _) = makeChecker { _ in releaseBody("v2.0.0", url: "https://evil.example/x") }
        let moved = await foreign.check(manual: true)
        XCTAssertEqual(moved, .found(UpdateFound(version: "2.0.0", url: ReleaseVersion.releasesPrefix + "latest")))
    }

    func testPageStateFollowsChecks() async {
        let clock = MovableClock()
        let (checker, _) = makeChecker(clock: clock) { _ in releaseBody("1.2.3") }
        XCTAssertEqual(checker.pageState, .neverChecked)
        _ = await checker.check(manual: true)
        XCTAssertEqual(checker.pageState, .upToDate(1_800_000_000))
        let (down, _) = makeChecker { _ in nil }
        _ = await down.check(manual: false)
        XCTAssertEqual(down.pageState, .neverChecked)
        _ = await down.check(manual: true)
        XCTAssertEqual(down.pageState, .failed)
    }

    func testAFoundUpdateSurvivesARestartAndAFailedCheck() async {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).json")
        let online = Locked(true)
        let transport = FakeTransport { _ in online.withLock { $0 } ? releaseBody("v1.3.0") : nil }
        let first = UpdateChecker(transport: transport, config: ConfigBox(Config()), running: "1.2.3", file: file)
        _ = await first.check(manual: true)
        online.withLock { $0 = false }
        let second = UpdateChecker(transport: transport, config: ConfigBox(Config()), running: "1.2.3", file: file)
        let offered = UpdatePageState.available(UpdateFound(version: "1.3.0", url: page))
        XCTAssertEqual(second.pageState, offered)
        _ = await second.check(manual: true)
        XCTAssertEqual(second.pageState, offered)
        let updated = UpdateChecker(transport: transport, config: ConfigBox(Config()), running: "1.3.0", file: file)
        XCTAssertNil(updated.available)
    }

    func testStatusText() throws {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = try XCTUnwrap(TimeZone(identifier: "UTC"))
        let now = Date(timeIntervalSince1970: 1_800_000_000)
        XCTAssertEqual(UpdatePageState.neverChecked.text(), "Not checked yet")
        XCTAssertEqual(
            UpdatePageState.upToDate(1_800_000_000).text(now: now, calendar: calendar),
            "Up to date. Last checked today, 08:00")
        XCTAssertEqual(
            UpdatePageState.upToDate(1_799_913_600).text(now: now, calendar: calendar),
            "Up to date. Last checked 14 Jan, 08:00")
        XCTAssertEqual(UpdatePageState.failed.buttonTitle, "Try again")
    }

    func testStaleness() {
        XCTAssertTrue(UpdateChecker.isStale(now: 100_000, last: 0))
        XCTAssertFalse(UpdateChecker.isStale(now: 100_000, last: 100_000 - 3600))
        XCTAssertTrue(UpdateChecker.isStale(now: 100_000, last: 200_000))
    }
}

/// The release page the fake GitHub names.
private let releasePage = "https://github.com/\(Brand.repo)/releases/tag/v1.3.0"

/// A GitHub `releases/latest` answer for `tag`.
private func releaseBody(_ tag: String, url: String = releasePage) -> CaptureReply {
    let json = "{\"tag_name\":\"\(tag)\",\"html_url\":\"\(url)\",\"assets\":[]}"
    return CaptureReply(status: 200, body: Data(json.utf8))
}
