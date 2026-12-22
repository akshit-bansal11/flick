import AppKit
import FlickCore

/// One row per shortcut with the recorder; a refused combo shows its reason under the row.
@MainActor
private func hotkeyRows(_ bindings: [HotkeyBinding], _ context: PageContext) -> [NSView] {
    let kit = context.kit
    let model = context.model
    return bindings.map { binding in
        let combo = binding.accelerator
        let shown = combo.isEmpty ? kit.muted("Not set") : kit.mono(HotkeyRules.display(combo))
        let field = HotkeyField(label: binding.label, palette: kit.palette) { model.setHotkey(binding.id, $0) }
        var controls: [NSView] = [field]
        if HotkeyRules.isSnip(binding.id), !combo.isEmpty {
            controls.append(
                kit.button("Clear", label: "Clear the \(binding.label) shortcut") { model.setHotkey(binding.id, "") })
        }
        let title = binding.label.prefix(1).uppercased() + binding.label.dropFirst()
        return kit.row(title, value: shown, controls: controls, body: context.failure(binding.id))
    }
}

/// A feature's row: its switch, an Options button when it has options, and the open form under it.
@MainActor
func featureRow(_ view: FeatureView, _ context: PageContext, enabled: Bool = true) -> NSView {
    let kit = context.kit
    let model = context.model
    let id = view.id
    var controls: [NSView] = []
    if !view.schema.fields.isEmpty {
        let open = model.open.contains("options.\(id)")
        controls.append(
            kit.button(open ? "Hide options" : "Options", label: "\(view.title) options") {
                if model.open.contains("options.\(id)") {
                    model.forms[id] = nil
                } else {
                    model.forms[id] = SchemaFormModel(schema: view.schema, options: view.options)
                }
                model.toggleOpen("options.\(id)")
            })
    }
    controls.append(kit.toggle(view.enabled, label: view.title, enabled: enabled) { model.setFeature(id, $0) })
    var body: [NSView] = []
    if let error = view.error {
        body.append(kit.error(error))
    }
    if model.open.contains("options.\(id)") {
        body += SchemaFormView.build(id, context)
    } else {
        body += context.failure(id)
    }
    return kit.row(view.title, summary: view.summary, controls: controls, body: body)
}

/// General: shortcuts, startup, indexed folders and history (`General.tsx`).
@MainActor
enum GeneralPage {
    static func build(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let model = context.model
        let config = context.data.config
        let general = HotkeyRules.bindings(config).filter { !HotkeyRules.isSnip($0.id) }
        let login = kit.toggle(config.general.launchAtStartup, label: "Launch at login") {
            model.setLaunchAtStartup($0)
        }
        let startup = kit.row(
            "Launch at login", summary: "Start \(Brand.displayName) when you log in to this Mac.", controls: [login],
            body: context.failure("startup"))
        let check = kit.toggle(config.general.checkUpdates, label: "Check for updates daily") {
            model.setCheckUpdates($0)
        }
        let daily = "Asks GitHub whether a newer release exists. Nothing else is sent, and nothing installs."
        let updates = kit.row(
            "Check for updates daily", summary: daily, controls: [check], body: context.failure("updates"))
        let state = model.updateState
        let act = kit.button(state.buttonTitle) {
            if case .available(let found) = state {
                AboutPage.open(found.url)
            } else {
                model.checkNow?()
            }
        }
        act.isEnabled = state != .checking
        let version = kit.row("\(Brand.displayName) \(model.version)", summary: state.text(), controls: [act])
        let takeTour = kit.button("Take the tour", label: "Take the tour") { model.openTour?() }
        let tour = kit.row("Tour", summary: "A 2-minute tour of every mode.", controls: [takeTour])
        var roots: [NSView] = config.modes.find.extraRoots.map { path in
            let remove = kit.button("Remove", kind: .danger, label: "Remove \(path)") {
                model.edit("roots") { GeneralSettings.removeRoot(path, from: &$0) }
                model.restart(["files"], key: "roots")
            }
            return kit.row(path, controls: [remove])
        }
        let add = kit.button("Add folder\u{2026}", label: "Add a folder to index") { addFolder(context) }
        roots.append(
            kit.row(
                "Default folders", summary: config.modes.find.roots.joined(separator: ", "), controls: [add],
                body: context.failure("roots")))
        // Two steps, as on Windows: Clear history, then Confirm clear or Cancel.
        let clearing: [NSView]
        if model.open.contains("history") {
            clearing = [
                kit.button("Confirm clear", kind: .danger) { model.clearHistory() },
                kit.button("Cancel", label: "Cancel clearing history") { model.confirmClearHistory(false) },
            ]
        } else {
            clearing = [kit.button("Clear history", kind: .danger) { model.confirmClearHistory(true) }]
        }
        let history = kit.row(
            "Clear history",
            summary: "Forget which results you picked, and empty clipboard history, pinned items included.",
            controls: clearing, body: model.notes["history"].map { [kit.note($0)] } ?? [])
        return [
            kit.header(.general, title: "General", summary: "Shortcuts, startup and what Find searches."),
            kit.section("Shortcuts", rows: hotkeyRows(general, context)),
            kit.section("Startup", rows: [startup, tour]),
            kit.section("Updates", rows: [version, updates]),
            kit.section("Find folders", summary: "Folders Find indexes besides your home folders.", rows: roots),
            kit.section("History", rows: [history]),
        ]
    }

    private static func addFolder(_ context: PageContext) {
        guard let window = context.window else { return }
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        let model = context.model
        panel.beginSheetModal(for: window) { response in
            guard response == .OK, let path = panel.url?.path else { return }
            model.edit("roots") { GeneralSettings.addRoot(path, to: &$0) }
            model.restart(["files"], key: "roots")
        }
    }
}

/// Appearance: the scheme and a theme for each of dark and light (`Appearance.tsx`, without the live preview list
/// and VS Code import).
@MainActor
enum AppearancePage {
    static func build(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let model = context.model
        let appearance = context.data.config.appearance
        let themes = model.themes
        let scheme = ChoiceButton(
            GeneralSettings.schemes.map { ($0.id, $0.label) }, selected: appearance.scheme, label: "Colour scheme"
        ) { picked in
            model.edit("appearance") { try GeneralSettings.setAppearance(scheme: picked, in: &$0, registry: themes) }
        }
        let choices: (Bool) -> [(value: String, label: String)] = { dark in
            themes.themes.filter { $0.resolved.dark == dark }.map { ($0.seed.id, $0.seed.name) }
        }
        let dark = ChoiceButton(choices(true), selected: appearance.darkId, label: "Dark theme") { picked in
            model.edit("appearance") {
                try GeneralSettings.setAppearance(darkTheme: picked, in: &$0, registry: themes)
            }
        }
        let light = ChoiceButton(choices(false), selected: appearance.lightId, label: "Light theme") { picked in
            model.edit("appearance") {
                try GeneralSettings.setAppearance(lightTheme: picked, in: &$0, registry: themes)
            }
        }
        return [
            kit.header(.appearance, title: "Appearance", summary: "Colours for the bar and this window."),
            kit.section(
                "Theme",
                rows: [
                    kit.row("Scheme", summary: "System follows the macOS appearance.", controls: [scheme]),
                    kit.row("Dark theme", controls: [dark]),
                    kit.row("Light theme", controls: [light], body: context.failure("appearance")),
                ]),
        ]
    }
}

/// Prefixes: each prefix with its mode switch and its features (`Features.tsx`).
@MainActor
enum PrefixesPage {
    static func build(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let model = context.model
        let modes = context.data.config.modes
        var views: [NSView] = [
            kit.header(.prefixes, title: "Prefixes", summary: "What each prefix in the bar searches.")
        ]
        for (group, features) in PrefixGroups.layout(context.data.features) {
            var rows: [NSView] = []
            var modeOn = true
            if let toggle = group.toggle {
                modeOn = toggle == "find" ? modes.find.enabled : modes.query.enabled
                let control = kit.toggle(modeOn, label: group.toggleLabel) { model.setMode(toggle, $0) }
                rows.append(kit.row(group.toggleLabel, controls: [control], body: context.failure(toggle)))
            }
            if let mode = group.mode {
                rows.append(prefixRow(mode, context))
            }
            rows += features.map { featureRow($0, context, enabled: modeOn) }
            let title = group.mode.map { "\(group.title)  \($0.prefix)" } ?? group.title
            views.append(kit.section(title, summary: group.summary, rows: rows))
        }
        return views
    }

    /// The symbol that enters one mode: typed over, saved on Enter or on leaving the field, with the reason when it is
    /// refused; Reset shows once it differs from the default.
    private static func prefixRow(_ mode: Mode, _ context: PageContext) -> NSView {
        let kit = context.kit
        let model = context.model
        let key = "prefix.\(mode.rawValue)"
        let label = "Prefix for \(mode.label)"
        let field = EditField(
            context.text(key, mode.prefix), mono: true, label: label, width: Tokens.Settings.fieldWidth / 4)
        field.onChange = { model.drafts[key] = $0 }
        field.onCommit = { text in
            let next = text.trimmingCharacters(in: .whitespacesAndNewlines)
            if next != mode.prefix {
                model.edit(key) { try PrefixRules.set(mode, next, in: &$0) }
            }
            if model.errors[key] == nil {
                model.drafts[key] = nil
            }
        }
        var controls: [NSView] = [field]
        if context.data.config.prefixes[mode.rawValue] != nil {
            controls.append(
                kit.button("Reset", label: "Reset prefix for \(mode.label)") {
                    model.edit(key) { try PrefixRules.set(mode, "", in: &$0) }
                    model.drafts[key] = nil
                })
        }
        return kit.row(
            "Prefix", summary: "One or two symbols. Two modes cannot share one.", controls: controls,
            body: context.failure(key))
    }
}

/// Snip (`Snip.tsx`): the Screen Recording state, the capture folder, the module switch, then one section per
/// function with its switch, its shortcut and its options, and Translate's language. Each change saves at once.
@MainActor
enum SnipPage {
    static func build(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let permission =
            ScreenCapture.allowed
            ? "Screen Recording is on."
            : "Screen Recording is off: turn it on in System Settings > Privacy & Security > Screen Recording."
        var views: [NSView] = [
            kit.header(
                .snip, title: "Snip",
                summary: "Copy text, take a screenshot, copy a colour or record the screen. "
                    + "Optional AI functions are off until turned on. \(permission)")
        ]
        views.append(captureFolder(context))
        guard let snip = context.data.feature("snip") else { return views }
        let model = context.model
        let module = kit.toggle(snip.enabled, label: "Snip") { model.setFeature("snip", $0) }
        let failures = (snip.error.map { [kit.error($0)] } ?? []) + context.failure("snip")
        views.append(
            kit.section("Snip", rows: [kit.row("Snip", summary: snip.summary, controls: [module], body: failures)]))
        let form = SchemaFormModel(schema: snip.schema, options: snip.options)
        let bindings = HotkeyRules.bindings(context.data.config)
        let formats = SnipFormat.offered(types: Imaging.writableTypes)
        let recordFormats: [RecordFormat] = WriterSink.supportsHevc() ? [.mp4, .mp4Hevc] : [.mp4]
        for group in SnipGroups.all {
            let on = form.bool(group.fn.enabledKey)
            let toggle = kit.toggle(on, label: group.title) { model.setSnipOption(group.fn.enabledKey, .bool($0)) }
            var rows: [NSView] = [
                kit.row(
                    "Turn on", controls: [toggle], body: context.failure("snip.\(group.fn.enabledKey)"))
            ]
            rows += hotkeyRows(bindings.filter { $0.id == group.fn.hotkeyKey }, context)
            rows += SnipGroups.fields(group, snip.schema, formats: formats, recordFormats: recordFormats).map {
                option($0, form, context)
            }
            views.append(kit.section(group.title, summary: group.description, rows: rows))
        }
        if let language = snip.schema.fields.first(where: { $0.key == "target_language" }) {
            let row = option(language, form, context, summary: SnipGroups.translateNote)
            views.append(kit.section("Translate", rows: [row]))
        }
        return views
    }

    /// One option row: a menu that saves on pick, or a number box with Save.
    private static func option(
        _ field: Field, _ form: SchemaFormModel, _ context: PageContext, summary: String? = nil
    ) -> NSView {
        let kit = context.kit
        let model = context.model
        let key = field.key
        var controls: [NSView] = []
        switch field.kind {
        case .select(let options):
            let choices = options.map { (value: $0, label: SnipGroups.optionText(key, $0)) }
            controls.append(
                ChoiceButton(choices, selected: form.text(key), label: field.label) {
                    model.setSnipOption(key, .string($0))
                })
        case .number(let min, let max, _):
            let draftKey = "snip.\(key)"
            controls.append(context.draft(draftKey, form.text(key), label: field.label))
            controls.append(
                kit.button("Save", label: "Save \(field.label)") {
                    let typed = context.text(draftKey, form.text(key)).trimmingCharacters(in: .whitespaces)
                    guard let number = Int64(typed), Double(number) >= min, Double(number) <= max else {
                        model.errors[draftKey] = "\(field.label): must be between \(Int(min)) and \(Int(max))"
                        model.changed?()
                        return
                    }
                    model.drafts[draftKey] = nil
                    model.setSnipOption(key, .integer(number))
                })
        case .longText(let placeholder):
            let draftKey = "snip.\(key)"
            let area = TextAreaField(
                context.text(draftKey, form.text(key)), placeholder: placeholder, label: field.label,
                palette: kit.palette)
            area.onChange = { model.drafts[draftKey] = $0 }
            let save = kit.button("Save", label: "Save \(field.label)") {
                let typed = context.text(draftKey, form.text(key))
                if typed.unicodeScalars.count > SchemaCheck.maxLongText {
                    model.errors[draftKey] = "\(field.label): at most \(SchemaCheck.maxLongText) characters"
                    model.changed?()
                    return
                }
                model.drafts[draftKey] = nil
                model.setSnipOption(key, .string(typed))
            }
            var body: [NSView] = []
            if !field.help.isEmpty {
                body.append(kit.note(field.help))
            }
            body.append(area)
            body += context.failure("snip.\(key)")
            return kit.row(field.label, summary: summary, controls: [save], body: body)
        default:
            controls.append(kit.mono(form.text(key)))
        }
        let notes: [NSView] = field.help.isEmpty ? [] : [kit.note(field.help)]
        return kit.row(
            field.label, summary: summary, controls: controls, body: notes + context.failure("snip.\(key)"))
    }

    /// Where screenshots are saved: the folder, Change, Open (which creates it), back to the default, and a warning
    /// when the folder is inside the app.
    static func captureFolder(_ context: PageContext) -> NSView {
        let kit = context.kit
        let model = context.model
        let set = !SnipOptions(context.data.config).folder.isEmpty
        let folder = CaptureFolder.current(context.data.config)
        var controls: [NSView] = [
            kit.button("Change", label: "Change the capture folder") {
                if let path = CaptureFolder.choose(starting: folder) {
                    model.setCaptureFolder(path)
                }
            },
            kit.button("Open", label: "Open the capture folder") {
                do {
                    try CaptureFolder.open(folder)
                } catch {
                    Log.error("could not open the capture folder: \(error)")
                    model.errors["snip.folder"] = "Could not open the capture folder: \(error.localizedDescription)"
                    model.changed?()
                }
            },
        ]
        if set {
            let reset = kit.button("Use default", label: "Save to the Pictures folder") { model.setCaptureFolder("") }
            controls.append(reset)
        }
        var body: [NSView] = [kit.mono(folder.path)]
        if CaptureFolder.insideApp(folder) {
            body.append(kit.error(CaptureFolderRules.insideApp))
        }
        body += context.failure("snip.folder")
        let summary = "Where screenshots and recordings are saved. The folder is made when the first one is saved."
        let row = kit.row("Capture folder", summary: summary, controls: controls, body: body)
        return kit.section("Capture folder", rows: [row])
    }
}

/// About: version, licence, links, credits and support (`About.tsx`).
@MainActor
enum AboutPage {
    static func build(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let model = context.model
        var facts = [
            kit.row("Version", value: kit.mono(model.version)),
            kit.row("Licence", value: kit.mono(AboutInfo.licence)),
        ]
        if let update = model.update {
            let get = kit.button("Open", label: "Open the release page") { open(update.url) }
            let summary = "Version \(update.version) is out. Get it from its release page."
            facts.append(kit.row("Update available", summary: summary, controls: [get]))
        }
        let links = AboutInfo.links.map { link in
            kit.row(
                link.label, summary: link.summary,
                controls: [kit.button("Open", label: "Open \(link.label)") { open(link.url) }])
        }
        let credits = AboutInfo.credits.map { kit.row($0.label, summary: $0.summary, value: kit.mono($0.licence)) }
        let support = kit.row(
            "Support", summary: "Questions and bug reports.", value: kit.mono(Brand.supportEmail),
            controls: [kit.button("Copy", label: "Copy the support address") { copy(Brand.supportEmail) }])
        return [
            kit.header(.about, title: Brand.displayName, summary: "Free and open source. No account, no telemetry."),
            kit.section("This version", rows: facts),
            kit.section("Links", rows: links),
            kit.section("Credits", rows: credits),
            kit.section("Support", rows: [support]),
        ]
    }

    /// Opens an http or https link; anything else is refused before it reaches the system.
    static func open(_ url: String) {
        guard AboutInfo.isOpenable(url) else { return }
        do {
            try SystemOpener().open(url: url)
        } catch {
            Log.error(String(describing: error))
        }
    }

    private static func copy(_ text: String) {
        SystemOpener().copy(text)
    }
}
