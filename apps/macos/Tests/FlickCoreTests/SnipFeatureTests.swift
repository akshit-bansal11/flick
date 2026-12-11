import XCTest

@testable import FlickCore

/// Records the snips a row started.
final class FakeSnipStarter: SnipStarter {
    let started = Locked<[SnipMode]>([])

    func start(_ mode: SnipMode) async {
        started.withLock { $0.append(mode) }
    }
}

/// `crates/features/src/snip.rs` tests, ported.
final class SnipFeatureTests: XCTestCase {
    func testDefaultsMatchWindows() {
        let options = SnipOptions()
        XCTAssertEqual(options.hotkeys.map { $0.accelerator }, ["Ctrl+Alt+C", "Ctrl+Alt+T", "Ctrl+Alt+A", ""])
        XCTAssertEqual(options.hotkeys.map { $0.mode }, [.copy, .translate, .ask, .colour])
        XCTAssertEqual(options.targetLanguage, "English")
        XCTAssertFalse(options.textOnly)
        XCTAssertTrue(SnipFeature(starter: FakeSnipStarter()).defaultEnabled)
        XCTAssertEqual(SnipOptions.languages.count, 48)
    }

    func testSchemaDefaultsAndOptionsAgree() throws {
        let schema = SnipFeature(starter: FakeSnipStarter()).settingsSchema
        let field = { (key: String) in schema.fields.first { $0.key == key } }
        XCTAssertEqual(field("copy_hotkey")?.defaultValue, .string("Ctrl+Alt+C"))
        XCTAssertEqual(field("target_language")?.defaultValue, .string("English"))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, TomlTable(["target_language": .string("Klingon")])))
        let options = SnipOptions(TomlTable(["ask_hotkey": .string(""), "text_only": .bool(true)]))
        XCTAssertEqual(options.hotkeys[2].accelerator, "")
        XCTAssertTrue(options.textOnly)
    }

    func testRowsCarryTheirModes() {
        let feature = SnipFeature(starter: FakeSnipStarter())
        let modes = feature.query(commandInput("snip")).compactMap { $0.payload.string("mode") }
        XCTAssertTrue(modes.contains("copy"))
        XCTAssertTrue(modes.contains("image"))
        let colour = feature.query(commandInput("eyedropper"))
        XCTAssertEqual(colour.map(\.title), ["Pick a colour"])
        XCTAssertTrue(feature.query(commandInput("color")).contains { $0.title == "Pick a colour" })
        XCTAssertTrue(feature.query(commandInput("translate")).contains { $0.title == "Translate the screen" })
        XCTAssertTrue(feature.query(commandInput("")).isEmpty)
    }

    func testARowStartsItsSnipAndHidesTheBar() async throws {
        let starter = FakeSnipStarter()
        let feature = SnipFeature(starter: starter)
        let row = try XCTUnwrap(feature.query(commandInput("eyedropper")).first)
        let outcome = try await feature.execute(row, Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(starter.started.withLock { $0 }, [.colour])
    }

    func testModesCycleInTabOrder() {
        XCTAssertEqual(SnipMode.copy.cycled(back: false), .translate)
        XCTAssertEqual(SnipMode.image.cycled(back: false), .copy)
        XCTAssertEqual(SnipMode.copy.cycled(back: true), .image)
    }

    func testQuerySpeed() {
        let feature = SnipFeature(starter: FakeSnipStarter())
        let inputs = ["snip", "translte", "eyedropper", "copy text", "color", "xyzzy"].map(commandInput)
        var times: [Double] = []
        for round in 0..<1000 {
            times.append(milliseconds { _ = feature.query(inputs[round % inputs.count]) })
        }
        // The 0.5 ms budget is asserted by the release step in macos.yml; a debug build is several times slower.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: snip query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}
