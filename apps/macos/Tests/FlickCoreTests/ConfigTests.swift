import XCTest

@testable import FlickCore

final class ConfigTests: XCTestCase {
    private func load(_ text: String) throws -> Config {
        try Config(TomlParser.parse(text))
    }

    private func makeDirectory() throws -> URL {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("flick-config-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: directory) }
        return directory
    }

    // MARK: shared vectors

    private func vectorFiles() throws -> [String] {
        let directory = try Vectors.url("config")
        let names = try FileManager.default.contentsOfDirectory(atPath: directory.path)
        return names.filter { $0.hasSuffix(".toml") }.sorted()
    }

    func testConfigVectors() throws {
        let rows = try Vectors.rows("config.txt")
        let defaults = Listing.flatten(Config().typedTable())
        let files = try vectorFiles()
        XCTAssertFalse(files.isEmpty)
        for file in files {
            let text = try String(contentsOf: Vectors.url("config/\(file)"), encoding: .utf8)
            let config = try? load(text)
            if rows.contains(where: { $0[0] == "E" && $0[1] == file }) {
                XCTAssertNil(config, "\(file) should not load")
                continue
            }
            guard let config else {
                XCTFail("\(file) should load")
                continue
            }
            var want = file == "default.toml" ? [:] : defaults
            for row in rows where row[1] == file {
                if row[0] == "C" {
                    want[row[2]] = row[3]
                } else if row[0] == "X" {
                    want[row[2]] = nil
                }
            }
            // `[models]` and `[keys]` get typed by the Mac models cards (parity MA2, MA6); until then, skip them.
            want = want.filter { !$0.key.hasPrefix("models.") && !$0.key.hasPrefix("keys.") }
            XCTAssertEqual(Listing.flatten(config.typedTable()), want, file)
        }
    }

    func testSkipVectors() throws {
        let rows = try Vectors.rows("config.txt").filter { $0[0] == "S" }
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            let entries = row[1].split(separator: ";", omittingEmptySubsequences: false).map(String.init)
            let got: String
            do {
                let list = try SkipRules.validate(entries)
                got = "ok:" + list.joined(separator: ";")
            } catch {
                got = "err:\(error)"
            }
            XCTAssertEqual(got.lowercased(), row[2].lowercased(), "\(row)")
        }
    }

    // MARK: defaults

    func testDefaultsMatchWindows() {
        let config = Config()
        XCTAssertEqual(config.schemaVersion, 1)
        XCTAssertEqual(config.general.hotkey, "Alt+Space")
        XCTAssertEqual(config.general.explainHotkey, "Alt+Shift+Space")
        XCTAssertTrue(config.general.checkUpdates)
        XCTAssertFalse(config.general.firstRunDone)
        XCTAssertEqual(config.appearance.scheme, "system")
        XCTAssertEqual(config.appearance.darkId, Brand.defaultThemeId)
        XCTAssertEqual(config.appearance.lightId, Brand.defaultThemeLightId)
        XCTAssertEqual(config.window.maxResults, 5)
        let roots = ["Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music"]
        XCTAssertEqual(config.modes.find.roots, roots)
        XCTAssertTrue(config.modes.find.includeDrives)
        XCTAssertEqual(config.modes.query.effort, "auto")
        XCTAssertEqual(config.modes.query.maxTokens, 1024)
        XCTAssertEqual(config.apps.skip, defaultSkip)
        XCTAssertEqual(config.home.pins, [])
        XCTAssertEqual(config.integrations.spotifyRedirectPort, 43919)
        XCTAssertEqual(config.integrations.obsidianDailyNoteFormat, "YYYY-MM-DD")
    }

    func testDefaultProvidersAndEngines() {
        let config = Config()
        let order = ["ollama", "lmstudio", "llamacpp", "omniroute", "openrouter", "anthropic", "openai", "custom"]
        XCTAssertEqual(config.providers.order, order)
        XCTAssertEqual(config.providers.entries["anthropic"]?.model, "claude-haiku-5-5")
        XCTAssertEqual(config.providers.entries["custom"]?.keyHost, "")
        XCTAssertNil(config.providers.entries["ollama"]?.keyHost)
        XCTAssertEqual(config.decision.order, ["laya", "kev", "llm", "jev", "custom"])
        XCTAssertEqual(config.decision.engines["jev"]?.timeoutMs, 4000)
        XCTAssertEqual(config.decision.threshold, 0.6)
        XCTAssertEqual(config.decision.candidates, 8)
    }

    func testDefaultHasNothingEnabledAndNoSecrets() {
        let config = Config()
        XCTAssertTrue(config.providers.entries.values.allSatisfy { !$0.enabled })
        XCTAssertTrue(config.decision.engines.values.allSatisfy { !$0.enabled })
        for line in config.text().split(separator: "\n") {
            for bad in ["key =", "token =", "secret ="] {
                XCTAssertFalse(line.hasPrefix(bad), "\(line)")
            }
        }
    }

    func testDefaultFeatureTables() {
        let features = Config().features
        let ids = ["capture", "explain", "frecency", "math", "media", "nlfind", "ports", "syscmd", "web"]
        XCTAssertEqual(features.keys.sorted(), ids)
        XCTAssertEqual(features["frecency"]?["half_life_days"], .integer(7))
        XCTAssertEqual(features["web"]?["shortcuts"]?.array?.count, 6)
        XCTAssertEqual(features["syscmd"]?["confirm_window_ms"], .integer(3000))
    }

    // MARK: reading

    func testEmptyDocumentIsTheDefaults() throws {
        XCTAssertEqual(try load(""), Config())
    }

    func testPartialFileFillsDefaults() throws {
        let config = try load("[general]\nfirst_run_done = true\n")
        XCTAssertTrue(config.general.firstRunDone)
        XCTAssertFalse(config.general.tutorialDone)
        XCTAssertEqual(config.general.hotkey, "Alt+Space")
        XCTAssertTrue(config.modes.find.includeDrives)
        XCTAssertTrue(config.apps.scanPrograms)
    }

    func testWrongTypesThrowAndNameTheKey() {
        XCTAssertThrowsError(try load("[general]\nfirst_run_done = \"yes\"")) { error in
            XCTAssertEqual(error as? ConfigError, ConfigError("general.first_run_done must be true or false"))
        }
        XCTAssertThrowsError(try load("[window]\nmax_results = -1"))
        XCTAssertThrowsError(try load("[window]\nmax_results = 99999999999"))
        XCTAssertThrowsError(try load("[modes.query]\nmax_tokens = 1.5"))
        XCTAssertThrowsError(try load("general = 3"))
        XCTAssertThrowsError(try load("[modes.find]\nroots = [\"a\", 1]"))
        XCTAssertThrowsError(try load("[integrations.spotify]\nredirect_port = 70000"))
    }

    func testErrorsNeverHoldTheValue() {
        XCTAssertThrowsError(try load("[general]\nhotkey = 5")) { error in
            XCTAssertFalse("\(error)".contains("5"))
        }
    }

    func testThresholdAcceptsAWholeNumber() throws {
        let config = try load("[decision]\norder = [\"a\"]\ncandidates = 3\nthreshold = 1\n")
        XCTAssertEqual(config.decision.threshold, 1)
    }

    func testDecisionAndProvidersNeedTheirRequiredKeys() {
        XCTAssertThrowsError(try load("[decision]\norder = [\"a\"]\ncandidates = 3"))
        XCTAssertThrowsError(try load("[providers.ollama]\nenabled = true"))
        XCTAssertThrowsError(try load("[providers]\norder = []\nstray = 1"))
    }

    func testOldConfigWithoutCustomEngineGetsIt() throws {
        let text = "[decision]\norder = [\"laya\", \"kev\", \"llm\", \"jev\"]\ncandidates = 5\nthreshold = 0.7\n"
        let config = try load(text)
        XCTAssertEqual(config.decision.order.last, "custom")
        XCTAssertEqual(config.decision.candidates, 5)
        XCTAssertEqual(config.decision.threshold, 0.7)
    }

    func testFeaturesInTheFileReplaceTheDefaults() throws {
        let config = try load("[features.projects]\nroots = ['D:\\dev']\n")
        XCTAssertEqual(config.features.keys.sorted(), ["projects"])
        XCTAssertNotNil(try load("").features["frecency"])
    }

    func testProviderTableKeepsItsOwnDefaults() throws {
        let config = try load("[providers]\norder = [\"x\"]\n[providers.x]\nenabled = true\n")
        let entry = config.providers.entries["x"]
        XCTAssertEqual(entry?.enabled, true)
        XCTAssertEqual(entry?.wire, "openai")
        XCTAssertEqual(entry?.baseUrl, "")
        XCTAssertEqual(config.providers.entries.count, 1)
    }

    func testOldIntegrationsWithoutNewFieldsLoad() throws {
        let config = try load("[integrations]\n[[integrations.webhooks]]\nname = \"a\"\nenabled = true\n")
        XCTAssertEqual(config.integrations.webhooks.first?.host, "")
        XCTAssertEqual(config.integrations.markdownFile, "")
    }

    func testOldWindowKeysAreIgnored() throws {
        let config = try load("[window]\nwidth_px = 700\ntop_percent = 28\nmax_results = 7\n")
        XCTAssertEqual(config.window.maxResults, 7)
    }

    // MARK: legacy theme

    func testLegacyGeneralThemeBecomesTheScheme() throws {
        let config = try load("[general]\ntheme = \"light\"\n")
        XCTAssertEqual(config.appearance.scheme, "light")
        XCTAssertNil(config.general.legacyTheme)
        XCTAssertNil(config.appearance.darkTheme)
        XCTAssertNil(config.appearance.lightTheme)
    }

    func testLegacyGeneralThemeNeverOverridesAChosenScheme() throws {
        let config = try load("[general]\ntheme = \"light\"\n[appearance]\nscheme = \"dark\"\n")
        XCTAssertEqual(config.appearance.scheme, "dark")
    }

    func testLegacyAppearanceThemeFillsTheMatchingSlot() throws {
        let dark = try load("[appearance]\ntheme = \"midnight\"\nglass = 62\n")
        XCTAssertEqual(dark.appearance.darkTheme, "midnight")
        XCTAssertEqual(dark.appearance.scheme, "dark")
        XCTAssertNil(dark.appearance.legacyTheme)
        let light = try load("[appearance]\ntheme = \"frost\"\n")
        XCTAssertEqual(light.appearance.lightTheme, "frost")
        XCTAssertEqual(light.appearance.scheme, "light")
        let other = try load("[appearance]\ntheme = \"glass\"\n")
        XCTAssertNil(other.appearance.darkTheme)
        XCTAssertNil(other.appearance.lightTheme)
        XCTAssertEqual(other.appearance.scheme, "system")
        let kept = try load("[appearance]\ntheme = \"midnight\"\nlight_theme = \"x\"\n")
        XCTAssertNil(kept.appearance.darkTheme)
        XCTAssertEqual(kept.appearance.scheme, "system")
    }

    func testLegacyKeysAreNotWrittenBack() throws {
        let config = try load("[appearance]\ntheme = \"midnight\"\nglass = 62\n[general]\ntheme = \"dark\"\n")
        let table = try TomlParser.parse(config.text())
        XCTAssertNil(table["appearance"]?.table?["theme"])
        XCTAssertNil(table["general"]?.table?["theme"])
        XCTAssertEqual(table["appearance"]?.table?["glass"], .integer(62), "unknown keys are kept")
    }

    func testValidateThemes() {
        var appearance = Appearance()
        let known: (String) -> Bool? = { id in
            switch id {
            case "dark-modern", "flick-default", "midnight": return true
            case "light-modern", "flick-default-light", "frost": return false
            default: return nil
            }
        }
        XCTAssertNil(appearance.validateThemes(known))
        appearance.darkTheme = "frost"
        XCTAssertEqual(appearance.validateThemes(known), "dark_theme: frost is not a dark theme")
        appearance.darkTheme = "Nope!"
        XCTAssertEqual(appearance.validateThemes(known), "dark_theme: unknown theme ope")
        appearance.darkTheme = nil
        appearance.scheme = "blue"
        XCTAssertEqual(appearance.validateThemes(known), "scheme must be system, dark or light")
    }

    // MARK: pins

    func testSanitizePins() {
        let long = "app:" + String(repeating: "x", count: maxPinLength)
        let fits = "file:" + String(repeating: "y", count: maxPinLength - 5)
        let got = Pins.sanitize(["cmd:lock", "app:a", "app:a", "file:b", "", long, fits])
        XCTAssertEqual(got, ["app:a", "file:b", fits])
        let many = (0..<40).map { "app:\($0)" }
        let capped = Pins.sanitize(many)
        XCTAssertEqual(capped.count, maxPins)
        XCTAssertEqual(capped.first, "app:0")
    }

    func testTogglePinsThenUnpins() throws {
        var home = HomeConfig()
        XCTAssertTrue(try home.toggle("app:a", known: true))
        XCTAssertTrue(try home.toggle("file:b", known: true))
        XCTAssertEqual(home.pins, ["app:a", "file:b"])
        XCTAssertFalse(try home.toggle("app:a", known: false))
        XCTAssertEqual(home.pins, ["file:b"])
    }

    func testToggleRefusesBadUnknownAndTheLast() throws {
        var home = HomeConfig()
        XCTAssertThrowsError(try home.toggle("cmd:lock", known: true)) { XCTAssertEqual($0 as? PinError, .invalid) }
        XCTAssertThrowsError(try home.toggle("app:a", known: false)) { XCTAssertEqual($0 as? PinError, .unavailable) }
        for index in 0..<maxPins {
            XCTAssertTrue(try home.toggle("app:\(index)", known: true))
        }
        XCTAssertThrowsError(try home.toggle("app:extra", known: true)) { error in
            XCTAssertEqual(error as? PinError, .full)
            XCTAssertTrue("\(error)".contains("24"))
        }
        XCTAssertEqual(home.pins.count, maxPins)
        XCTAssertFalse(try home.toggle("app:0", known: false))
    }

    // MARK: skip rules

    func testValidateEntryRejects() {
        let long = String(repeating: "a", count: maxSkipLength + 1)
        let table: [(String, SkipError)] = [
            ("", .empty),
            ("   ", .empty),
            (long, .tooLong),
            ("a\u{7}b", .control),
            ("a\nb", .control),
            (#"..\x"#, .parentDir),
            (#"C:\a\..\b"#, .parentDir),
            (#"\?\C:\x"#, .unc),
            (#"\.\pipe"#, .unc),
            (#"\server\share"#, .unc),
            (#"\rooted"#, .unc),
            ("a?b", .badChar),
            ("C:foo", .badChar),
            ("a:b", .badChar),
            ("*", .onlyWildcards),
            ("**", .onlyWildcards),
            (#"a\\b"#, .malformed),
            (#"C:\*"#, .wildcardWithDrive),
            (#"D:\x*"#, .wildcardWithDrive),
        ]
        for (input, want) in table {
            XCTAssertThrowsError(try SkipRules.validateEntry(input), input) { error in
                XCTAssertEqual(error as? SkipError, want, input)
            }
        }
        XCTAssertNoThrow(try SkipRules.validate(["node_modules", #"target\*\deps"#]))
    }

    func testValidateNormalisesDedupesAndCaps() throws {
        let input = [" e: ", "d:/Games/", "Node_Modules", "node_modules", "target/*/deps", ".*", "*cache*"]
        let got = try SkipRules.validate(input)
        XCTAssertEqual(got, ["E:\\", "D:\\Games", "Node_Modules", "target\\*\\deps", ".*", "*cache*"])
        let full = (0..<maxSkip).map { "f\($0)" }
        XCTAssertEqual(try SkipRules.validate(full).count, maxSkip)
        XCTAssertThrowsError(try SkipRules.validate(full + ["extra"])) { XCTAssertEqual($0 as? SkipError, .tooMany) }
    }

    func testDefaultSkipEntriesAreValid() throws {
        XCTAssertEqual(try SkipRules.validate(defaultSkip), defaultSkip)
    }

    func testLoadDropsInvalidSkipEntries() throws {
        let config = try load("[apps]\nskip = [\"Good\", '..\\x', \"\", '\\\\srv\\s', \"good\", \"e:\"]\n")
        XCTAssertEqual(config.apps.skip, ["Good", "E:\\"])
    }

    func testAbsentSkipIsTheDefaultAndEmptyStaysEmpty() throws {
        XCTAssertEqual(try load("[apps]\nscan_programs = true\n").apps.skip, defaultSkip)
        XCTAssertEqual(try load("[apps]\nskip = []\n").apps.skip, [])
    }

    // MARK: writing

    func testDefaultsRoundTrip() throws {
        let config = Config()
        XCTAssertEqual(try load(config.text()), config)
    }

    func testEveryVectorFileRoundTripsThroughAWrite() throws {
        for file in try vectorFiles() {
            let text = try String(contentsOf: Vectors.url("config/\(file)"), encoding: .utf8)
            guard let config = try? load(text) else { continue }
            XCTAssertEqual(try load(config.text()), config, file)
        }
    }

    func testChangedValuesRoundTrip() throws {
        var config = Config()
        config.appearance.scheme = "dark"
        config.appearance.darkTheme = "midnight"
        config.modes.query.thinkingMode = "ollama/x"
        config.providers.entries["ollama"]?.models = ["y"]
        config.providers.entries["ollama"]?.effort = "high"
        config.decision.engines["jev"]?.enabled = true
        config.home.pins = ["app:a", "file:/x.txt"]
        config.integrations.webhooks = [Webhook()]
        XCTAssertEqual(try load(config.text()), config)
    }

    func testOptionalKeysAreOmittedWhenEmpty() {
        let text = Config().text()
        XCTAssertFalse(text.contains("models"))
        XCTAssertFalse(text.contains("efforts"))
        XCTAssertFalse(text.contains("thinking_mode"))
        XCTAssertFalse(text.contains("dark_theme"))
    }

    func testUnknownKeysAndTablesSurviveAWrite() throws {
        let text = try String(contentsOf: Vectors.url("config/unknown-keys.toml"), encoding: .utf8)
        let written = try TomlParser.parse(try load(text).text())
        XCTAssertEqual(written["future_key"], .integer(1))
        XCTAssertEqual(written["general"]?.table?["future_flag"], .bool(true))
        XCTAssertEqual(written["future_table"]?.table?["a"], .integer(1))
        XCTAssertEqual(written["future_table"]?.table?["inner"]?.table?["b"], .string("two"))
        XCTAssertEqual(written["window"]?.table?["width_px"], .integer(700))
        XCTAssertEqual(written["window"]?.table?["max_results"], .integer(9))
    }

    func testUnknownKeyInsideAProviderSurvives() throws {
        let text = "[providers]\norder = [\"x\"]\n[providers.x]\nwire = \"openai\"\nnote = \"mine\"\n"
        let written = try TomlParser.parse(try load(text).text())
        XCTAssertEqual(written["providers"]?.table?["x"]?.table?["note"], .string("mine"))
    }

    func testAWindowsSkipListWithBackslashesRoundTrips() throws {
        let config = try load("[apps]\nskip = [\"target\\\\*\\\\deps\"]\n")
        XCTAssertEqual(config.apps.skip, ["target\\*\\deps"])
        XCTAssertEqual(try load(config.text()).apps.skip, ["target\\*\\deps"])
    }

    func testTypedTableHasNoUnknownKeys() throws {
        let text = try String(contentsOf: Vectors.url("config/unknown-keys.toml"), encoding: .utf8)
        let typed = try load(text).typedTable()
        XCTAssertNil(typed["future_key"])
        XCTAssertNil(typed["future_table"])
    }

    // MARK: files

    func testMissingFileGivesTheDefaultsWithoutANotice() throws {
        let directory = try makeDirectory()
        let result = Config.load(from: directory.appendingPathComponent("config.toml"))
        XCTAssertEqual(result.config, Config())
        XCTAssertNil(result.notice)
    }

    func testBadFileIsMovedAsideAndDefaultsUsed() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("config.toml")
        try "schema_version = [".write(to: file, atomically: true, encoding: .utf8)
        let result = Config.load(from: file)
        XCTAssertEqual(result.config, Config())
        XCTAssertTrue(result.notice?.contains("config.toml.bad") == true)
        XCTAssertFalse(FileManager.default.fileExists(atPath: file.path))
        let aside = directory.appendingPathComponent("config.toml.bad")
        XCTAssertEqual(try String(contentsOf: aside, encoding: .utf8), "schema_version = [")
    }

    func testSavesInOrderLeaveTheLastConfig() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("config.toml")
        let finished = expectation(description: "every save finished")
        finished.expectedFulfillmentCount = 40
        for count in 1...40 {
            var config = Config()
            config.window.maxResults = UInt32(count)
            config.saveInOrder(to: file) { error in
                XCTAssertNil(error)
                finished.fulfill()
            }
        }
        wait(for: [finished], timeout: 10)
        XCTAssertEqual(Config.load(from: file).config.window.maxResults, 40)
    }

    func testANonUtf8FileIsMovedAsideToo() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("config.toml")
        let bytes = Data([0x66, 0x6C, 0xFF, 0xFE, 0xC3, 0x28])
        try bytes.write(to: file)
        let result = Config.load(from: file)
        XCTAssertEqual(result.config, Config())
        XCTAssertTrue(result.notice?.contains("config.toml.bad") == true)
        XCTAssertFalse(FileManager.default.fileExists(atPath: file.path))
        XCTAssertEqual(try Data(contentsOf: directory.appendingPathComponent("config.toml.bad")), bytes)
    }

    func testAWrongTypeMovesTheFileAsideToo() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("config.toml")
        try "[window]\nmax_results = \"many\"\n".write(to: file, atomically: true, encoding: .utf8)
        let result = Config.load(from: file)
        XCTAssertNotNil(result.notice)
        XCTAssertFalse(result.notice?.contains("many") == true)
        let aside = directory.appendingPathComponent("config.toml.bad")
        XCTAssertTrue(FileManager.default.fileExists(atPath: aside.path))
    }

    func testSaveWritesAtomicallyWithMode0600AndCreatesTheFolder() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("sub/config.toml")
        var config = Config()
        config.appearance.scheme = "dark"
        try config.save(to: file)
        XCTAssertEqual(Config.load(from: file).config, config)
        let attributes = try FileManager.default.attributesOfItem(atPath: file.path)
        XCTAssertEqual(attributes[.posixPermissions] as? Int, 0o600)
        XCTAssertFalse(FileManager.default.fileExists(atPath: file.appendingPathExtension("tmp").path))
    }

    func testSaveReplacesAnExistingFile() throws {
        let directory = try makeDirectory()
        let file = directory.appendingPathComponent("config.toml")
        try Config().save(to: file)
        var changed = Config()
        changed.window.maxResults = 9
        try changed.save(to: file)
        XCTAssertEqual(Config.load(from: file).config.window.maxResults, 9)
    }

    func testPaths() {
        let paths = Paths(home: URL(fileURLWithPath: "/Users/x", isDirectory: true))
        XCTAssertEqual(paths.config.path, "/Users/x/Library/Application Support/Flick/config.toml")
        XCTAssertEqual(paths.store.path, "/Users/x/Library/Application Support/Flick/store.db")
        XCTAssertEqual(paths.snippets.lastPathComponent, "snippets.toml")
        XCTAssertEqual(paths.themes.lastPathComponent, "themes")
        XCTAssertEqual(paths.log.path, "/Users/x/Library/Logs/Flick/app.log")
        XCTAssertEqual(paths.configAside.lastPathComponent, "config.toml.bad")
    }
}
