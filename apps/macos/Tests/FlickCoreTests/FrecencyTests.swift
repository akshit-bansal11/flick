import XCTest

@testable import FlickCore

final class FrecencyTests: XCTestCase {
    private let day: Int64 = 86_400_000
    private let tolerance = 1e-6

    // MARK: shared vectors

    func testFrecencyVectors() throws {
        let rows = try Vectors.rows("frecency.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            switch row[0] {
            case "D":
                let got = Frecency.decayed(
                    number(row[1]), last: whole(row[2]), now: whole(row[3]), halfLifeDays: number(row[4]))
                XCTAssertEqual(got, number(row[5]), accuracy: tolerance, "\(row)")
            case "S":
                XCTAssertEqual(Double(Frecency.squash(number(row[1]))), number(row[2]), accuracy: tolerance, "\(row)")
            case "B":
                let known = row[1] == "-" ? nil : FrecencyScore(score: number(row[1]), lastUsedMs: whole(row[2]))
                let got = Frecency.boost(
                    known, now: whole(row[3]), halfLifeDays: number(row[4]), prefixLearned: row[5] == "1")
                XCTAssertEqual(Double(got), number(row[6]), accuracy: tolerance, "\(row)")
            default:
                XCTFail("unknown row kind in \(row)")
            }
        }
    }

    func testStoreVectors() throws {
        let rows = try Vectors.rows("store.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            switch row[0] {
            case "P": try checkPrune(age: whole(row[1]), launches: Int(whole(row[2])), want: row[3])
            case "Q": try checkLearned(row[1], query: row[2], want: row[3])
            default: XCTFail("unknown row kind in \(row)")
            }
        }
    }

    private func checkPrune(age: Int64, launches: Int, want: String) throws {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("flick-prune-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let file = directory.appendingPathComponent("store.db")
        let now: Int64 = 1_800_000_000_000
        let (first, _) = try Store.open(at: file, clock: { now })
        for _ in 0..<launches {
            first.recordLaunch(itemKey: "k", kind: "app", prefix: nil, atMs: now - age * day)
        }
        first.shutdown()
        let (second, _) = try Store.open(at: file, clock: { now })
        let kept = try !second.loadFrecency().isEmpty
        second.shutdown()
        XCTAssertEqual(kept ? "kept" : "pruned", want, "age \(age) launches \(launches)")
    }

    private func checkLearned(_ sequence: String, query: String, want: String) throws {
        let store = try Store.openInMemory()
        for (index, pick) in sequence.split(separator: ";").enumerated() {
            let parts = pick.split(separator: ">", maxSplits: 1).map(String.init)
            store.recordLaunch(itemKey: parts[1], kind: "app", prefix: parts[0], atMs: Int64(index + 1))
        }
        XCTAssertEqual(try store.prefixChoice(query) ?? "-", want, "\(sequence) / \(query)")
    }

    private func number(_ field: String) -> Double {
        Double(field) ?? .nan
    }

    private func whole(_ field: String) -> Int64 {
        Int64(field) ?? 0
    }

    // MARK: formula

    func testDecayHalvesEveryHalfLife() {
        XCTAssertEqual(Frecency.decayed(8, last: 0, now: 7 * day, halfLifeDays: 7), 4, accuracy: 1e-12)
        XCTAssertEqual(Frecency.decayed(8, last: 0, now: 21 * day, halfLifeDays: 7), 1, accuracy: 1e-12)
        XCTAssertEqual(Frecency.decayed(8, last: 5, now: 5, halfLifeDays: 7), 8)
    }

    func testDecayNeverGrowsBackwardsInTime() {
        XCTAssertEqual(Frecency.decayed(3, last: 10 * day, now: 0, halfLifeDays: 7), 3)
    }

    func testHalfLifeBelowOneDayCountsAsOne() {
        let zero = Frecency.decayed(2, last: 0, now: day, halfLifeDays: 0)
        let one = Frecency.decayed(2, last: 0, now: day, halfLifeDays: 1)
        XCTAssertEqual(zero, one)
    }

    func testSquashIsBoundedAndHalfwayAtTheSoftPoint() {
        XCTAssertEqual(Frecency.squash(0), 0)
        XCTAssertEqual(Frecency.squash(3), 0.3, accuracy: 1e-6)
        XCTAssertEqual(Frecency.squash(9), 0.45, accuracy: 1e-6)
        XCTAssertLessThan(Frecency.squash(1e9), Frecency.maxBoost + 1e-6)
    }

    func testAPrefixChoiceBeatsAnyFrecencyNudge() {
        XCTAssertGreaterThan(Frecency.prefixBoost, Frecency.maxBoost + 1)
        let top = FrecencyScore(score: 1e9, lastUsedMs: 0)
        let nudged = Frecency.boost(top, now: 0, halfLifeDays: 7, prefixLearned: false)
        XCTAssertLessThan(nudged, Frecency.prefixBoost)
        XCTAssertEqual(Frecency.boost(nil, now: 0, halfLifeDays: 7, prefixLearned: true), Frecency.prefixBoost)
    }

    // MARK: the book

    func testChosenRaisesTheAggregateAndLearnsThePrefix() {
        var book = FrecencyBook()
        let pick = book.chosen(itemKey: "app:a", source: "apps", text: "Sa", now: 0)
        XCTAssertEqual(pick, FrecencyPick(itemKey: "app:a", prefix: "sa"))
        XCTAssertEqual(book.score(of: "app:a"), FrecencyScore(score: 1, lastUsedMs: 0))
        _ = book.chosen(itemKey: "app:a", source: "apps", text: "sa", now: 7 * day)
        XCTAssertEqual(book.score(of: "app:a")?.score ?? 0, 1.5, accuracy: 1e-9)
        XCTAssertGreaterThan(book.boost(text: "SA", itemKey: "app:a", now: 7 * day), Frecency.prefixBoost)
        XCTAssertLessThan(book.boost(text: "sb", itemKey: "app:a", now: 7 * day), Frecency.prefixBoost)
        XCTAssertEqual(book.boost(text: "sa", itemKey: "app:other", now: 7 * day), 0)
    }

    func testPrivateSourcesTeachNothing() {
        for source in Frecency.privateSources {
            var book = FrecencyBook()
            XCTAssertNil(book.chosen(itemKey: "x", source: source, text: "q", now: 1))
            XCTAssertNil(book.score(of: "x"), source)
            XCTAssertEqual(book.boost(text: "q", itemKey: "x", now: 1), 0)
        }
    }

    func testABlankTextOrLearningOffLearnsNoPrefix() {
        var book = FrecencyBook()
        XCTAssertNil(book.chosen(itemKey: "x", source: "apps", text: "   ", now: 1)?.prefix)
        var off = FrecencyBook(learning: false)
        XCTAssertNil(off.chosen(itemKey: "x", source: "apps", text: "abc", now: 1)?.prefix)
        XCTAssertEqual(off.boost(text: "abc", itemKey: "x", now: 1), Frecency.squash(1))
    }

    func testLoadDoesNotOverwriteLaunchesMadeWhileLoading() {
        var book = FrecencyBook()
        _ = book.chosen(itemKey: "a", source: "apps", text: "", now: 50)
        let rows = [
            FrecencyRow(itemKey: "a", kind: "app", score: 9, uses: 9, lastUsedMs: 1),
            FrecencyRow(itemKey: "b", kind: "app", score: 2, uses: 2, lastUsedMs: 1),
        ]
        book.load(rows)
        XCTAssertEqual(book.score(of: "a"), FrecencyScore(score: 1, lastUsedMs: 50))
        XCTAssertEqual(book.score(of: "b"), FrecencyScore(score: 2, lastUsedMs: 1))
    }

    func testLearnedPrefixFromTheStoreFillsOnlyTheGaps() {
        var book = FrecencyBook()
        XCTAssertFalse(book.knows(prefix: "q"))
        book.learned(prefix: "q", choice: nil)
        XCTAssertTrue(book.knows(prefix: "q"))
        book.learned(prefix: "q", choice: "x")
        XCTAssertEqual(book.boost(text: "q", itemKey: "x", now: 0), 0, "a lookup that found nothing is not overwritten")
        _ = book.chosen(itemKey: "y", source: "apps", text: "q", now: 1)
        book.learned(prefix: "q", choice: "x")
        XCTAssertGreaterThan(book.boost(text: "q", itemKey: "y", now: 1), Frecency.prefixBoost)
    }

    func testPrefixCacheIsBounded() {
        var book = FrecencyBook()
        for index in 0..<(Frecency.prefixCap + 10) {
            book.learned(prefix: "p\(index)", choice: nil)
        }
        XCTAssertFalse(book.knows(prefix: "p0"), "misses are evicted, then the cache is cleared")
        XCTAssertTrue(book.knows(prefix: "p\(Frecency.prefixCap + 9)"))
        for index in 0..<Frecency.prefixCap {
            book.learned(prefix: "k\(index)", choice: "item\(index)")
        }
        book.learned(prefix: "extra", choice: "z")
        XCTAssertTrue(book.knows(prefix: "extra"))
    }

    func testClearForgetsEverything() {
        var book = FrecencyBook()
        _ = book.chosen(itemKey: "a", source: "apps", text: "x", now: 1)
        book.clear()
        XCTAssertNil(book.score(of: "a"))
        XCTAssertFalse(book.knows(prefix: "x"))
    }
}
