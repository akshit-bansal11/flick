import XCTest

@testable import FlickCore

/// Recent files in a fixed order, counting how often they are asked for.
private final class FakeRecents: RecentSource, @unchecked Sendable {
    let files: [RecentFile]
    private let count = Locked(0)

    var calls: Int { count.withLock { $0 } }

    init(_ files: [RecentFile]) {
        self.files = files
    }

    func newest(_ limit: Int) async -> [RecentFile] {
        count.withLock { $0 += 1 }
        return Array(files.prefix(limit))
    }
}

/// A clock the test moves forward.
private final class StepClock: UnixClock, @unchecked Sendable {
    private let now = Locked<Int64>(1_000_000)

    func unixMs() -> Int64 { now.withLock { $0 } }

    func advance(_ ms: Int64) {
        now.withLock { $0 += ms }
    }
}

final class RecentTests: XCTestCase {
    private let files = [
        RecentFile(path: "/Users/me/Docs/Report 2026.docx", isDirectory: false),
        RecentFile(path: "/Users/me/Docs/report-old.txt", isDirectory: false),
        RecentFile(path: "/Users/me/Projects", isDirectory: true),
        RecentFile(path: "/Users/me/Docs/Budget report.xlsx", isDirectory: false),
        RecentFile(path: "/Users/me/Docs/notes.md", isDirectory: false),
    ]

    private func findInput(_ text: String) -> Input {
        Input(raw: "/" + text, text: text, mode: .find, seq: 1)
    }

    private func started(
        _ files: [RecentFile], clock: UnixClock = StepClock(), opener: Opener = FakeOpener()
    ) async throws -> (RecentFeature, FakeRecents) {
        let source = FakeRecents(files)
        let feature = RecentFeature(source: source, opener: opener, clock: clock)
        try feature.start(makeCtx())
        let loaded = await eventually { feature.cached == min(files.count, RecentFeature.keep) }
        XCTAssertTrue(loaded)
        return (feature, source)
    }

    func testThreeNewestMatchesFirst() async throws {
        let (feature, _) = try await started(files)
        let rows = feature.query(findInput("report"))
        XCTAssertEqual(rows.map(\.title), ["Report 2026.docx", "report-old.txt", "Budget report.xlsx"])
        XCTAssertEqual(rows.map(\.score), [0, 1, 2].map { RecentFeature.topScore - 0.01 * Float($0) })
        XCTAssertEqual(rows[0].id, "file:/Users/me/Docs/Report 2026.docx")
        XCTAssertEqual(rows[0].source, "recent")
        XCTAssertEqual(rows[0].actions, [.primary, .location, .copyPath])
    }

    func testEveryWordMustMatchIgnoringCase() async throws {
        let (feature, _) = try await started(files)
        XCTAssertEqual(feature.query(findInput("REPORT old")).map(\.title), ["report-old.txt"])
        let folder = try XCTUnwrap(feature.query(findInput("proj")).first)
        XCTAssertEqual(folder.kind, .folder)
        XCTAssertTrue(feature.query(findInput("")).isEmpty)
        XCTAssertTrue(feature.query(findInput("   ")).isEmpty)
        XCTAssertTrue(feature.query(findInput("missing")).isEmpty)
    }

    func testAtMostThreeRows() async throws {
        let many = (0..<10).map { RecentFile(path: "/tmp/report \($0).txt", isDirectory: false) }
        let (feature, _) = try await started(many)
        let titles = feature.query(findInput("report")).map(\.title)
        XCTAssertEqual(titles, ["report 0.txt", "report 1.txt", "report 2.txt"])
    }

    func testStopEmptiesTheCache() async throws {
        let (feature, _) = try await started(files)
        feature.stop()
        XCTAssertEqual(feature.cached, 0)
        XCTAssertTrue(feature.query(findInput("report")).isEmpty)
    }

    func testReloadsAtMostEveryThirtySeconds() async throws {
        let clock = StepClock()
        let (feature, source) = try await started(files, clock: clock)
        await feature.prepare(findInput("report"))
        XCTAssertEqual(source.calls, 1)
        clock.advance(RecentFeature.reloadMs)
        await feature.prepare(findInput(""))
        XCTAssertEqual(source.calls, 1)
        await feature.prepare(findInput("report"))
        let reloaded = await eventually { source.calls == 2 }
        XCTAssertTrue(reloaded)
    }

    func testComposeDropsFilesShownAsRecentRows() {
        let recent = Item(id: "file:/a/B.txt", kind: .file, title: "B.txt", source: "recent")
        let duplicate = Item(id: "file:/a/b.txt", kind: .file, title: "b.txt", source: "files")
        let other = Item(id: "file:/a/c.txt", kind: .file, title: "c.txt", source: "files")
        let kept = SearchCompose.withoutRecentDuplicates([recent, duplicate, other])
        XCTAssertEqual(kept.map(\.id), ["file:/a/B.txt", "file:/a/c.txt"])
        XCTAssertEqual(SearchCompose.withoutRecentDuplicates([duplicate, other]).count, 2)
    }

    func testExecuteOpensRevealsAndCopies() async throws {
        let opener = FakeOpener()
        let (feature, _) = try await started(files, opener: opener)
        let row = try XCTUnwrap(feature.query(findInput("notes")).first)
        let opened = try await feature.execute(row, Action(kind: .primary))
        XCTAssertEqual(opened, .hideLauncher)
        let revealed = try await feature.execute(row, Action(kind: .location))
        XCTAssertEqual(revealed, .hideLauncher)
        let copied = try await feature.execute(row, Action(kind: .copyPath))
        XCTAssertEqual(copied, .copied)
        let path = "/Users/me/Docs/notes.md"
        XCTAssertEqual(opener.calls, ["open \(path)", "reveal \(path)", "copy \(path)"])
    }

    func testRecentQuerySpeed() async throws {
        let many = (0..<RecentFeature.keep).map {
            RecentFile(path: "/Users/me/Documents/project \($0)/file-\($0) report.txt", isDirectory: false)
        }
        let (feature, _) = try await started(many)
        let inputs = ["zzz", "report 29", "file"].map(findInput)
        var times: [Double] = []
        for round in 0..<1000 {
            times.append(milliseconds { _ = feature.query(inputs[round % inputs.count]) })
        }
        // The 0.5 ms budget is asserted by the release step in macos.yml; a debug build is several times slower.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: recent query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}
