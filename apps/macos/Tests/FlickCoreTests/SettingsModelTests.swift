import XCTest

@testable import FlickCore

final class SettingsModelTests: XCTestCase {
    private func vault() -> (SecretStore, FakeSecretBackend) {
        let backend = FakeSecretBackend()
        return (SecretStore(backend: backend, meta: FakeSecretMeta(), redactor: Redactor()), backend)
    }

    private func view(_ id: String, schema: SettingsSchema = SettingsSchema()) -> FeatureView {
        FeatureView(
            id: id, title: id, versionTag: "v0", summary: "", enabled: true, status: .running, error: nil,
            schema: schema, options: TomlTable())
    }

    // MARK: pages

    func testSectionsResolveAsOnWindows() {
        XCTAssertEqual(SettingsPage.resolve("ai-providers", current: .general), .providers)
        XCTAssertEqual(SettingsPage.resolve("#features", current: .general), .prefixes)
        XCTAssertEqual(SettingsPage.resolve("integrations", current: .general), .integrations)
        XCTAssertEqual(SettingsPage.resolve("nope", current: .snip), .snip)
        XCTAssertEqual(SettingsPage.resolve(nil, current: .about), .about)
    }

    func testPageStepWraps() {
        XCTAssertEqual(SettingsPage.general.step(-1), .about)
        XCTAssertEqual(SettingsPage.about.step(1), .general)
        XCTAssertEqual(SettingsPage.snip.step(1), .providers)
    }

    func testPrefixLayoutGroupsFeaturesAndCollectsTheRest() {
        let views = ["apps", "files", "snip", "syscmd", "math", "explain", "mystery"].map { view($0) }
        let layout = PrefixGroups.layout(views)
        XCTAssertEqual(layout.map { $0.group.id }, ["find", "commands", "calc", "query", "other"])
        XCTAssertEqual(layout.first?.features.map { $0.id }, ["apps"])
        XCTAssertEqual(layout.last?.features.map { $0.id }, ["mystery"])
        XCTAssertFalse(layout.flatMap { $0.features }.contains { $0.id == "snip" || $0.id == "files" })
    }

    // MARK: schema form

    private let everyKind = SettingsSchema(fields: [
        Field(key: "on", label: "On", kind: .bool, defaultValue: .bool(true)),
        Field(key: "n", label: "Days", kind: .number(min: 1, max: 30, step: 1), defaultValue: .number(7)),
        Field(key: "t", label: "Name", kind: .text(placeholder: "x"), defaultValue: .string("a")),
        Field(key: "s", label: "Pick", kind: .select(options: ["x", "y"]), defaultValue: .string("x")),
        Field(key: "l", label: "Item", kind: .stringList, defaultValue: .array([.string("one")])),
        Field(
            key: "k", label: "Rows",
            kind: .keyedList(columns: [Column(key: "keyword", label: "Keyword"), Column(key: "url", label: "URL")]),
            defaultValue: .array([.object(["keyword": .string("g"), "url": .string("https://g/{q}")])]),
            restart: true),
        Field(key: "p", label: "Folder", kind: .path, defaultValue: .string("")),
        Field(key: "key", label: "Key", kind: .secret(nameTemplate: "provider.x@{host}")),
    ])

    func testFormStartsFromDefaultsForEveryKindAndLeavesSecretsOut() throws {
        let form = SchemaFormModel(schema: everyKind, options: TomlTable())
        XCTAssertTrue(form.bool("on"))
        XCTAssertEqual(form.draft["n"], .integer(7))
        XCTAssertEqual(form.text("n"), "7")
        XCTAssertEqual(form.text("t"), "a")
        XCTAssertEqual(form.text("s"), "x")
        XCTAssertEqual(form.list("l"), ["one"])
        XCTAssertEqual(form.rows("k"), [["keyword": "g", "url": "https://g/{q}"]])
        XCTAssertEqual(form.text("p"), "")
        XCTAssertNil(form.draft["key"])
        XCTAssertTrue(try XCTUnwrap(form.fields.last).isSecret)
        XCTAssertNoThrow(try SchemaCheck.validate(everyKind.withoutSecrets, form.draft))
    }

    func testFormPrefersStoredOptions() {
        var stored = TomlTable()
        stored["t"] = .string("mine")
        XCTAssertEqual(SchemaFormModel(schema: everyKind, options: stored).text("t"), "mine")
    }

    func testFormEditsEachKind() {
        var form = SchemaFormModel(schema: everyKind, options: TomlTable())
        form.setBool("on", false)
        form.setText("s", "y")
        form.setNumber("n", "12")
        XCTAssertTrue(form.addItem("l", " two "))
        XCTAssertFalse(form.addItem("l", "two"))
        XCTAssertFalse(form.addItem("l", "  "))
        form.removeItem("l", at: 0)
        form.addRow("k")
        form.editRow("k", at: 1, column: "keyword", "yt")
        form.moveRow("k", from: 1, to: 0)
        XCTAssertFalse(form.bool("on"))
        XCTAssertEqual(form.text("s"), "y")
        XCTAssertEqual(form.draft["n"], .integer(12))
        XCTAssertEqual(form.list("l"), ["two"])
        XCTAssertEqual(form.rows("k").map { $0["keyword"] }, ["yt", "g"])
        form.removeRow("k", at: 0)
        XCTAssertEqual(form.rows("k").count, 1)
        XCTAssertNil(form.validate())
    }

    func testFormNumberChecksUseWindowsWording() {
        var form = SchemaFormModel(schema: everyKind, options: TomlTable())
        form.setNumber("n", "abc")
        XCTAssertEqual(form.validate(), "Days: enter a number")
        form.setNumber("n", "40")
        XCTAssertEqual(form.validate(), "Days: must be between 1 and 30")
    }

    // MARK: hotkeys

    func testHotkeyNeedsAModifierAndAvoidsReservedShortcuts() {
        let config = Config()
        XCTAssertEqual(HotkeyRules.validate("Space", for: "hotkey", in: config), HotkeyRules.noModifier)
        XCTAssertEqual(HotkeyRules.validate("Cmd+Space", for: "hotkey", in: config), HotkeyRules.reserved)
        XCTAssertEqual(HotkeyRules.validate("Ctrl+Alt+Home", for: "hotkey", in: config), HotkeyRules.unknownKey)
        XCTAssertNil(HotkeyRules.validate("Ctrl+Alt+K", for: "hotkey", in: config))
    }

    func testHotkeyClashNamesTheOtherBinding() {
        let config = Config()
        XCTAssertEqual(
            HotkeyRules.validate("Option+Shift+Space", for: "hotkey", in: config),
            "This shortcut is used for Explain this.")
        XCTAssertEqual(
            HotkeyRules.validate("Option+Shift+T", for: "explain_hotkey", in: config),
            "This shortcut is used for Snip Copy text.")
        XCTAssertNil(HotkeyRules.validate("Alt+Space", for: "hotkey", in: config), "its own binding is no clash")
    }

    func testHotkeySetStoresAndOnlySnipKeysClear() throws {
        var config = Config()
        try HotkeyRules.set("Ctrl+Alt+K", for: "hotkey", in: &config)
        XCTAssertEqual(config.general.hotkey, "Ctrl+Alt+K")
        try HotkeyRules.set("", for: "text_hotkey", in: &config)
        XCTAssertEqual(config.features["snip"]?["text_hotkey"], .string(""))
        XCTAssertThrowsError(try HotkeyRules.set("", for: "hotkey", in: &config))
    }

    func testRecordedComboAndMacDisplay() {
        let space = HotkeyRules.combo(keyCode: 49, control: false, option: true, shift: false, command: false)
        XCTAssertEqual(space, "Alt+Space")
        let esc = HotkeyRules.combo(keyCode: 53, control: true, option: false, shift: false, command: true)
        XCTAssertEqual(esc, "Ctrl+Super+Esc")
        XCTAssertNil(HotkeyRules.combo(keyCode: 200, control: true, option: false, shift: false, command: false))
        XCTAssertEqual(HotkeyRules.display("Alt+Shift+Space"), "Option+Shift+Space")
        XCTAssertEqual(HotkeyRules.display("Ctrl+Super+K"), "Control+Cmd+K")
    }

    // MARK: providers

    func testHostChangeDeletesTheProviderKeyAndRebinds() throws {
        let (store, backend) = vault()
        var config = Config()
        let name = try XCTUnwrap(SecretName.provider("openai", host: "api.openai.com"))
        XCTAssertEqual(store.save(name, SecretString("sk-test-0123456789abcdef")), .saved)
        let rows = ProviderSettings.rows(config, vault: store)
        XCTAssertEqual(rows.first { $0.id == "openai" }?.key?.last4, "cdef")
        let again = try ProviderSettings.apply(
            ProviderPatch(baseUrl: "https://proxy.example.com/v1"), to: "openai", in: &config, vault: store)
        XCTAssertTrue(again)
        XCTAssertTrue(backend.items.withLock { $0.isEmpty })
        XCTAssertEqual(config.providers.entries["openai"]?.keyHost, "proxy.example.com")
    }

    func testSameHostKeepsTheKeyAndBadValuesAreRefused() throws {
        let (store, backend) = vault()
        var config = Config()
        let name = try XCTUnwrap(SecretName.provider("openai", host: "api.openai.com"))
        _ = store.save(name, SecretString("sk-test-0123456789abcdef"))
        let patch = ProviderPatch(baseUrl: "https://api.openai.com/v2", model: " gpt ", models: ["a", " ", "b"])
        XCTAssertFalse(try ProviderSettings.apply(patch, to: "openai", in: &config, vault: store))
        XCTAssertFalse(backend.items.withLock { $0.isEmpty })
        XCTAssertEqual(config.providers.entries["openai"]?.model, "gpt")
        XCTAssertEqual(config.providers.entries["openai"]?.models, ["a", "b"])
        for url in ["http://api.example.com", "not a url", "ftp://x.example.com"] {
            XCTAssertThrowsError(
                try ProviderSettings.apply(ProviderPatch(baseUrl: url), to: "openai", in: &config, vault: store))
        }
        XCTAssertNoThrow(
            try ProviderSettings.apply(
                ProviderPatch(baseUrl: "http://127.0.0.1:9000/v1"), to: "ollama", in: &config, vault: store))
        XCTAssertThrowsError(
            try ProviderSettings.apply(ProviderPatch(effort: "max"), to: "openai", in: &config, vault: store))
        XCTAssertThrowsError(try ProviderSettings.apply(ProviderPatch(), to: "nope", in: &config, vault: store))
    }

    func testMoveStaysInsideTheGroup() {
        var config = Config()
        ProviderSettings.move("lmstudio", by: -1, in: &config)
        XCTAssertEqual(Array(config.providers.order.prefix(2)), ["lmstudio", "ollama"])
        ProviderSettings.move("lmstudio", by: -1, in: &config)
        XCTAssertEqual(config.providers.order.first, "lmstudio", "the top of its group stays put")
        ProviderSettings.move("llamacpp", by: 1, in: &config)
        XCTAssertEqual(config.providers.order[2], "llamacpp", "the bottom of its group stays put")
    }

    // MARK: keys

    func testAddKeyGateNeedsTheBoxAndAKey() {
        XCTAssertFalse(KeyDialog.canSave(value: "sk-1", acknowledged: false, busy: false))
        XCTAssertFalse(KeyDialog.canSave(value: "  ", acknowledged: true, busy: false))
        XCTAssertFalse(KeyDialog.canSave(value: "sk-1", acknowledged: true, busy: true))
        XCTAssertTrue(KeyDialog.canSave(value: "sk-1", acknowledged: true, busy: false))
        XCTAssertTrue(KeyDialog.warning(host: "api.openai.com").contains("stored in the Keychain"))
        XCTAssertFalse(KeyDialog.warning(host: "x").contains("Credential Manager"))
    }

    func testSecretSaveChecksAcknowledgementAndHost() throws {
        let (store, backend) = vault()
        var config = Config()
        let bound = try XCTUnwrap(SecretName.provider("anthropic", host: "api.anthropic.com"))
        let wrong = try XCTUnwrap(SecretName.provider("anthropic", host: "evil.example.com"))
        XCTAssertThrowsError(
            try SecretSettings.save(SecretString("k1"), as: bound, acknowledged: false, config: config, vault: store))
        XCTAssertThrowsError(
            try SecretSettings.save(SecretString("k1"), as: wrong, acknowledged: true, config: config, vault: store))
        XCTAssertTrue(backend.items.withLock { $0.isEmpty })
        try SecretSettings.save(SecretString("k1"), as: bound, acknowledged: true, config: config, vault: store)
        SecretSettings.bind(bound, in: &config)
        XCTAssertEqual(config.providers.entries["anthropic"]?.keyHost, "api.anthropic.com")
        try SecretSettings.delete(bound, vault: store)
        XCTAssertThrowsError(try SecretSettings.delete(bound, vault: store))
    }

    func testMaskedLineNeverHoldsTheKey() {
        let info = SecretInfo(
            name: "provider.openai@api.openai.com", present: true, last4: "cdef", host: "api.openai.com",
            addedAt: 0, lastUsed: 1_000)
        let line = KeyDialog.masked(info, now: 1_000 + 7_200)
        let dots = String(repeating: "\u{2022}", count: 4)
        XCTAssertEqual(line, "\(dots) cdef \u{00B7} api.openai.com \u{00B7} last used 2 h ago")
        XCTAssertEqual(KeyDialog.relative(nil, now: 5), "never")
    }

    // MARK: engines and integrations

    func testEngineRulesMatchWindows() throws {
        let (store, _) = vault()
        var config = Config()
        func apply(_ patch: EnginePatch, _ id: String) throws -> [SecretName] {
            try EngineSettings.apply(patch, to: id, in: &config, vault: store)
        }
        XCTAssertThrowsError(try apply(EnginePatch(enabled: true), "jev"))
        XCTAssertThrowsError(try apply(EnginePatch(enabled: true), "custom"))
        XCTAssertThrowsError(try apply(EnginePatch(candidates: 9), "laya"))
        XCTAssertThrowsError(try apply(EnginePatch(baseUrl: "x"), "llm"))
        let doomed = try apply(EnginePatch(baseUrl: "https://other.example.com"), "jev")
        XCTAssertEqual(doomed.map(\.full), ["engine.jev@api.typesafe.ai"])
        let ids = EngineSettings.rows(config, vault: store).map(\.id)
        XCTAssertEqual(ids, ["laya", "kev", "llm", "jev", "custom"])
        XCTAssertThrowsError(try EngineSettings.limits(candidates: "x", threshold: "0.5"))
    }

    func testEngineRowsShowOnlyWhatTheSwitchCannotSay() {
        let (store, _) = vault()
        let rows = EngineSettings.rows(Config(), vault: store)
        XCTAssertEqual(rows.map(\.status), [nil, nil, nil, "No key", nil])
        XCTAssertTrue(rows.allSatisfy { $0.summary != nil })
    }

    func testWebhooksAndCaptureFields() throws {
        var config = Config()
        func add(_ name: String, _ host: String) throws {
            try IntegrationSettings.addWebhook(name: name, host: host, in: &config)
        }
        XCTAssertThrowsError(try add("Bad Name", "h.example.com"))
        XCTAssertThrowsError(try add("ok", "https://h.example.com"))
        try add("ok", "hooks.example.com")
        XCTAssertThrowsError(try add("ok", "hooks.example.com"))
        let url = try XCTUnwrap(SecretName.parse("integration.webhook.ok@hooks.example.com"))
        XCTAssertEqual(SecretSettings.boundHost(config, url), "hooks.example.com")
        try IntegrationSettings.setWebhook("ok", enabled: true, in: &config)
        let removed = try IntegrationSettings.removeWebhook("ok", in: &config)
        XCTAssertEqual(removed?.full, "integration.webhook.ok@hooks.example.com")
        func set(_ field: IntegrationField, _ value: String) throws {
            try IntegrationSettings.set(field, value, in: &config) { $0 == "/vault" || $0 == "/notes" }
        }
        try set(.obsidianVault, "/vault")
        XCTAssertThrowsError(try set(.obsidianVault, "/none"))
        XCTAssertThrowsError(try set(.obsidianDailyFolder, "../x"))
        XCTAssertThrowsError(try set(.obsidianDailyFormat, "a/b"))
        try set(.markdownFile, "/notes/inbox.md")
        XCTAssertThrowsError(try set(.markdownFile, "/none/inbox.md"))
        XCTAssertThrowsError(try set(.notionDatabase, "1234"))
        XCTAssertEqual(config.integrations.obsidianVault, "/vault")
        XCTAssertEqual(config.integrations.markdownFile, "/notes/inbox.md")
    }

    // MARK: general and about

    func testRootsAppearanceAndRollback() throws {
        var config = Config()
        XCTAssertTrue(GeneralSettings.addRoot(" /Projects ", to: &config))
        XCTAssertFalse(GeneralSettings.addRoot("/Projects", to: &config))
        GeneralSettings.removeRoot("/Projects", from: &config)
        XCTAssertEqual(config.modes.find.extraRoots, [])
        let registry = try ThemeRegistry.builtin()
        XCTAssertThrowsError(
            try GeneralSettings.setAppearance(darkTheme: Brand.defaultThemeLightId, in: &config, registry: registry))
        try GeneralSettings.setAppearance(scheme: "light", in: &config, registry: registry)
        XCTAssertEqual(config.appearance.scheme, "light")
        let box = ConfigBox(config)
        XCTAssertThrowsError(
            try box.tryUpdate { config in
                config.general.hotkey = "Ctrl+K"
                throw SettingsError("refused")
            })
        XCTAssertEqual(box.current.general.hotkey, "Alt+Space", "a refused edit leaves nothing behind")
    }

    func testAboutLinksAreWebOnly() {
        XCTAssertEqual(AboutInfo.links.map(\.label), ["Source code", "Docs", "Changelog", "Theme credits"])
        XCTAssertEqual(AboutInfo.links[1].url, Brand.siteUrl + "/docs")
        XCTAssertTrue(AboutInfo.links.allSatisfy { AboutInfo.isOpenable($0.url) })
        for bad in ["file:///etc/passwd", "javascript:alert(1)", "mailto:" + Brand.supportEmail, "https://"] {
            XCTAssertFalse(AboutInfo.isOpenable(bad), bad)
        }
    }

    // MARK: Snip page

    func testSnipSectionsComeFromTheSchemaInOrder() {
        let schema = SnipFeature(starter: FakeSnipStarter()).settingsSchema
        XCTAssertEqual(SnipGroups.all.map(\.fn), SnipFn.allCases)
        for group in SnipGroups.all {
            XCTAssertEqual(Array(group.keys.prefix(2)), [group.fn.enabledKey, group.fn.hotkeyKey])
            XCTAssertTrue(group.keys.allSatisfy { key in schema.fields.contains { $0.key == key } }, group.title)
        }
        let shot = SnipGroups.fields(SnipGroups.all[1], schema, formats: [.png, .jpg])
        XCTAssertEqual(shot.map(\.key), ["shot_area", "shot_format", "shot_quality"])
        XCTAssertEqual(shot[1].kind, .select(options: ["png", "jpg"]))
        let record = SnipGroups.fields(SnipGroups.all[3], schema, formats: [], recordFormats: [.mp4])
        XCTAssertEqual(record.map(\.key), ["record_area", "record_sound", "record_format"])
        XCTAssertEqual(record[2].kind, .select(options: ["mp4"]))
        XCTAssertEqual(SnipGroups.fields(SnipGroups.all[0], schema, formats: []), [])
        let aiText = SnipGroups.fields(SnipGroups.all[4], schema, formats: [])
        XCTAssertEqual(aiText.map(\.key), ["ai_text_prompt"])
        XCTAssertEqual(aiText[0].kind, .longText(placeholder: SnipOptions.defaultTextPrompt))
        let aiShot = SnipGroups.fields(SnipGroups.all[5], schema, formats: [])
        XCTAssertEqual(aiShot.map(\.key), ["ai_shot_prompt", "ai_shot_area"])
        XCTAssertEqual(aiShot[0].kind, .longText(placeholder: SnipOptions.defaultShotPrompt))
        let aiVideo = SnipGroups.fields(SnipGroups.all[6], schema, formats: [])
        XCTAssertEqual(aiVideo.map(\.key), ["ai_video_prompt", "ai_video_area"])
        XCTAssertEqual(aiVideo[0].kind, .longText(placeholder: SnipOptions.defaultVideoPrompt))
        XCTAssertTrue(SnipGroups.all[6].description.contains("whole recording goes to the provider"))
        XCTAssertEqual(SnipGroups.optionText("colour_format", "hex"), "hex: #1E90FF")
        XCTAssertEqual(SnipGroups.optionText("colour_format", "rgb"), "rgb: rgb(30, 144, 255)")
        XCTAssertEqual(SnipGroups.optionText("shot_area", "window"), "window")
    }

    func testASnipChangeWritesTheWholeTableKeepingUnknownKeys() throws {
        let stored = TomlTable([
            "enabled": .bool(true), "shot_format": .string("jpg"), "record_format": .string("mp4"),
            "copy_hotkey": .string("Alt+Shift+X"), "text_only": .bool(true),
        ])
        let saved = SnipGroups.saving(stored, "shot_enabled", .bool(false))
        XCTAssertEqual(saved["shot_enabled"], .bool(false))
        XCTAssertEqual(saved["shot_format"], .string("jpg"))
        XCTAssertEqual(saved["record_format"], .string("mp4"))
        XCTAssertEqual(saved["enabled"], .bool(true))
        XCTAssertNil(saved["copy_hotkey"])
        XCTAssertNil(saved["text_only"])
        XCTAssertNoThrow(try SchemaCheck.validate(SnipFeature(starter: FakeSnipStarter()).settingsSchema, saved))
        let bad = SnipGroups.saving(stored, "shot_quality", .integer(0))
        XCTAssertThrowsError(try SchemaCheck.validate(SnipFeature(starter: FakeSnipStarter()).settingsSchema, bad))
    }

    func testASnipShortcutClashIsReportedForThatFunction() {
        let config = Config()
        XCTAssertEqual(
            HotkeyRules.validate("Option+Shift+S", for: "colour_hotkey", in: config),
            "This shortcut is used for Snip Screenshot.")
        XCTAssertNil(HotkeyRules.validate("Option+Shift+C", for: "colour_hotkey", in: config))
    }
}

extension SettingsSchema {
    fileprivate var withoutSecrets: SettingsSchema {
        SettingsSchema(fields: fields.filter { !$0.isSecret })
    }
}
