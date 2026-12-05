import XCTest

@testable import FlickCore

final class PortsTests: XCTestCase {
    private func setup(deny: Bool = false) throws -> (PortsFeature, FakePortsOS, FakeClock) {
        let os = FakePortsOS(deny: deny)
        let clock = FakeClock()
        let feature = PortsFeature(os: os, clock: clock)
        try feature.start(makeCtx())
        return (feature, os, clock)
    }

    private func kill(_ feature: PortsFeature, _ item: Item, _ token: String? = nil) async throws -> Outcome {
        try await feature.execute(item, Action(kind: .kill, confirmToken: token))
    }

    private func token(_ outcome: Outcome, file: StaticString = #filePath, line: UInt = #line) -> String {
        guard case .needsConfirm(let token, _) = outcome else {
            XCTFail("expected needsConfirm, got \(outcome)", file: file, line: line)
            return ""
        }
        return token
    }

    private func processItem(_ feature: PortsFeature, _ pid: Int, _ name: String) async throws -> Item {
        let query = try XCTUnwrap(feature.query(commandInput("port 3000")).first)
        let outcome = try await feature.execute(query, Action(kind: .primary))
        guard case .showItems(let items) = outcome else {
            XCTFail("expected items")
            return query
        }
        return try XCTUnwrap(items.first { $0.id == "ports:pid:\(pid)" }, name)
    }

    func testParses() {
        XCTAssertEqual(PortsAsk.parse("port 3000"), .port(3000))
        XCTAssertEqual(PortsAsk.parse(" Port "), .port(nil))
        XCTAssertEqual(PortsAsk.parse("proc Chrome"), .proc("chrome"))
        XCTAssertEqual(PortsAsk.parse("potr 3000"), .port(3000))
        XCTAssertEqual(PortsAsk.parse("prco chrome"), .proc("chrome"))
        for bad in ["", "proc", "port abc", "port 99999", "portal", "chrome"] {
            XCTAssertNil(PortsAsk.parse(bad), bad)
        }
    }

    func testFormatsRows() {
        let row = FakePortsOS.row(1234, "node")
        let plain = ProcFormat.row(row, showCmd: false)
        XCTAssertEqual(plain.title, "node · PID 1234")
        XCTAssertEqual(plain.subtitle, "TCP 127.0.0.1:3000 LISTEN · 120 MB · up 2 h 1 min")
        let long = ProcFormat.row(row, showCmd: true)
        XCTAssertTrue(long.subtitle.hasSuffix("…"))
        XCTAssertTrue(long.subtitle.contains(String(repeating: "x", count: 80)))
        XCTAssertFalse(long.subtitle.contains(String(repeating: "x", count: 81)))
        XCTAssertEqual(ProcFormat.memory(3 * 1024 * 1024 * 1024), "3.0 GB")
        XCTAssertEqual(ProcFormat.uptime(59), "59 s")
        XCTAssertEqual(ProcFormat.uptime(90_000), "1 d 1 h")
    }

    func testQueryIsCheapAndOneRow() throws {
        let (feature, _, _) = try setup()
        let rows = feature.query(commandInput("port 3000"))
        XCTAssertEqual(rows.count, 1)
        XCTAssertEqual(rows[0].title, "Show what's on port 3000")
        XCTAssertTrue(feature.query(commandInput("hello")).isEmpty)
        let input = commandInput("port 3000")
        XCTAssertLessThan(percentile95((0..<500).map { _ in milliseconds { _ = feature.query(input) } }), 0.5)
    }

    func testExecuteListsProcessesSortedByPid() async throws {
        let (feature, _, _) = try setup()
        let query = try XCTUnwrap(feature.query(commandInput("port 3000")).first)
        let outcome = try await feature.execute(query, Action(kind: .primary))
        guard case .showItems(let items) = outcome else { return XCTFail("expected items") }
        XCTAssertEqual(items.map(\.id), ["ports:pid:10", "ports:pid:20"])
        XCTAssertEqual(items[0].kind, .process)
        XCTAssertEqual(items[0].actions, [.kill])
    }

    func testKillNeedsConfirmAndTheTokenIsSingleUse() async throws {
        let (feature, os, clock) = try setup()
        let item = try await processItem(feature, 10, "a")
        let issued = token(try await kill(feature, item))
        XCTAssertEqual(os.killed, [])
        clock.set(2000)
        let outcome = try await kill(feature, item, issued)
        XCTAssertEqual(outcome, .done)
        XCTAssertEqual(os.killed, [10])
        _ = token(try await kill(feature, item, issued))
        XCTAssertEqual(os.killed.count, 1)
    }

    func testExpiredOrWrongPidTokenDoesNotKill() async throws {
        let (feature, os, clock) = try setup()
        let first = try await processItem(feature, 10, "a")
        let second = try await processItem(feature, 20, "b")
        let issued = token(try await kill(feature, first))
        _ = token(try await kill(feature, second, issued))
        let late = token(try await kill(feature, first))
        clock.set(1000 + 3100)
        _ = token(try await kill(feature, first, late))
        XCTAssertEqual(os.killed, [])
    }

    func testDeniedKillSaysWhy() async throws {
        let (feature, _, _) = try setup(deny: true)
        let item = try await processItem(feature, 10, "a")
        let issued = token(try await kill(feature, item))
        do {
            _ = try await kill(feature, item, issued)
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertTrue("\(error)".contains("another user or the system"), "\(error)")
        }
    }

    func testLsofOutputBecomesConnectionTexts() {
        let text = """
            p123
            f4
            n127.0.0.1:3000
            TST=LISTEN
            TQR=0
            f5
            n*:3000
            TST=LISTEN
            p456
            f3
            n*:5353
            """
        XCTAssertEqual(
            ProcParsers.lsof(text, proto: "TCP"), [123: ["TCP 127.0.0.1:3000 LISTEN", "TCP *:3000 LISTEN"]])
        XCTAssertEqual(
            ProcParsers.lsof(text, proto: "UDP"),
            [123: ["UDP 127.0.0.1:3000", "UDP *:3000"], 456: ["UDP *:5353"]])
        XCTAssertTrue(ProcParsers.lsof("", proto: "TCP").isEmpty)
    }

    func testPsOutputKeepsPathsWithSpaces() {
        let text = """
              101  20480  01:02:03 /usr/sbin/cfprefsd
            12345 2048000 2-03:04:05 /Applications/Visual Studio Code.app/Contents/MacOS/Electron
                1   9000       00:07 /sbin/launchd
            garbage
            """
        let rows = ProcParsers.ps(text)
        XCTAssertEqual(rows.map(\.pid), [101, 12345, 1])
        XCTAssertEqual(rows[0].upSecs, 3723)
        XCTAssertEqual(rows[1].upSecs, 183_845)
        XCTAssertEqual(rows[1].name, "Electron")
        XCTAssertEqual(rows[2].upSecs, 7)
        let joined = ProcParsers.rows(conns: [101: ["TCP *:1 LISTEN"]], ps: rows, nameFilter: nil)
        XCTAssertEqual(joined.map(\.pid), [101])
        XCTAssertEqual(joined[0].memBytes, 20480 * 1024)
        let named = ProcParsers.rows(conns: [:], ps: rows, nameFilter: "electron")
        XCTAssertEqual(named.map(\.pid), [12345])
    }

    func testElapsedTimeFormats() {
        XCTAssertEqual(ProcParsers.etime("05:09"), 309)
        XCTAssertEqual(ProcParsers.etime("01:02:03"), 3723)
        XCTAssertEqual(ProcParsers.etime("2-03:04:05"), 183_845)
        for bad in ["", "5", "x:y", "1-2-3:04:05"] {
            XCTAssertNil(ProcParsers.etime(bad), bad)
        }
    }

    func testCommandLinesAreReadPerPid() {
        let text = "  101 /usr/sbin/cfprefsd -x\n12345 node server.js --port 3000\n"
        XCTAssertEqual(ProcParsers.args(text), [101: "/usr/sbin/cfprefsd -x", 12345: "node server.js --port 3000"])
    }
}
