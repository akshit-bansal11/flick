import XCTest

@testable import FlickCore

/// Records the snips a row started.
final class FakeSnipStarter: SnipStarter {
    let started = Locked<[SnipFn]>([])

    func start(_ fn: SnipFn) async {
        started.withLock { $0.append(fn) }
    }
}

/// `crates/features/src/snip.rs` tests and the D, L, O, K and P rows of `vectors/snip.txt`, for all seven Snip
/// functions (Copy text, Screenshot, Copy colour, Record, Text to AI, Screenshot to AI, Recording to AI).
final class SnipFeatureTests: XCTestCase {
    /// Every `[features.snip]` key in `vectors/snip.txt` D-row order.
    private static let ported = [
        "text_enabled", "text_hotkey", "shot_enabled", "shot_hotkey", "shot_area", "shot_format", "shot_quality",
        "colour_enabled", "colour_hotkey", "colour_format", "record_enabled", "record_hotkey", "record_area",
        "record_sound", "record_format", "ai_text_enabled", "ai_text_hotkey", "ai_text_prompt",
        "ai_shot_enabled", "ai_shot_hotkey", "ai_shot_prompt", "ai_shot_area",
        "ai_video_enabled", "ai_video_hotkey", "ai_video_prompt", "ai_video_area", "folder", "target_language",
    ]

    /// A key's value as the vectors write it (`-` for empty).
    private func value(_ o: SnipOptions, _ key: String) -> String? {
        let all: [String: String] = [
            "text_enabled": String(o.textEnabled), "text_hotkey": o.textHotkey,
            "shot_enabled": String(o.shotEnabled), "shot_hotkey": o.shotHotkey, "shot_area": o.shotArea.rawValue,
            "shot_format": o.shotFormat, "shot_quality": String(o.shotQuality),
            "colour_enabled": String(o.colourEnabled), "colour_hotkey": o.colourHotkey,
            "colour_format": o.colourFormat, "record_enabled": String(o.recordEnabled),
            "record_hotkey": o.recordHotkey, "record_area": o.recordArea.rawValue,
            "record_sound": o.recordSound.rawValue, "record_format": o.recordFormat,
            "ai_text_enabled": String(o.aiTextEnabled), "ai_text_hotkey": o.aiTextHotkey,
            "ai_text_prompt": o.aiTextPrompt, "ai_shot_enabled": String(o.aiShotEnabled),
            "ai_shot_hotkey": o.aiShotHotkey, "ai_shot_prompt": o.aiShotPrompt,
            "ai_shot_area": o.aiShotArea.rawValue, "ai_video_enabled": String(o.aiVideoEnabled),
            "ai_video_hotkey": o.aiVideoHotkey, "ai_video_prompt": o.aiVideoPrompt,
            "ai_video_area": o.aiVideoArea.rawValue, "folder": o.folder, "target_language": o.targetLanguage,
        ]
        return all[key].map { $0.isEmpty ? "-" : $0 }
    }

    private func table(_ inline: String) throws -> TomlTable {
        try XCTUnwrap(TomlParser.parse("t = \(inline)")["t"]?.table)
    }

    private var schema: SettingsSchema { SnipFeature(starter: FakeSnipStarter()).settingsSchema }

    func testDefaultsAndSchemaFollowTheVectors() throws {
        let rows = try Vectors.rows("snip.txt").filter { $0[0] == "D" && SnipFeatureTests.ported.contains($0[1]) }
        XCTAssertEqual(rows.map { $0[1] }, SnipFeatureTests.ported)
        XCTAssertEqual(schema.fields.map(\.key), SnipFeatureTests.ported)
        for row in rows {
            XCTAssertEqual(value(SnipOptions(), row[1]), row[2], row[1])
            let field = try XCTUnwrap(schema.fields.first { $0.key == row[1] })
            let stated: String
            switch field.defaultValue {
            case .bool(let on): stated = String(on)
            case .number(let n): stated = String(Int(n))
            case .string(let s): stated = s.isEmpty ? "-" : s
            default: stated = "?"
            }
            XCTAssertEqual(stated, row[2], row[1])
        }
    }

    func testSelectsListTheVectorOptions() throws {
        for row in try Vectors.rows("snip.txt") where row[0] == "L" && SnipFeatureTests.ported.contains(row[1]) {
            let field = try XCTUnwrap(schema.fields.first { $0.key == row[1] })
            // Mac offers fragmented MP4 only, never Windows' `wmv`.
            if row[1] == "record_format" {
                XCTAssertEqual(field.kind, .select(options: ["mp4", "mp4-hevc"]))
                continue
            }
            XCTAssertEqual(field.kind, .select(options: row[2].components(separatedBy: ";")), row[1])
        }
    }

    func testReadsEachKeyAsTheVectorsSay() throws {
        for row in try Vectors.rows("snip.txt") where row[0] == "O" && SnipFeatureTests.ported.contains(row[2]) {
            // Unsupported `wmv` loads as the default `mp4` on Mac.
            if row[2] == "record_format", row[3] == "wmv" {
                XCTAssertEqual(value(SnipOptions(try table(row[1])), row[2]), "mp4")
                continue
            }
            XCTAssertEqual(value(SnipOptions(try table(row[1])), row[2]), row[3], row.joined(separator: " | "))
        }
    }

    func testBindsTheHotkeysOfFunctionsThatAreOn() throws {
        let ours = Set(SnipFn.allCases.map(\.rawValue))
        for row in try Vectors.rows("snip.txt") where row[0] == "K" {
            let expected = row[2] == "-" ? [] : row[2].components(separatedBy: ";")
            let bound = SnipOptions(try table(row[1])).hotkeys.map { "\($0.fn.rawValue)=\($0.accelerator)" }
            let kept = expected.filter { ours.contains(String($0.split(separator: "=")[0])) }
            XCTAssertEqual(bound, kept, row[1])
        }
    }

    func testRenderPromptFollowsTheVectors() throws {
        var checked = 0
        for row in try Vectors.rows("snip.txt") where row[0] == "P" {
            guard let fn = SnipFn(rawValue: row[1]) else { continue }
            let prompt = row[2] == "-" ? "" : row[2]
            let got = SnipOptions.renderPrompt(fn, prompt: prompt, language: row[3])
            XCTAssertEqual(got.isEmpty ? "-" : got, row[4], row.joined(separator: " | "))
            checked += 1
        }
        XCTAssertEqual(checked, 11)
    }

    func testAiDefaultsOffAndHotkeysMatchSpec() {
        let options = SnipOptions()
        XCTAssertFalse(options.aiTextEnabled)
        XCTAssertFalse(options.aiShotEnabled)
        XCTAssertFalse(options.aiVideoEnabled)
        XCTAssertEqual(options.aiTextHotkey, "")
        XCTAssertEqual(options.aiShotHotkey, "Alt+Shift+A")
        XCTAssertEqual(options.aiVideoHotkey, "")
        XCTAssertEqual(options.aiShotArea, .rectangle)
        XCTAssertEqual(options.aiVideoArea, .rectangle)
        XCTAssertEqual(options.aiTextPrompt, "")
        XCTAssertEqual(options.aiShotPrompt, "")
        XCTAssertEqual(options.aiVideoPrompt, "")
        XCTAssertEqual(
            options.prompt(.aiText), "Translate the following text into English. Reply with only the translation.")
        XCTAssertEqual(
            options.prompt(.aiShot), "Translate the text in this image into English. Reply with only the translation.")
        XCTAssertEqual(options.prompt(.aiVideo), "Describe this video.")
        let enabled = SnipOptions(TomlTable(["ai_text_enabled": .bool(true), "ai_shot_enabled": .bool(true)]))
        XCTAssertEqual(enabled.hotkeys.map(\.fn), [.text, .shot, .colour, .record, .aiShot])
        XCTAssertEqual(HotkeyRules.display(enabled.aiShotHotkey), "Option+Shift+A")
        let videoOn = SnipOptions(
            TomlTable(["ai_video_enabled": .bool(true), "ai_video_hotkey": .string("Alt+Shift+V")]))
        XCTAssertEqual(videoOn.hotkeys.map(\.fn), [.text, .shot, .colour, .record, .aiVideo])
    }

    func testLongTextValidationCapsAt4000Characters() {
        let ok = String(repeating: "a", count: SchemaCheck.maxLongText)
        let tooLong = String(repeating: "a", count: SchemaCheck.maxLongText + 1)
        XCTAssertNoThrow(try SchemaCheck.validate(schema, TomlTable(["ai_text_prompt": .string(ok)])))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, TomlTable(["ai_text_prompt": .string(tooLong)])))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, TomlTable(["ai_shot_prompt": .integer(3)])))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, TomlTable(["ai_video_prompt": .string(tooLong)])))
        var form = SchemaFormModel(schema: schema, options: TomlTable(["ai_text_prompt": .string(tooLong)]))
        XCTAssertEqual(form.validate(), "Prompt: at most 4000 characters")
        form.setText("ai_text_prompt", ok)
        XCTAssertNil(form.validate())
    }

    func testDefaultsAreOptionShiftLetters() {
        let options = SnipOptions()
        XCTAssertEqual(options.hotkeys.map(\.fn), [.text, .shot, .colour, .record])
        XCTAssertEqual(
            options.hotkeys.map { HotkeyRules.display($0.accelerator) },
            [
                "Option+Shift+T", "Option+Shift+S", "Option+Shift+C", "Option+Shift+R",
            ])
        XCTAssertTrue(SnipFeature(starter: FakeSnipStarter()).defaultEnabled)
        XCTAssertEqual(SnipOptions.languages.count, 48)
    }

    func testOldKeysLoadToDefaults() {
        let old = TomlTable([
            "copy_hotkey": .string("Ctrl+Alt+C"), "translate_hotkey": .string("Ctrl+Alt+T"),
            "ask_hotkey": .string("Ctrl+Alt+A"), "text_only": .bool(true),
        ])
        XCTAssertEqual(SnipOptions(old), SnipOptions())
    }

    func testADisabledFunctionBindsNothing() {
        let options = SnipOptions(TomlTable(["shot_enabled": .bool(false), "colour_hotkey": .string("")]))
        XCTAssertEqual(options.hotkeys.map(\.fn), [.text, .record])
    }

    func testSelectRejectsAFormatItDoesNotKnow() {
        XCTAssertThrowsError(try SchemaCheck.validate(schema, TomlTable(["shot_format": .string("gif")])))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, TomlTable(["shot_quality": .integer(0)])))
        XCTAssertNoThrow(try SchemaCheck.validate(schema, TomlTable(["shot_format": .string("jpg")])))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, TomlTable(["record_format": .string("webm")])))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, TomlTable(["record_format": .string("wmv")])))
        XCTAssertNoThrow(try SchemaCheck.validate(schema, TomlTable(["record_format": .string("mp4")])))
        XCTAssertNoThrow(try SchemaCheck.validate(schema, TomlTable(["record_format": .string("mp4-hevc")])))
    }

    func testRowsFollowEachFunctionsSwitch() {
        let feature = SnipFeature(starter: FakeSnipStarter())
        let ids = feature.query(commandInput("snip")).compactMap { $0.payload.string("fn") }
        XCTAssertEqual(Set(ids), ["text", "shot", "record"])
        XCTAssertEqual(feature.query(commandInput("eyedropper")).map(\.title), ["Copy a colour"])
        XCTAssertEqual(feature.query(commandInput("record")).map(\.title), ["Record the screen"])
        XCTAssertTrue(feature.query(commandInput("translate")).isEmpty)
        XCTAssertTrue(feature.query(commandInput("text to ai")).isEmpty)
        XCTAssertTrue(feature.query(commandInput("screenshot to ai")).isEmpty)
        XCTAssertTrue(feature.query(commandInput("recording to ai")).isEmpty)
        XCTAssertTrue(feature.query(commandInput("")).isEmpty)
        let config = Config()
        var off = config
        off.features["snip"] = TomlTable([
            "shot_enabled": .bool(false), "record_enabled": .bool(false),
            "ai_text_enabled": .bool(true), "ai_shot_enabled": .bool(true), "ai_video_enabled": .bool(true),
        ])
        let ctx = FeatureCtx(config: ConfigBox(off), store: nil, events: NullEvents(), tasks: TaskScope())
        let shot = { feature.query(commandInput("screenshot")).contains { $0.id == "snip:shot" } }
        let record = { feature.query(commandInput("record")).contains { $0.id == "snip:record" } }
        let aiText = { feature.query(commandInput("text to ai")).contains { $0.id == "snip:ai_text" } }
        let aiShot = { feature.query(commandInput("screenshot to ai")).contains { $0.id == "snip:ai_shot" } }
        let aiVideo = { feature.query(commandInput("recording to ai")).contains { $0.id == "snip:ai_video" } }
        XCTAssertNoThrow(try feature.start(ctx))
        XCTAssertFalse(shot())
        XCTAssertFalse(record())
        XCTAssertTrue(aiText())
        XCTAssertTrue(aiShot())
        XCTAssertTrue(aiVideo())
        feature.stop()
        XCTAssertTrue(shot())
        XCTAssertTrue(record())
        XCTAssertFalse(aiText())
        XCTAssertFalse(aiShot())
        XCTAssertFalse(aiVideo())
    }

    func testARowStartsItsFunctionAndHidesTheBar() async throws {
        let starter = FakeSnipStarter()
        let feature = SnipFeature(starter: starter)
        let row = try XCTUnwrap(feature.query(commandInput("eyedropper")).first)
        let outcome = try await feature.execute(row, Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(starter.started.withLock { $0 }, [.colour])
    }

    func testClashNamesTheOtherFunction() {
        let config = Config()
        XCTAssertEqual(
            HotkeyRules.validate("Option+Shift+S", for: "text_hotkey", in: config),
            "This shortcut is used for Snip Screenshot.")
        XCTAssertEqual(
            HotkeyRules.validate("Option+Shift+R", for: "text_hotkey", in: config),
            "This shortcut is used for Snip Record.")
        var off = config
        off.features["snip"] = TomlTable(["shot_enabled": .bool(false)])
        XCTAssertNil(HotkeyRules.validate("Option+Shift+S", for: "text_hotkey", in: off))
    }

    func testQuerySpeed() {
        let feature = SnipFeature(starter: FakeSnipStarter())
        let inputs = ["snip", "screnshot", "eyedropper", "copy text", "color", "xyzzy"].map(commandInput)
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
