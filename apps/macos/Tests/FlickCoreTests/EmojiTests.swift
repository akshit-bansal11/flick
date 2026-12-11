import CryptoKit
import XCTest

@testable import FlickCore

/// The fixture of `crates/features/src/emoji/mod.rs`: two bad lines (an invalid scalar, too few columns).
private let emojiFixture = """
    1F600\tgrinning face\tcheerful grin happy smile\tsmileys & emotion\t\t
    1F604\tgrinning face with smiling eyes\tgrin happy smile\tsmileys & emotion\t\t
    1F642\tslightly smiling face\tsmile\tsmileys & emotion\t\t
    1F468-200D-1F4BB\tman technologist\tcoder developer\tpeople & body\t\t
    110000\tbad\tinvalid scalar\tsymbols\t\t
    short\tline
    """

private let symbolsFixture = """
    00A9\tcopyright sign\tcopy\tlatin-1 supplement\tAlt+0169
    2310\treversed not sign\t\tmisc technical\tAlt+169
    2192\trightwards arrow\tarrow right\tarrows\t
    """

final class EmojiTests: XCTestCase {
    private func emojiInput(_ text: String) -> Input {
        Input(raw: ":" + text, text: text, mode: .emoji, seq: 1)
    }

    private func loaded() throws -> EmojiFeature {
        let feature = EmojiFeature(sources: { [emojiFixture, symbolsFixture] })
        try feature.start(makeCtx())
        return feature
    }

    func testParsesTheFixtureAndCountsSkippedLines() {
        let index = EmojiIndex.parse([emojiFixture, symbolsFixture])
        XCTAssertEqual(index.rows.count, 7)
        XCTAssertEqual(index.skipped, 2)
        XCTAssertEqual(index.groupLabel(index.rows[0]), "Smileys & emotion")
    }

    func testRanksExactThenPrefixThenKeyword() throws {
        let feature = try loaded()
        let names = feature.query(emojiInput("grinning face")).map(\.title)
        XCTAssertEqual(names[0], "\u{1F600} grinning face")
        XCTAssertEqual(names[1], "\u{1F604} grinning face with smiling eyes")
        let grin = feature.query(emojiInput("grin"))
        XCTAssertEqual(grin.count, 2)
        XCTAssertEqual(grin[0].title, "\u{1F600} grinning face")
        XCTAssertEqual(feature.query(emojiInput("happy")).count, 2)
        XCTAssertEqual(feature.query(emojiInput("smile")).count, 3)
        XCTAssertEqual(feature.query(emojiInput("ARROW right")).first?.id, "emoji:2192")
    }

    func testAltCodesAreHiddenOnTheMac() throws {
        let feature = try loaded()
        XCTAssertTrue(feature.query(emojiInput("0169")).isEmpty)
        XCTAssertTrue(feature.query(emojiInput("alt 169")).isEmpty)
        let copyright = try XCTUnwrap(feature.query(emojiInput("copyright")).first)
        XCTAssertEqual(copyright.subtitle, "Latin-1 supplement")
    }

    func testZwjSequenceStaysWhole() throws {
        let feature = try loaded()
        let row = try XCTUnwrap(feature.query(emojiInput("technologist")).first)
        XCTAssertEqual(row.payload.string("value"), "\u{1F468}\u{200D}\u{1F4BB}")
        XCTAssertEqual(row.id, "emoji:1F468-200D-1F4BB")
        XCTAssertEqual(row.kind, .symbol)
        XCTAssertEqual(row.actions, [.primary, .copyResult])
    }

    func testEmptyQueryShowsSmileysThenRecentsFirst() throws {
        let feature = try loaded()
        XCTAssertEqual(feature.query(emojiInput("")).count, 3)
        let pick = try XCTUnwrap(feature.query(emojiInput("smile")).last)
        feature.onChosen(emojiInput("smile"), pick)
        XCTAssertEqual(feature.query(emojiInput("")).first?.id, pick.id)
        XCTAssertEqual(feature.query(emojiInput("")).count, 3)
    }

    func testUnknownInputHasNoRows() throws {
        let feature = try loaded()
        XCTAssertTrue(feature.query(emojiInput("qqqzzz")).isEmpty)
        XCTAssertTrue(feature.query(emojiInput("alt x")).isEmpty)
    }

    func testStopFreesTheIndex() throws {
        let feature = try loaded()
        XCTAssertFalse(feature.query(emojiInput("arrow")).isEmpty)
        feature.stop()
        XCTAssertFalse(feature.isLoaded)
        XCTAssertTrue(feature.query(emojiInput("arrow")).isEmpty)
        XCTAssertTrue(feature.query(emojiInput("")).isEmpty)
    }

    func testEnterPastesAndCopyResultCopies() async throws {
        let feature = try loaded()
        let row = try XCTUnwrap(feature.query(emojiInput("copyright")).first)
        let pasted = try await feature.execute(row, Action(kind: .primary))
        XCTAssertEqual(pasted, .paste(text: "\u{A9}", caretBack: 0))
        let copied = try await feature.execute(row, Action(kind: .copyResult))
        XCTAssertEqual(copied, .copied)
    }

    func testBundledDataParsesWithoutSkips() throws {
        let index = EmojiIndex.parse(try EmojiFeature.bundled())
        XCTAssertEqual(index.skipped, 0)
        XCTAssertGreaterThan(index.rows.count, 3000)
    }

    func testBundledDataMatchesItsRecordedHashes() throws {
        let rows = try Vectors.rows("data-hashes.txt").filter { $0[0] == "F" && $0[2].hasPrefix("emoji/") }
        XCTAssertEqual(rows.count, EmojiData.files.count)
        for row in rows {
            let name = row[2].replacingOccurrences(of: "emoji/", with: "").replacingOccurrences(of: ".tsv", with: "")
            let digest = SHA256.hash(data: try EmojiData.data(name)).map { String(format: "%02x", $0) }.joined()
            XCTAssertEqual(digest, row[3], row[2])
        }
    }

    func testEmojiQuerySpeed() throws {
        let feature = EmojiFeature()
        try feature.start(makeCtx())
        let inputs = ["smile", "arrow"].map(emojiInput)
        var times: [Double] = []
        for round in 0..<1000 {
            times.append(milliseconds { _ = feature.query(inputs[round % inputs.count]) })
        }
        // The 0.5 ms budget is asserted by the release step in macos.yml; a debug build is several times slower.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: emoji query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}
