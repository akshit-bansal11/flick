import XCTest

@testable import FlickCore

/// Clipboard text that counts its reads.
private final class FakeClipboard: ClipboardText, @unchecked Sendable {
    let text: String?
    private let count = Locked(0)

    var reads: Int { count.withLock { $0 } }

    init(_ text: String?) {
        self.text = text
    }

    func read() -> String? {
        count.withLock { $0 += 1 }
        return text
    }
}

final class SnippetsTests: XCTestCase {
    /// 2026-12-05 09:07:03 UTC, the instant of the `E` rows read in UTC.
    private let vectorNow = Date(timeIntervalSince1970: 1_796_461_623)
    private let utc = TimeZone(identifier: "UTC") ?? .current

    private func snippetInput(_ text: String) -> Input {
        Input(raw: ";" + text, text: text, mode: .snippets, seq: 1)
    }

    private func temporaryFile() throws -> URL {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: folder) }
        return folder.appendingPathComponent("sub").appendingPathComponent("snippets.toml")
    }

    private func feature(_ file: URL, clipboard: ClipboardText = FakeClipboard(nil)) throws -> SnippetsFeature {
        let feature = SnippetsFeature(
            file: file, clipboard: clipboard, clock: PinnedUnixClock(ms: 1_796_461_623_000), timeZone: utc)
        try feature.start(makeCtx())
        return feature
    }

    private func write(_ list: [Snippet], to file: URL) throws {
        try AtomicFile.write(Data(SnippetFile.serialize(list).utf8), to: file)
    }

    /// Moves the file's date a minute ahead, so `prepare` sees a change within the same second.
    private func touchLater(_ file: URL) throws {
        let later = Date().addingTimeInterval(60)
        try FileManager.default.setAttributes([.modificationDate: later], ofItemAtPath: file.path)
    }

    // MARK: vectors

    func testExpansionVectors() throws {
        let rows = try Vectors.rows("snippets.txt").filter { $0[0] == "E" }
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            let clipboard = row[2] == "-" ? nil : row[2]
            let expanded = SnippetExpand.expand(row[1], now: vectorNow, zone: utc, clipboard: clipboard)
            XCTAssertEqual(expanded.text, row[3], row[1])
            XCTAssertEqual(expanded.tail.utf16.count, Int(row[4]), row[1])
            XCTAssertEqual(expanded.caretBack, Int(row[5]), row[1])
        }
    }

    func testParseVectors() throws {
        let rows = try Vectors.rows("snippets.txt")
        for row in rows where row[0] == "P" {
            let parsed = try SnippetFile.parse(row[1])
            let names = row[2].isEmpty ? [] : row[2].components(separatedBy: ";")
            XCTAssertEqual(parsed.list.map(\.name), names, row[1])
            XCTAssertEqual(parsed.skipped, Int(row[3]), row[1])
        }
        for row in rows where row[0] == "X" {
            XCTAssertThrowsError(try SnippetFile.parse(row[1]), row[1])
        }
    }

    // MARK: file

    func testRoundTripsMultilineQuotesAndKeywords() throws {
        let list = [
            Snippet(name: "A \"quoted\" name", text: "line 1\nline 2\n\t{cursor}", keywords: ["x", "y"]),
            Snippet(name: "Plain", text: "\u{1F600} caf\u{E9}"),
        ]
        let back = try SnippetFile.parse(SnippetFile.serialize(list))
        XCTAssertEqual(back.list, list)
        XCTAssertEqual(back.skipped, 0)
    }

    func testFirstStartWritesTheExamplesOnce() throws {
        let file = try temporaryFile()
        XCTAssertEqual(try SnippetFile.loadOrCreate(file), SnippetFile.examples)
        try write([Snippet(name: "Mine", text: "m")], to: file)
        XCTAssertEqual(try SnippetFile.loadOrCreate(file).map(\.name), ["Mine"])
        XCTAssertFalse(FileManager.default.fileExists(atPath: file.appendingPathExtension("tmp").path))
    }

    func testABrokenFileKeepsThePreviousList() async throws {
        let file = try temporaryFile()
        let snippets = try feature(file)
        XCTAssertEqual(snippets.query(snippetInput("")).count, 2)
        try AtomicFile.write(Data("[[snippet\nname =".utf8), to: file)
        // A newer date, so prepare sees the change.
        try touchLater(file)
        await snippets.prepare(snippetInput(""))
        XCTAssertEqual(snippets.query(snippetInput("")).count, 2)
    }

    func testPrepareReadsAnEditedFile() async throws {
        let file = try temporaryFile()
        let snippets = try feature(file)
        try write([Snippet(name: "Address", text: "1 Main St")], to: file)
        try touchLater(file)
        await snippets.prepare(snippetInput(""))
        XCTAssertEqual(snippets.query(snippetInput("")).map(\.title), ["Address"])
    }

    // MARK: feature

    func testQueryListsAllWhenEmptyAndRanksByNameAndKeywords() throws {
        let file = try temporaryFile()
        let list = [
            Snippet(name: "Email sign-off", text: "Best regards,\n{cursor}", keywords: ["signature"]),
            Snippet(name: "Home address", text: "1 Main St"),
            Snippet(name: "Signature", text: "Me"),
        ]
        try write(list, to: file)
        let snippets = try feature(file)
        let all = snippets.query(snippetInput(""))
        XCTAssertEqual(all.map(\.id), ["snip:0", "snip:1", "snip:2"])
        XCTAssertEqual(all[0].subtitle, "Best regards,")
        XCTAssertEqual(all[0].kind, .snippet)
        let signature = snippets.query(snippetInput("signature"))
        XCTAssertEqual(signature.map(\.id), ["snip:0", "snip:2"])
        XCTAssertTrue(snippets.query(snippetInput("zzzz")).isEmpty)
    }

    func testEnterPastesTheExpansionAndReadsTheClipboardOnlyWhenAsked() async throws {
        let file = try temporaryFile()
        let list = [Snippet(name: "Quote", text: "> {clipboard}{cursor}!"), Snippet(name: "Date", text: "{date}")]
        try write(list, to: file)
        let clipboard = FakeClipboard("hi")
        let snippets = try feature(file, clipboard: clipboard)
        let rows = snippets.query(snippetInput(""))
        let date = try await snippets.execute(rows[1], Action(kind: .primary))
        XCTAssertEqual(date, .paste(text: "2026-12-05", caretBack: 0))
        XCTAssertEqual(clipboard.reads, 0)
        let quote = try await snippets.execute(rows[0], Action(kind: .primary))
        XCTAssertEqual(quote, .paste(text: "> hi!", caretBack: 1))
        XCTAssertEqual(clipboard.reads, 1)
    }

    func testStopDropsTheList() throws {
        let snippets = try feature(try temporaryFile())
        XCTAssertFalse(snippets.query(snippetInput("")).isEmpty)
        snippets.stop()
        XCTAssertTrue(snippets.query(snippetInput("")).isEmpty)
    }

    func testSnippetsQuerySpeed() throws {
        let file = try temporaryFile()
        let list = (0..<100).map {
            Snippet(name: "Snippet number \($0)", text: "Text \($0)", keywords: ["word\($0)", "reply"])
        }
        try write(list, to: file)
        let snippets = try feature(file)
        let inputs = ["reply", "number 42", "zzz"].map(snippetInput)
        var times: [Double] = []
        for round in 0..<1000 {
            times.append(milliseconds { _ = snippets.query(inputs[round % inputs.count]) })
        }
        // The 0.5 ms budget is asserted by the release step in macos.yml; a debug build is several times slower.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: snippets query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}
