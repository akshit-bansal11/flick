import AppKit
import FlickCore

/// `Flick --e2e <dir>`: the end-to-end run of the real bar, inside this process, for CI only
/// (`.github/workflows/e2e-macos.yml`). GitHub's Mac runners cannot grant Accessibility, so no key can be injected
/// from outside the app. This builds what `AppDelegate` builds at launch (the feature registry with every real
/// feature and its bundled data, the bar controller, the bar panel) over a fresh config in a temporary home, hands
/// key events to the panel as AppKit delivers a key press (`sendEvent`: the input row, then the panel's `keyDown`,
/// then the text input system), and reads what the bar's views hold: the input row's text and mode, the result
/// list's rows and selection, the panel's visibility and first responder. Writes `result.md` (rewritten after every
/// scenario, so a crash leaves its row marked FAIL) and one PNG of the bar per scenario.
@MainActor
final class EndToEnd {
    private struct Row {
        let name: String
        let ok: Bool
        let note: String
        let shot: String
    }

    private struct ScenarioFailure: Error, CustomStringConvertible {
        let description: String

        init(_ description: String) {
            self.description = description
        }
    }

    /// Virtual key codes (`kVK_*`) of the keys the run presses.
    private enum KeyCode {
        static let enter: UInt16 = 36
        static let escape: UInt16 = 53
        static let down: UInt16 = 125
        static let backspace: UInt16 = 51
        static let space: UInt16 = 49
        static let letterV: UInt16 = 9
        /// A key `KeyMap` has no name for, so the event's characters decide what it types.
        static let character: UInt16 = 0
    }

    /// The default themes (`Brand` default ids); which one depends on the runner's appearance.
    private static let defaultThemes = ["Dark Modern", "Light Modern"]

    private let folder: URL
    private let tasks = TaskScope()
    private let registry: Registry
    private let controller: BarController
    private let bar: BarPanel
    private let themeName: String
    private var rows: [Row] = []
    /// Settings sections the bar asked to open; the run builds no Settings window.
    private var settingsOpened: [String] = []

    /// Runs every scenario and writes the report into `directory`. Returns the process exit code: 0 when the
    /// scenarios ran, whatever they found (the workflow fails on a FAIL row after uploading the artifact).
    static func run(to directory: String) async -> Int32 {
        Fonts.register()
        let folder = URL(fileURLWithPath: directory, isDirectory: true)
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            let run = try await EndToEnd(folder: folder)
            await run.scenarios()
            await run.registry.stopAll()
            await run.tasks.shutdown()
            return 0
        } catch {
            let row = Row(name: "runner", ok: false, note: "setup failed: \(error)", shot: "none")
            write([row], to: folder)
            return 1
        }
    }

    private init(folder: URL) async throws {
        self.folder = folder
        let name = "flick-e2e-\(UUID().uuidString)"
        let home = FileManager.default.temporaryDirectory.appendingPathComponent(name, isDirectory: true)
        try FileManager.default.createDirectory(at: home, withIntermediateDirectories: true)
        let paths = Paths(home: home)
        let themes = try ThemeRegistry.builtin()
        let config = ConfigBox(Config.load(from: paths.config, aside: paths.configAside).config)
        let dark = NSApp.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
        let theme = GeneralSettings.activeTheme(config.current.appearance, systemDark: dark, registry: themes)
        themeName = theme.seed.name
        let store = (try? Store.open(at: paths.store))?.store
        let providers = ProviderSetup(store: store)
        let spotify = SpotifyClient(transport: HttpTransport(), secrets: providers.secrets, config: config)
        let registry = Registry()
        let controller = BarController(
            registry: registry, config: config, store: store, opener: SystemOpener(), paths: paths,
            providers: providers)
        self.registry = registry
        self.controller = controller
        bar = BarPanel(palette: Palette(theme.resolved.roles), controller: controller)
        controller.openSettings = { [weak self] section in self?.settingsOpened.append(section) }
        await FeatureSetup.register(
            in: registry, paths: paths, providers: providers, spotify: spotify, snip: SnipStart { _ in })
        let context = FeatureCtx(config: config, store: store, events: DiscardEvents(), tasks: tasks)
        await registry.applyConfig(config.current, context)
        controller.featuresStarted()
    }

    // MARK: what the bar shows

    private var shown: Bool { bar.panel.isVisible }
    private var input: String { bar.bar.textInput.text }
    private var mode: Mode? { bar.bar.textInput.mode }
    private var items: [Item] { bar.bar.results.items }
    private var selected: Int { bar.bar.results.selected }

    private var summary: String {
        let titles = items.prefix(6).map(\.title)
        return "shown \(shown), mode \(mode?.label ?? "all"), input \"\(input.prefix(60))\", rows \(titles)"
    }

    // MARK: driving it

    /// One key press, delivered as AppKit delivers it to the panel.
    private func press(_ keyCode: UInt16, _ characters: String, _ flags: NSEvent.ModifierFlags = []) {
        let event = NSEvent.keyEvent(
            with: .keyDown, location: .zero, modifierFlags: flags, timestamp: ProcessInfo.processInfo.systemUptime,
            windowNumber: bar.panel.windowNumber, context: nil, characters: characters,
            charactersIgnoringModifiers: characters, isARepeat: false, keyCode: keyCode)
        if let event {
            bar.panel.sendEvent(event)
        }
    }

    /// Types `text` one key per character, 2 ms apart.
    private func typeText(_ text: String) async {
        for character in text {
            let typed = String(character)
            press(typed == " " ? KeyCode.space : KeyCode.character, typed)
            try? await Task.sleep(nanoseconds: 2_000_000)
        }
    }

    private func pause(_ seconds: Double) async {
        try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
    }

    private func wait(_ what: String, timeout: Double = 10, _ done: () -> Bool) async throws {
        let end = Date().addingTimeInterval(timeout)
        while !done() {
            guard Date() < end else {
                throw ScenarioFailure("timed out after \(Int(timeout)) s waiting for \(what); \(summary)")
            }
            await pause(0.05)
        }
    }

    /// Shows the bar as the launcher hotkey does (`BarPanel.toggle`), when it is hidden.
    private func show() async throws {
        if !shown {
            bar.toggle()
        }
        try await wait("bar shown") { shown }
    }

    /// Back to the blank all tab: Esc clears the text, Backspace leaves the mode.
    private func reset() async throws {
        try await show()
        if !input.isEmpty {
            press(KeyCode.escape, "\u{1B}")
            try await wait("input cleared") { input.isEmpty }
        }
        if mode != nil {
            press(KeyCode.backspace, "\u{7F}")
            try await wait("all tab") { mode == nil }
        }
    }

    private func query(_ text: String, _ what: String, timeout: Double = 15, _ done: () -> Bool) async throws {
        try await reset()
        await typeText(text)
        try await wait(what, timeout: timeout, done)
    }

    nonisolated private static func line(_ item: Item) -> String {
        item.subtitle.isEmpty ? item.title : "\(item.title) (\(item.subtitle))"
    }

    nonisolated private static func isFour(_ item: Item) -> Bool {
        item.title.trimmingCharacters(in: .whitespaces) == "4"
    }

    // MARK: the scenarios

    /// Runs `body` as one scenario. Its row is written as FAIL before it starts, so a crash or hang leaves it so.
    private func step(_ name: String, _ body: () async throws -> String) async {
        let number = String(format: "%02d", rows.count + 1)
        rows.append(Row(name: name, ok: false, note: "did not finish: the process crashed or hung", shot: "none"))
        Self.write(rows, to: folder)
        let ok: Bool
        let note: String
        do {
            note = try await body()
            ok = true
        } catch {
            ok = false
            note = "\(error)"
        }
        let slug = name.lowercased().map { $0.isASCII && ($0.isLetter || $0.isNumber) ? $0 : "-" }
        let file = "\(number)-\(String(slug).split(separator: "-").joined(separator: "-")).png"
        rows[rows.count - 1] = Row(name: name, ok: ok, note: note, shot: snapshot(file))
        Self.write(rows, to: folder)
        print("\(ok ? "PASS" : "FAIL") \(name): \(note)")
    }

    private func snapshot(_ file: String) -> String {
        do {
            try Gallery.png(of: bar.bar).write(to: folder.appendingPathComponent(file))
            return file
        } catch {
            return "none"
        }
    }

    private func scenarios() async {
        await step("shown and bar focused") {
            try await show()
            let responder = bar.panel.firstResponder
            guard responder === bar.bar.textInput else {
                throw ScenarioFailure("first responder is \(String(describing: responder)), want the input row")
            }
            return "visible; first responder the input row; key window \(bar.panel.isKeyWindow)"
        }
        await step("default theme") {
            guard Self.defaultThemes.contains(themeName) else {
                throw ScenarioFailure("theme \"\(themeName)\", want Dark Modern or Light Modern")
            }
            return themeName
        }
        await calc()
        await step("commands >empty trash") {
            try await query(">empty trash", "Empty Trash row") { items.contains { $0.title == "Empty Trash" } }
            return "\(items.count) rows, first \(items.first.map(Self.line) ?? "")"
        }
        await step("emoji :smile") {
            try await query(":smile", "emoji rows") { mode == .emoji && !items.isEmpty }
            return "\(items.count) rows, first \(items.first.map(Self.line) ?? "")"
        }
        await ask()
        await step("windows @") {
            try await reset()
            await typeText("@")
            await pause(1.5)
            guard mode == .windows else { throw ScenarioFailure("mode \(mode?.label ?? "all"), want Windows") }
            return "\(items.count) windows: \(items.prefix(5).map(\.title))"
        }
        await keyboard()
        await edges()
        await textInput()
    }

    private func calc() async {
        await step("calc =2+2") {
            try await query("=2+2", "a 4 row") { items.contains(where: Self.isFour) }
            return Self.line(items[0])
        }
        await step("calc =10 km in miles") {
            try await query("=10 km in miles", "6.21") { items.first?.title.hasPrefix("6.21") ?? false }
            return Self.line(items[0])
        }
        await step("calc =1:30 indian to sydney") {
            let sydney = { (item: Item) in Self.line(item).uppercased().contains("SYDNEY") }
            try await query("=1:30 indian to sydney", "a SYDNEY row") { items.contains(where: sydney) }
            return items.first(where: sydney).map(Self.line) ?? ""
        }
        await step("calc =now in usa") {
            let clock = { (item: Item) in Self.line(item).range(of: #"\d:\d\d"#, options: .regularExpression) != nil }
            try await query("=now in usa", "several time rows") { items.filter(clock).count >= 2 }
            return items.map(Self.line).joined(separator: " | ")
        }
    }

    private func ask() async {
        await step("ask ?hi without a provider") {
            settingsOpened.removeAll()
            try await reset()
            await typeText("?")
            await pause(0.5)
            guard mode == .query else { return "Ask is off: ? stays text (mode \(mode?.label ?? "all"))" }
            await typeText("hi")
            press(KeyCode.enter, "\r")
            // No provider: the reducer asks for Settings at AI providers, which hides the bar.
            try await wait("Settings at providers") { settingsOpened.contains("providers") }
            return "Settings asked for at \(settingsOpened); bar hidden \(!shown)"
        }
    }

    private func keyboard() async {
        await step("keyboard: Down, Esc clears, Esc hides, Backspace leaves") {
            try await query("=now in usa", "rows, first selected") { items.count >= 2 && selected == 0 }
            press(KeyCode.down, "\u{F701}")
            try await wait("second row selected") { selected == 1 }
            press(KeyCode.escape, "\u{1B}")
            try await wait("input cleared, still shown") { input.isEmpty && shown }
            press(KeyCode.escape, "\u{1B}")
            try await wait("bar hidden") { !shown }
            try await show()
            try await wait("fresh bar after show") { input.isEmpty && mode == nil }
            await typeText("=")
            try await wait("Calc mode") { mode == .calc }
            press(KeyCode.backspace, "\u{7F}")
            try await wait("back to all") { mode == nil }
            return "Down selected row 2; Esc cleared; Esc hid; shown again blank; = entered Calc; Backspace left it"
        }
    }

    /// Inputs that must not crash the bar; after each the bar must still answer `=2+2`. The 5,000 characters arrive
    /// as one commit through the text input client (as a paste or an input method's conversion does): typing them
    /// one key at a time would run 5,000 searches.
    private func edges() async {
        let edges: [(label: String, text: String, typed: Bool)] = [
            ("empty", "", true),
            ("300 spaces", String(repeating: " ", count: 300), true),
            ("5000 characters", String(String(repeating: "lorem ipsum ", count: 420).prefix(5000)), false),
            ("emoji only =\u{1F600}", "=\u{1F600}", true),
            ("RTL text", "\u{645}\u{631}\u{62D}\u{628}\u{627} \u{628}\u{627}\u{644}\u{639}\u{627}\u{644}\u{645}", true),
            ("=1/0", "=1/0", true),
            ("= alone", "=", true),
        ]
        for edge in edges {
            await step("edge input: \(edge.label)") {
                try await reset()
                if edge.typed {
                    await typeText(edge.text)
                } else {
                    bar.bar.textInput.insertText(edge.text, replacementRange: NSRange(location: NSNotFound, length: 0))
                }
                await pause(0.8)
                let length = "input length \(input.count) of \(edge.text.count)"
                let seen = "\(length), rows \(items.count), mode \(mode?.label ?? "all")"
                try await query("=2+2", "4 after the edge input") { items.contains(where: Self.isFour) }
                return seen
            }
        }
    }

    /// The text input client path (`InputBar`, commit bf95431): a dead key's composition stays out of the query until
    /// committed, and Cmd+V pastes the clipboard's text.
    private func textInput() async {
        await step("dead key / IME insert lands in the query") {
            try await reset()
            let field = bar.bar.textInput
            let none = NSRange(location: NSNotFound, length: 0)
            field.setMarkedText("\u{B4}", selectedRange: NSRange(location: 1, length: 0), replacementRange: none)
            guard field.hasMarkedText(), input.isEmpty else {
                throw ScenarioFailure("composition: marked \(field.hasMarkedText()), input \"\(input)\"")
            }
            field.insertText("\u{E9}", replacementRange: none)
            try await wait("é in the query") { input == "\u{E9}" && !field.hasMarkedText() }
            return "marked \u{B4} kept out of the query; insertText \u{E9} committed"
        }
        await step("Cmd+V pastes the clipboard's text") {
            let text = "flick paste 42"
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(text, forType: .string)
            try await reset()
            press(KeyCode.letterV, "v", .command)
            try await wait("pasted text in the query") { input == text }
            return "input \"\(input)\""
        }
    }

    private static func write(_ rows: [Row], to folder: URL) {
        let passed = rows.filter(\.ok).count
        var lines = [
            "# E2E macOS: \(passed)/\(rows.count) passed",
            "",
            "| # | Scenario | Result | Note | Screenshot |",
            "| - | - | - | - | - |",
        ]
        for (index, row) in rows.enumerated() {
            let note = row.note.replacingOccurrences(of: "|", with: "\\|").replacingOccurrences(of: "\n", with: " ")
            lines.append("| \(index + 1) | \(row.name) | \(row.ok ? "pass" : "**FAIL**") | \(note) | \(row.shot) |")
        }
        let text = lines.joined(separator: "\n") + "\n"
        try? text.write(to: folder.appendingPathComponent("result.md"), atomically: true, encoding: .utf8)
    }
}
