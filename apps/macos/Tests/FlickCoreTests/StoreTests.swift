import XCTest

@testable import FlickCore

final class StoreTests: XCTestCase {
    private let day: Int64 = 86_400_000

    private func makeDirectory() throws -> URL {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("flick-store-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: directory) }
        return directory
    }

    private func count(_ file: URL, _ table: String) throws -> Int {
        let database = try SqliteDatabase(path: file.path)
        defer { database.close() }
        return Int(try database.query("SELECT count(*) FROM \(table)") { $0.integer(0) }.first ?? -1)
    }

    // MARK: frecency

    func testLaunchesDecayAndCount() throws {
        let store = try Store.openInMemory()
        store.recordLaunch(itemKey: "app:a", kind: "app", prefix: nil, atMs: 0)
        store.recordLaunch(itemKey: "app:a", kind: "app", prefix: nil, atMs: 7 * day)
        let rows = try store.loadFrecency()
        XCTAssertEqual(rows.count, 1)
        XCTAssertEqual(rows[0].itemKey, "app:a")
        XCTAssertEqual(rows[0].uses, 2)
        XCTAssertEqual(rows[0].lastUsedMs, 7 * day)
        XCTAssertEqual(rows[0].score, 1.5, accuracy: 1e-9)
    }

    func testHalfLifeIsConfigurable() throws {
        let store = try Store.openInMemory()
        store.setHalfLifeDays(14)
        store.recordLaunch(itemKey: "k", kind: "app", prefix: nil, atMs: 0)
        store.recordLaunch(itemKey: "k", kind: "app", prefix: nil, atMs: 14 * day)
        XCTAssertEqual(try store.loadFrecency()[0].score, 1.5, accuracy: 1e-9)
        store.setHalfLifeDays(0)
        store.recordLaunch(itemKey: "j", kind: "app", prefix: nil, atMs: 0)
        store.recordLaunch(itemKey: "j", kind: "app", prefix: nil, atMs: day)
        let score = try store.loadFrecency().first { $0.itemKey == "j" }?.score ?? 0
        XCTAssertEqual(score, 1.5, accuracy: 1e-9, "a half-life below one day counts as one")
    }

    func testKindIsUpdatedOnTheNextLaunch() throws {
        let store = try Store.openInMemory()
        store.recordLaunch(itemKey: "x", kind: "app", prefix: nil, atMs: 1)
        store.recordLaunch(itemKey: "x", kind: "file", prefix: nil, atMs: 2)
        XCTAssertEqual(try store.loadFrecency().first?.kind, "file")
    }

    func testPrefixChoiceFollowsCountThenRecency() throws {
        let store = try Store.openInMemory()
        store.recordLaunch(itemKey: "a", kind: "app", prefix: "Ab", atMs: 1)
        store.recordLaunch(itemKey: "b", kind: "app", prefix: "ab", atMs: 2)
        XCTAssertEqual(try store.prefixChoice("AB"), "b", "same count: the newest wins")
        store.recordLaunch(itemKey: "a", kind: "app", prefix: "ab", atMs: 3)
        XCTAssertEqual(try store.prefixChoice("ab"), "a", "more picks win")
        XCTAssertNil(try store.prefixChoice("zz"))
    }

    func testRecordPrefixChoiceAddsToTheCount() throws {
        let store = try Store.openInMemory()
        store.recordPrefixChoice(prefix: "q", itemKey: "x", atMs: 1)
        store.recordPrefixChoice(prefix: "q", itemKey: "y", atMs: 2)
        store.recordPrefixChoice(prefix: "Q", itemKey: "x", atMs: 3)
        XCTAssertEqual(try store.prefixChoice("q"), "x")
    }

    func testClearFrecencyKeepsOtherTables() throws {
        let store = try Store.openInMemory()
        store.recordLaunch(itemKey: "a", kind: "app", prefix: "a", atMs: 1)
        store.ratesUpsert([RateRow(currency: "USD", perEur: 1.1, rateDate: "2026-12-04", fetchedAt: 5)])
        store.clear(.frecency)
        XCTAssertTrue(try store.loadFrecency().isEmpty)
        XCTAssertNil(try store.prefixChoice("a"))
        XCTAssertEqual(try store.ratesLoad().count, 1)
        store.clear(.all)
        XCTAssertTrue(try store.ratesLoad().isEmpty)
    }

    // MARK: caches

    func testNlCacheRoundTrip() throws {
        let store = try Store.openInMemory()
        let entry = NlCacheEntry(cacheKey: "k", phrase: "tax pdf", chosenPath: "/x.pdf", engine: "laya", p: 0.9)
        store.nlCachePut(entry)
        XCTAssertEqual(try store.nlCacheGet("k"), entry)
        store.nlCachePut(NlCacheEntry(cacheKey: "n", phrase: "p", chosenPath: "/y", engine: "kev", p: nil))
        XCTAssertNil(try store.nlCacheGet("n")?.p)
        XCTAssertNil(try store.nlCacheGet("missing"))
        store.clear(.nlCache)
        XCTAssertNil(try store.nlCacheGet("k"))
    }

    func testRatesUpsertReplaces() throws {
        let store = try Store.openInMemory()
        store.ratesUpsert([
            RateRow(currency: "USD", perEur: 1.1, rateDate: "d1", fetchedAt: 1),
            RateRow(currency: "INR", perEur: 90, rateDate: "d1", fetchedAt: 1),
        ])
        store.ratesUpsert([RateRow(currency: "USD", perEur: 1.2, rateDate: "d2", fetchedAt: 2)])
        let rows = try store.ratesLoad().sorted { $0.currency < $1.currency }
        XCTAssertEqual(rows.map(\.currency), ["INR", "USD"])
        XCTAssertEqual(rows[1].perEur, 1.2)
        XCTAssertEqual(rows[1].rateDate, "d2")
    }

    // MARK: pruning

    func testOpenPrunesOldLowScoresOnly() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("store.db")
        let now: Int64 = 1_800_000_000_000
        let (first, _) = try Store.open(at: file, clock: { now })
        first.recordLaunch(itemKey: "old", kind: "app", prefix: nil, atMs: now - 100 * day)
        first.recordLaunch(itemKey: "fresh", kind: "app", prefix: nil, atMs: now - 30 * day)
        first.recordLaunch(itemKey: "edge", kind: "app", prefix: nil, atMs: now - 89 * day)
        for _ in 0..<2000 {
            first.recordLaunch(itemKey: "loved", kind: "app", prefix: nil, atMs: now - 100 * day)
        }
        first.shutdown()
        let (second, report) = try Store.open(at: file, clock: { now })
        XCTAssertFalse(report.reset)
        let keys = Set(try second.loadFrecency().map(\.itemKey))
        XCTAssertEqual(keys, ["fresh", "edge", "loved"])
        second.shutdown()
    }

    func testOpenKeepsOnlyTheNewestFiveHundredNlEntries() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("store.db")
        let clock = Counter()
        let (first, _) = try Store.open(at: file, clock: { clock.next() })
        for index in 0..<520 {
            let entry = NlCacheEntry(cacheKey: "k\(index)", phrase: "p", chosenPath: "/", engine: "e", p: nil)
            first.nlCachePut(entry)
        }
        first.shutdown()
        let (second, _) = try Store.open(at: file, clock: { clock.next() })
        XCTAssertNil(try second.nlCacheGet("k0"))
        XCTAssertNil(try second.nlCacheGet("k19"))
        XCTAssertNotNil(try second.nlCacheGet("k20"))
        XCTAssertNotNil(try second.nlCacheGet("k519"))
        second.shutdown()
    }

    // MARK: write-behind and data loss

    func testWritesAreBatchedUntilFlushed() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("store.db")
        let (store, _) = try Store.open(at: file, writeBehind: 3600)
        store.recordLaunch(itemKey: "a", kind: "app", prefix: nil, atMs: 1)
        XCTAssertEqual(try store.loadFrecency().count, 1, "the store itself sees its queued writes")
        XCTAssertEqual(try count(file, "frecency"), 0, "another connection sees only committed data")
        store.flush()
        XCTAssertEqual(try count(file, "frecency"), 1)
        store.shutdown()
    }

    func testWriteBehindCommitsOnItsOwn() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("store.db")
        let (store, _) = try Store.open(at: file, writeBehind: 0.05)
        store.recordLaunch(itemKey: "a", kind: "app", prefix: nil, atMs: 1)
        let committed = expectation(description: "committed")
        DispatchQueue.global().async {
            for _ in 0..<100 where (try? self.count(file, "frecency")) != 1 {
                Thread.sleep(forTimeInterval: 0.05)
            }
            committed.fulfill()
        }
        wait(for: [committed], timeout: 10)
        XCTAssertEqual(try count(file, "frecency"), 1)
        store.shutdown()
    }

    func testShutdownCommitsTheLastBatchAndLaterWritesAreDropped() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("store.db")
        let (store, _) = try Store.open(at: file, writeBehind: 3600)
        store.recordLaunch(itemKey: "a", kind: "app", prefix: "a", atMs: 1)
        store.shutdown()
        XCTAssertEqual(try count(file, "frecency"), 1)
        XCTAssertEqual(try count(file, "prefix_learning"), 1)
        store.recordLaunch(itemKey: "b", kind: "app", prefix: nil, atMs: 2)
        store.shutdown()
        XCTAssertThrowsError(try store.loadFrecency()) { XCTAssertEqual($0 as? StoreError, .closed) }
        XCTAssertEqual(try count(file, "frecency"), 1)
    }

    func testClearCommitsAtOnce() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("store.db")
        let (store, _) = try Store.open(at: file, writeBehind: 3600)
        store.recordLaunch(itemKey: "a", kind: "app", prefix: nil, atMs: 1)
        store.flush()
        store.clear(.frecency)
        XCTAssertEqual(try count(file, "frecency"), 0, "a privacy clear is not left in the write-behind window")
        store.shutdown()
    }

    func testDroppingTheStoreCommits() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("store.db")
        do {
            let (store, _) = try Store.open(at: file, writeBehind: 3600)
            store.recordLaunch(itemKey: "a", kind: "app", prefix: nil, atMs: 1)
            store.flush()
            store.recordLaunch(itemKey: "b", kind: "app", prefix: nil, atMs: 2)
            XCTAssertEqual(try store.loadFrecency().count, 2)
        }
        XCTAssertEqual(try count(file, "frecency"), 2)
    }

    func testWriteFailuresAreCountedNotThrown() throws {
        let store = try Store.openInMemory()
        XCTAssertEqual(store.errorCount, 0)
        XCTAssertNil(store.lastError)
        store.recordLaunch(itemKey: "a", kind: "app", prefix: nil, atMs: 1)
        XCTAssertEqual(store.errorCount, 0)
    }

    // MARK: damaged files

    func testCorruptFileIsMovedAsideAndReplaced() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("store.db")
        try Data(repeating: 0x61, count: 4096).write(to: file)
        let (store, report) = try Store.open(at: file, clock: { 1_700_000_000_000 })
        XCTAssertTrue(report.reset)
        let names = try FileManager.default.contentsOfDirectory(atPath: directory.path)
        XCTAssertTrue(names.contains("store.db.corrupt-1700000000"), "\(names)")
        store.recordLaunch(itemKey: "a", kind: "app", prefix: nil, atMs: 1)
        XCTAssertEqual(try store.loadFrecency().count, 1)
        store.shutdown()
    }

    func testANewerSchemaVersionIsReset() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("store.db")
        let database = try SqliteDatabase(path: file.path)
        try database.execute("PRAGMA user_version = 7;")
        database.close()
        let (store, report) = try Store.open(at: file)
        XCTAssertTrue(report.reset)
        XCTAssertTrue(try store.loadFrecency().isEmpty)
        store.shutdown()
    }

    func testReopeningKeepsData() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("sub/store.db")
        let (first, firstReport) = try Store.open(at: file)
        XCTAssertFalse(firstReport.reset)
        first.recordLaunch(itemKey: "a", kind: "app", prefix: nil, atMs: Store.systemNowMs())
        first.shutdown()
        let (second, secondReport) = try Store.open(at: file)
        XCTAssertFalse(secondReport.reset)
        XCTAssertEqual(try second.loadFrecency().count, 1)
        second.shutdown()
    }

    func testSchemaHasTheWindowsTables() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("store.db")
        let (store, _) = try Store.open(at: file)
        store.shutdown()
        let database = try SqliteDatabase(path: file.path)
        let tables = try database.query("SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name") {
            $0.text(0)
        }
        database.close()
        XCTAssertEqual(
            tables, ["clip_history", "frecency", "nl_cache", "prefix_learning", "rate_cache", "secret_meta"])
    }
}

/// A clock that ticks one millisecond per read.
private final class Counter: @unchecked Sendable {
    private let lock = NSLock()
    private var value: Int64 = 1_800_000_000_000

    func next() -> Int64 {
        lock.lock()
        defer { lock.unlock() }
        value += 1
        return value
    }
}

extension StoreTests {
    /// Text holding a NUL is stored and read back whole, and is not taken for the text before the NUL.
    func testTextWithANulIsStoredWhole() throws {
        let store = try Store.openInMemory()
        store.clipPut(text: "visible", app: "", ts: 1, cap: 10)
        store.clipPut(text: "visible\u{0}hidden", app: "", ts: 2, cap: 10)
        store.flush()
        XCTAssertEqual(try store.clipList(10).map(\.text), ["visible\u{0}hidden", "visible"])
    }
}
