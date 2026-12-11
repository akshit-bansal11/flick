import XCTest

@testable import FlickCore

final class MatcherTests: XCTestCase {
    // MARK: shared vectors

    func testRankVectors() throws {
        let rows = try Vectors.rows("rank.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            let text = row.joined(separator: " | ")
            switch row[0] {
            case "K": checkKeyword(row, text)
            case "E": XCTAssertEqual(KeywordMatch.oneEdit(row[1], row[2]), row[3] == "true", text)
            case "N": XCTAssertTrue(matched(row[1], [row[2]]).isEmpty, text)
            case "B": checkBetter(row, text)
            case "W": checkWinner(row, text)
            case "T": checkSet(row, text)
            case "R": checkRank(row, text)
            default: XCTFail("unknown row kind in \(text)")
            }
        }
    }

    private func matched(_ query: String, _ names: [String]) -> [Int] {
        FuzzyMatcher().topK(query, MatchIndex(names), k: names.count).map(\.index)
    }

    private func checkKeyword(_ row: [String], _ text: String) {
        let got = KeywordMatch.score(row[1], row[2])
        if row[3] == "-" {
            XCTAssertNil(got, text)
        } else {
            XCTAssertEqual(Double(got ?? -1), Double(row[3]) ?? -2, accuracy: 1e-6, text)
        }
    }

    private func checkBetter(_ row: [String], _ text: String) {
        let hits = FuzzyMatcher().topK(row[1], MatchIndex([row[2], row[3]]), k: 2)
        XCTAssertEqual(hits.count, 2, text)
        if hits.count == 2 {
            XCTAssertEqual(hits[0].index, 0, text)
            XCTAssertGreaterThan(hits[0].score, hits[1].score, text)
        }
    }

    private func checkWinner(_ row: [String], _ text: String) {
        let names = row[2].components(separatedBy: ";")
        let hits = matched(row[1], names)
        XCTAssertEqual(hits.first.map { names[$0] }, row[3], text)
    }

    private func checkSet(_ row: [String], _ text: String) {
        let names = row[2].components(separatedBy: ";")
        let got = matched(row[1], names).map { names[$0] }.sorted()
        XCTAssertEqual(got, row[3].components(separatedBy: ";").sorted(), text)
    }

    private struct Boosts: RankHook {
        let table: [String: Float]

        func boost(query: String, itemId: String) -> Float {
            table[itemId] ?? 0
        }
    }

    private func checkRank(_ row: [String], _ text: String) {
        var items = row[1].components(separatedBy: ";").map { spec -> Item in
            let parts = spec.components(separatedBy: ":")
            return Item(id: parts[0], kind: .app, title: parts[1], score: Float(parts[2]) ?? 0, source: "apps")
        }
        var table: [String: Float] = [:]
        if row[2] != "-" {
            for pair in row[2].components(separatedBy: ";") {
                let parts = pair.components(separatedBy: "=")
                table[parts[0]] = Float(parts[1]) ?? 0
            }
        }
        rank(&items, query: "q", hooks: [Boosts(table: table)])
        XCTAssertEqual(items.map(\.id).joined(separator: ","), row[3], text)
    }

    // MARK: matcher

    func testEmptyQueryMatchesNothing() {
        XCTAssertTrue(FuzzyMatcher().topK("", MatchIndex(["Code"]), k: 5).isEmpty)
        XCTAssertTrue(FuzzyMatcher().topK("   ", MatchIndex(["Code"]), k: 5).isEmpty)
        XCTAssertTrue(FuzzyMatcher().topK("code", MatchIndex(["Code"]), k: 0).isEmpty)
    }

    func testTopKIsSortedAndCapped() {
        let names = ["Terminal", "Code", "Codec Tool", "Notepad", "Visual Studio Code"]
        let hits = FuzzyMatcher().topK("code", MatchIndex(names), k: 2)
        XCTAssertEqual(hits.count, 2)
        XCTAssertGreaterThanOrEqual(hits[0].score, hits[1].score)
        XCTAssertFalse(hits.contains { $0.index == 0 || $0.index == 3 })
        XCTAssertEqual(hits[0].index, 1, "exact full-name match wins")
    }

    func testTiesKeepTheLowerIndexFirst() {
        let hits = FuzzyMatcher().topK("a", MatchIndex(["a", "a", "a"]), k: 2)
        XCTAssertEqual(hits.map(\.index), [0, 1])
    }

    func testPerfectScoreBoundsEveryHit() {
        let names = ["inlay-2.0.0", "windows media player legacy", "visual studio code", "code", "spotify"]
        let index = MatchIndex(names)
        let matcher = FuzzyMatcher()
        XCTAssertEqual(matcher.perfectScore(""), 0)
        for query in ["inlay", "code", "spot", "media"] {
            let perfect = matcher.perfectScore(query)
            XCTAssertGreaterThan(perfect, 0, query)
            for hit in matcher.topK(query, index, k: 5) {
                XCTAssertLessThanOrEqual(hit.score, perfect, query)
            }
        }
    }

    func testSmartCaseAndDiacritics() {
        XCTAssertEqual(matched("cafe", ["Café"]), [0])
        XCTAssertEqual(matched("café", ["Cafe"]), [])
        XCTAssertEqual(matched("code", ["CODE"]), [0])
        XCTAssertEqual(matched("Code", ["code"]), [])
    }

    func testAtomSyntax() {
        XCTAssertEqual(matched("^vis", ["Code", "Visual Studio Code"]), [1])
        XCTAssertEqual(matched("code$", ["Codec", "Visual Studio Code"]), [1])
        XCTAssertEqual(matched("^code$", ["Codec", "code", "Code Code"]), [1])
        XCTAssertEqual(matched("'ode", ["Code", "Cdoe"]), [0])
        XCTAssertEqual(matched("note !pad", ["Notepad", "Notes"]), [1])
        XCTAssertEqual(matched("vs code", ["Visual Studio Code", "Code"]), [0])
        XCTAssertEqual(matched("a\\ b", ["a b", "ab"]), [0])
    }

    func testTheBoundaryAndCamelBonusesOrderHits() {
        XCTAssertEqual(matched("ss", ["Sunset Sky", "Passes"]).first, 0)
        XCTAssertEqual(matched("fb", ["FooBar", "Fabric"]).first, 0)
        // nucleo's scores, worked by hand from score.rs and fuzzy_optimal.rs (match 16, gap 3 then 1, first char x2,
        // prefix bonus (16 - column) / 2 from column 0). "Sunset Sky": S at 0 after the start (bonus 10) is
        // 16 + 20 + 8 = 44, the gap to S at 7 leaves 44 - 3 - 5 = 36, and S after a space (10) adds 26: 62.
        // "Passes": s at 2 (prefix bonus (13 - 1) / 2 = 6) is 22, s at 3 side by side adds 16 + 4: 42.
        // "FooBar": F 44, gap of two 40, camelCase B (5) adds 21: 61. "Fabric": F 44, gap of one 41, b adds 16: 57.
        let sky = FuzzyMatcher().topK("ss", MatchIndex(["Sunset Sky", "Passes"]), k: 2)
        XCTAssertEqual(sky, [Scored(index: 0, score: 62), Scored(index: 1, score: 42)])
        let bar = FuzzyMatcher().topK("fb", MatchIndex(["FooBar", "Fabric"]), k: 2)
        XCTAssertEqual(bar, [Scored(index: 0, score: 61), Scored(index: 1, score: 57)])
    }

    func testAMatchNearTheStartBeatsALaterOne() {
        let hits = FuzzyMatcher().topK("code", MatchIndex(["Visual Studio Code", "Codec Tool"]), k: 2)
        XCTAssertEqual(hits.first?.index, 1)
    }

    func testLongHaystackAndUnicodeDoNotCrash() {
        let long = String(repeating: "ab", count: 2000)
        XCTAssertEqual(matched("ba", [long]), [0])
        XCTAssertEqual(matched("日本", ["日本語 メモ"]), [0])
        XCTAssertEqual(matched("zzzz", [long]), [])
    }

    // MARK: keyword and edit

    func testBlankQueryHasNoKeywordScore() {
        XCTAssertNil(KeywordMatch.score("  ", "lock"))
    }

    // MARK: rank

    func testRankNormalisesByTheBestScore() {
        var items = [
            Item(id: "a", kind: .app, title: "Alpha", score: 50, source: "apps"),
            Item(id: "b", kind: .app, title: "Beta", score: 100, source: "apps"),
        ]
        rank(&items, query: "", hooks: [])
        XCTAssertEqual(items.map(\.id), ["b", "a"])
        XCTAssertEqual(items[0].score, 1, accuracy: 1e-6)
        XCTAssertEqual(items[1].score, 0.5, accuracy: 1e-6)
    }

    func testAllZeroScoresDoNotDivideByZero() {
        var items = [Item(id: "a", kind: .app, title: "A", score: 0, source: "apps")]
        rank(&items, query: "", hooks: [])
        XCTAssertEqual(items[0].score, 0)
    }

    // MARK: speed

    func testMatchSpeedOver2000Names() {
        let names = (0..<2000).map { "Application \($0) Studio \($0 % 37) Pro" }
        let index = MatchIndex(names)
        let matcher = FuzzyMatcher()
        var times: [Double] = []
        for round in 0..<40 {
            let start = DispatchTime.now().uptimeNanoseconds
            _ = matcher.topK(round.isMultiple(of: 2) ? "appstu" : "pro 12", index, k: 8)
            times.append(Double(DispatchTime.now().uptimeNanoseconds - start) / 1_000_000)
        }
        let p95 = times.sorted()[Int(Double(times.count) * 0.95) - 1]
        // The 2 ms budget is for an optimised build: CI runs this test on its own with `swift test -c release`
        // (macos.yml). An unoptimised debug build keeps every bounds and overflow check and inlines nothing, which
        // makes this loop tens of times slower, so the debug run only guards against a gross regression.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 50.0 : 2.0
        print("bench: matcher p95 \(p95) ms over 2000 names (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}
