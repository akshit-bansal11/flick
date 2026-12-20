import XCTest

@testable import FlickCore

final class ModeTests: XCTestCase {
    func testSharedVectors() throws {
        let rows = try Vectors.rows("modes.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            let listed = row[2].split(separator: ",").compactMap { Mode(rawValue: String($0)) }
            let among = row[2] == "*" ? Mode.allCases : listed
            XCTAssertEqual(Mode.of(row[1], among: among)?.rawValue ?? "-", row[3], "\(row)")
        }
    }

    func testPrefixesAreUniqueAndOrdered() {
        XCTAssertEqual(Mode.allCases.map(\.prefix), ["/", ">", "=", "?", "?=", "@", ";", "<", ":"])
        XCTAssertEqual(Set(Mode.allCases.map(\.prefix)).count, Mode.allCases.count)
    }

    func testPlainPlaceholderNamesTheModesThatHaveAWord() {
        XCTAssertEqual(
            Mode.plainPlaceholder,
            "Search, or type / files \u{00B7} > commands \u{00B7} = math \u{00B7} ? ask \u{00B7} @ windows")
    }

    func testEveryModeHasLabelAndPlaceholder() {
        for mode in Mode.allCases {
            XCTAssertFalse(mode.label.isEmpty)
            XCTAssertFalse(mode.placeholder.isEmpty)
        }
    }
}

final class LiveSourcesTests: XCTestCase {
    func testAskNeedsAnEnabledProviderAndTheModeOn() {
        var config = Config()
        let running = ["math", "translate"]
        XCTAssertEqual(Mode.liveSources(config, running: running), ["math"])
        config.providers.entries["ollama"]?.enabled = true
        XCTAssertEqual(Mode.liveSources(config, running: running), ["math", "translate", "ask"])
        config.modes.query.enabled = false
        XCTAssertEqual(Mode.liveSources(config, running: running), ["math", "translate"])
        XCTAssertEqual(Mode.liveSources(Config(), running: []), [])
    }

    func testThePlainPlaceholderListsOnlyTheOfferedPrefixes() {
        let offered = Mode.available(["apps", "math"])
        XCTAssertEqual(Mode.plainPlaceholder(among: offered), "Search, or type / files \u{00B7} = math")
        XCTAssertEqual(Mode.plainPlaceholder(among: []), "Search")
    }
}
