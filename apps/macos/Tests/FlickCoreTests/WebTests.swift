import XCTest

@testable import FlickCore

// The web cases live here, not in `vectors/web.txt`: Rust's own tests are the reference and the shared vector
// files are generated or asserted by a Rust writer that this step does not add.
final class WebTests: XCTestCase {
    private let standard = WebShortcuts.standard

    private func url(_ items: [Item]) -> String { items.first?.payload.string("url") ?? "" }

    private func feature(_ opener: Opener = FakeOpener()) throws -> WebFeature {
        let feature = WebFeature(opener: opener)
        try feature.start(makeCtx())
        return feature
    }

    private func table(_ rows: [[String: String]]) -> TomlTable {
        let list = rows.map { row in TomlValue.table(TomlTable(row.mapValues { .string($0) })) }
        return TomlTable(["shortcuts": .array(list)])
    }

    func testSixDefaultsInOrder() {
        XCTAssertEqual(standard.list.map(\.keyword), ["g", "yt", "gh", "amz", "maps", "wiki"])
        XCTAssertEqual(standard.list.first?.title, "Google")
    }

    func testFallbackItemEncodesAndSkipsBlank() throws {
        let web = try feature()
        let item = try XCTUnwrap(web.fallbackItem(" a b&c "))
        XCTAssertEqual(item.id, "web:fallback")
        XCTAssertEqual(item.source, "web")
        XCTAssertEqual(item.actions, [.primary])
        XCTAssertEqual(url([item]), "https://www.google.com/search?q=a%20b%26c")
        XCTAssertNil(web.fallbackItem("   "))
    }

    func testFuzzyKeywordOfFourOrMoreCharacters() {
        XCTAssertEqual(standard.rows(for: "mpas cats").first?.id, "web:maps")
        XCTAssertTrue(standard.rows(for: "gg cats").isEmpty)
    }

    func testEncodesReservedAndUnicode() throws {
        let items = standard.rows(for: "g a b&c=d/é")
        XCTAssertEqual(url(items), "https://www.google.com/search?q=a%20b%26c%3Dd%2F%C3%A9")
        XCTAssertEqual(items.first?.title, "Search Google for “a b&c=d/é”")
        XCTAssertEqual(items.first?.subtitle, "www.google.com")
    }

    func testUnknownKeywordAndWrongMode() throws {
        XCTAssertTrue(standard.rows(for: "zz hello").isEmpty)
        let web = try feature()
        let wrong = Input(raw: "yt lofi", text: "yt lofi", mode: .find, seq: 1)
        XCTAssertTrue(web.query(wrong).isEmpty)
        XCTAssertEqual(web.query(commandInput("yt lofi")).count, 1)
    }

    func testBareKeywordIsAHintWithoutActions() {
        let items = standard.rows(for: "yt ")
        XCTAssertEqual(items.count, 1)
        XCTAssertTrue(items[0].actions.isEmpty)
    }

    func testCustomShortcutFromOptions() throws {
        let row = ["keyword": "DD", "title": "Duck", "url": "https://duckduckgo.com/?q={q}"]
        let custom = try WebShortcuts.load(table([row]))
        XCTAssertEqual(url(custom.rows(for: "dd rust")), "https://duckduckgo.com/?q=rust")
        XCTAssertTrue(custom.rows(for: "g rust").isEmpty)
    }

    func testUppercaseSchemeIsStoredLowercase() throws {
        let custom = try WebShortcuts.load(table([["keyword": "d", "url": "HTTPS://Duck.com/?Q={q}"]]))
        XCTAssertEqual(url(custom.rows(for: "d x")), "https://Duck.com/?Q=x")
        XCTAssertEqual(custom.list.first?.title, "d")
    }

    func testInvalidOptionsAreRejected() {
        let bad: [[[String: String]]] = [
            [["keyword": "", "url": "https://x/{q}"]],
            [["keyword": "a b", "url": "https://x/{q}"]],
            [["keyword": "a", "url": "ftp://x/{q}"]],
            [["keyword": "a", "url": "https://x/"]],
            [["keyword": "a", "url": "https://x/{q}"], ["keyword": "A", "url": "https://y/{q}"]],
        ]
        for rows in bad {
            XCTAssertThrowsError(try WebShortcuts.load(table(rows)), "\(rows)")
        }
    }

    func testStartKeepsDefaultsWhenNoShortcutsAreSet() throws {
        let web = try feature()
        XCTAssertEqual(web.query(commandInput("wiki swift")).first?.id, "web:wiki")
    }

    func testExecuteOpensOnlyHttpLinks() async throws {
        let opener = FakeOpener()
        let web = try feature(opener)
        let item = try XCTUnwrap(web.query(commandInput("g cats")).first)
        let outcome = try await web.execute(item, Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(opener.calls, ["url https://www.google.com/search?q=cats"])
        var forged = item
        forged.payload = .object(["url": .string("file:///etc/passwd")])
        do {
            _ = try await web.execute(forged, Action(kind: .primary))
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertEqual(error, .other("item has no URL"))
        }
        XCTAssertEqual(opener.calls.count, 1)
    }

    func testFuzzyPickRules() {
        let words = ["port", "proc"]
        XCTAssertEqual(FuzzyPick.pick("port", words), "port")
        XCTAssertNil(FuzzyPick.pick("prot", words))
        XCTAssertEqual(FuzzyPick.pick("potr", words), "port")
        XCTAssertNil(FuzzyPick.pick("por", words))
    }
}
