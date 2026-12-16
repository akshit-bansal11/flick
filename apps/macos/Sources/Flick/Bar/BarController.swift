import AppKit
import FlickCore

/// Connects the bar to the features. Key presses become `KeyInput`, the pure reducer decides, and the effects it
/// returns run here: a search over the registry (`prepare` off the main thread, `query` on it), an action on a row,
/// a copy, a pin, a hide, an ask streamed from the provider hub. Results come back as events, and the reducer drops
/// a search or an ask whose number is stale. State is touched on the main actor only.
@MainActor
final class BarController {
    private let registry: Registry
    private let config: ConfigBox
    private let store: Store?
    private let opener: Opener
    private let paths: Paths
    private let asks: AskService
    private let providers: ProviderSetup
    /// The translation in flight; a new Enter, Esc or a hide cancels it.
    private var translation: Task<Void, Never>?
    private var state = LauncherState()
    /// The snip handed to Ask, sent with each question while its capture stays attached.
    private var snip: SnipAttachment?

    /// Draws a new state.
    var render: ((LauncherState) -> Void)?
    /// Hides the bar.
    var hide: (() -> Void)?
    /// Shows the bar when it is hidden.
    var present: (() -> Void)?
    /// Opens the Settings window at a section (`general`, `providers`, `integrations`).
    var openSettings: ((String) -> Void)?
    /// Hands a typing key to the input row's text input system (dead keys, input methods).
    var interpret: ((NSEvent) -> Void)?
    /// Whether a dead key or an input method is composing in the input row.
    var composing: (() -> Bool)?
    /// A line for the next time the bar opens, such as why config.toml was set aside at launch.
    var launchNotice: String?

    init(
        registry: Registry, config: ConfigBox, store: Store?, opener: Opener, paths: Paths, providers: ProviderSetup
    ) {
        self.registry = registry
        self.config = config
        self.store = store
        self.opener = opener
        self.paths = paths
        self.providers = providers
        asks = AskService(
            config: { config.current }, hub: { providers.hub($0) }, models: { providers.models.index })
    }

    // MARK: events in

    /// The bar was shown. A launch notice waiting (the config could not be used) shows in the foot the first time.
    func shown() {
        Shortcuts.setBindings(config.current.keys)
        dispatch(.shown)
        if let message = launchNotice {
            launchNotice = nil
            dispatch(.actionFailed(message: message))
        }
    }

    /// The bar was hidden.
    func hidden() {
        dispatch(.hidden)
    }

    /// The features finished starting, or the providers changed: tell the reducer which prefixes to offer. Ask is a
    /// mode, not a feature: it is offered while the config has it on and a provider is added; Translate also needs a
    /// provider (`live_sources` on Windows).
    func featuresStarted() {
        let sources = Mode.liveSources(config.current, running: registry.runningIds())
        dispatch(.enabledSources(sources: sources, webTitle: webTitle()))
    }

    /// The Explain this hotkey: reads the selected text off the main thread, then opens Ask with it attached, so it
    /// is seen before anything is sent. Nothing while Explain this is off; without Accessibility the bar says so.
    func explain() {
        guard registry.get("explain") != nil else { return }
        guard SelectedText.allowed else {
            present?()
            dispatch(.actionFailed(message: SelectedText.needsAccessibility))
            return
        }
        let source = NSWorkspace.shared.frontmostApplication?.localizedName ?? ""
        Task.detached { [weak self] in
            let text = SelectedText.read()
            let capture = (text ?? "").isEmpty ? nil : ExplainFeature.analyze(text, sourceApp: source)
            await self?.captured(capture)
        }
    }

    /// Ask about this snip: the bar opens with the snip's text attached, and its image goes with the question.
    func attachSnip(_ attachment: SnipAttachment) {
        snip = attachment
        captured(attachment.capture)
    }

    /// Opens the bar with `message` as its notice: why a snip could not start.
    func notice(_ message: String) {
        present?()
        dispatch(.actionFailed(message: message))
    }

    private func captured(_ capture: ExplainCapture?) {
        // Showing resets the bar, so the capture lands after it.
        present?()
        dispatch(.captured(capture))
    }

    /// Opens a link the user clicked in an answer; only http and https links reach here.
    func openLink(_ url: URL) {
        do {
            try opener.open(url: url.absoluteString)
        } catch {
            dispatch(.actionFailed(message: Redactor.global.redact(String(describing: error))))
        }
    }

    /// Handles one key press. Returns false for keys the bar does not use. Typing goes through the text input
    /// system, which commits text back through `insert`; navigation and shortcuts go straight to the reducer.
    func handle(_ event: NSEvent) -> Bool {
        let flags = event.modifierFlags
        let key = KeyMap.input(
            keyCode: event.keyCode, characters: event.charactersIgnoringModifiers,
            command: flags.contains(.command), control: flags.contains(.control),
            option: flags.contains(.option), shift: flags.contains(.shift))
        let composing = self.composing?() ?? false
        switch KeyMap.route(state, key: key, composing: composing) {
        case .text:
            if let key, !composing {
                dispatch(.key(key))
            }
            interpret?(event)
            return true
        case .paste:
            insert(NSPasteboard.general.string(forType: .string) ?? "")
            return true
        case .reducer:
            break
        }
        guard let key else { return false }
        let shortcut = Shortcuts.id(for: state.mode, key)
        // The shortcut sheet has no view yet.
        if shortcut == "sheet" || shortcut == "sheetAlt" {
            return false
        }
        let edited = KeyMap.edit(state, key: key, typed: event.characters)
        dispatch(.key(key))
        if let edited {
            dispatch(.text(edited))
        }
        return shortcut != nil || edited != nil || key.key == "Backspace"
    }

    /// Appends committed or pasted text to the query.
    func insert(_ text: String) {
        if let edited = KeyMap.appended(state, text) {
            dispatch(.text(edited))
        }
    }

    private func dispatch(_ event: LauncherEvent) {
        let result = reduce(state, event)
        state = result.state
        for effect in result.effects {
            run(effect)
        }
        render?(state)
    }

    // MARK: effects out

    private func run(_ effect: LauncherEffect) {
        switch effect {
        case .search(let seq, let mode, let text, let sources, let limit):
            search(seq: seq, mode: mode, text: text, sources: sources, limit: limit)
        case .launch(let itemId): launch(itemId)
        case .act(let itemId, let action): act(itemId, .custom(action))
        case .confirm(let commandId, let token, let kill): act(commandId, kill ? .kill : .primary, token: token)
        case .kill(let itemId): act(itemId, .kill)
        case .reveal(let itemId): act(itemId, .location)
        case .copyPath(let itemId): copy(state.items.first { $0.id == itemId }?.payload.string("path") ?? "")
        case .copyText(let text): copy(text)
        case .clearCopied(let afterMs): clearCopied(afterMs)
        case .loadHome: loadHome()
        case .togglePin(let itemId): togglePin(itemId)
        case .webSearch(let text): webSearch(text)
        case .hide: hide?()
        case .ask(let token, let text, let attachment, let effort, let thinkingMode):
            let question = askQuestion(
                token: token, text: text, attachment: attachment, effort: effort, thinkingMode: thinkingMode)
            ask(question)
        case .cancelAsk(let token): asks.cancel(token)
        case .loadThinkingModes: loadThinkingModes()
        case .setThinkingMode(let id): persist(config.update { $0.modes.query.thinkingMode = id })
        case .setEffort(let level): persist(config.update { $0.modes.query.effort = level })
        case .translate(let token, let text): translate(token: token, text: text)
        case .cancelTranslate:
            translation?.cancel()
            translation = nil
        case .openSettings(let section):
            hide?()
            openSettings?(section)
        }
    }

    /// The question for an ask; a snip still attached adds its image and fences its text in `<snip>` tags.
    private func askQuestion(
        token: Int, text: String, attachment: String?, effort: String?, thinkingMode: String?
    ) -> AskQuestion {
        if snip?.capture != state.attachment || state.attachment == nil {
            snip = nil
        }
        guard let snip else {
            return AskQuestion(
                token: token, text: text, attachment: attachment, effort: effort, thinkingMode: thinkingMode)
        }
        let fenced = attachment.map { $0.isEmpty ? $0 : SnipTranslate.block($0) }
        return AskQuestion(
            token: token, text: text, attachment: fenced, effort: effort, thinkingMode: thinkingMode,
            images: [snip.image])
    }

    /// Streams the answer; each event comes back on the main queue in the order the hub emitted it.
    private func ask(_ question: AskQuestion) {
        let token = question.token
        asks.start(question) { [weak self] event in
            DispatchQueue.main.async {
                MainActor.assumeIsolated { self?.dispatch(.ask(token: token, event)) }
            }
        }
    }

    /// Translates typed text off the main thread into Snip's target language, through the same hub as Ask. Only
    /// while the Translate feature runs; the text check runs before any provider is looked at.
    private func translate(token: Int, text: String) {
        translation?.cancel()
        let current = config.current
        let running = registry.get("translate") != nil
        let target = SnipOptions(current.features["snip"] ?? TomlTable()).targetLanguage
        let hub = providers.hub(current.providers)
        let route = ModelRoute.forRole(current, providers.models.index, .translate)
        translation = Task { [weak self] in
            let result = await TranslateText.run(text, running: running, target: target, hub: hub, route: route)
            guard !Task.isCancelled else { return }
            switch result {
            case .success(let translated): self?.dispatch(.translated(token: token, translated))
            case .failure(let error):
                self?.dispatch(.translateFailed(token: token, code: error.code, message: error.message))
            }
        }
    }

    /// The thinking modes of the enabled providers, the remembered one and the remembered effort.
    private func loadThinkingModes() {
        let current = config.current
        let index = providers.models.index
        let modes = Thinking.modes(current, index)
        let selected = Thinking.selected(current, index, modes)
        let effort = ProviderRules.parseEffort(current.modes.query.effort) ?? Thinking.auto
        dispatch(.thinkingModesLoaded(modes: modes, selected: selected, effort: effort))
    }

    /// Writes `saved` to config.toml off the main thread.
    private func persist(_ saved: Config) {
        let url = paths.config
        saved.saveInOrder(to: url) { error in
            if let error {
                Log.error("could not save the config: \(error)")
            }
        }
    }

    private func search(seq: Int, mode: SearchMode, text: String, sources: [String], limit: Int?) {
        let input = Input(raw: (state.mode?.prefix ?? "") + text, text: text, mode: mode, seq: UInt64(seq))
        let selection: FeatureSel = sources.contains("features") ? .all : .ids(sources)
        let registry = self.registry
        Task { [weak self] in
            await registry.prepareSel(input, selection)
            let rows = SearchCompose.withoutRecentDuplicates(registry.querySel(input, selection))
            let items = ResultOrder.sorted(rows, limit: limit)
            self?.dispatch(.results(seq: seq, items: items))
        }
    }

    private func launch(_ itemId: String) {
        guard let item = state.items.first(where: { $0.id == itemId }) else { return }
        if Pins.isValid(item.id) {
            store?.recordLaunch(itemKey: item.id, kind: item.kind.rawValue, prefix: nil, atMs: Store.systemNowMs())
        }
        let wire = state.mode?.search.wire ?? PlainSearch.wire
        let input = Input(
            raw: (state.mode?.prefix ?? "") + state.input, text: state.input, mode: wire, seq: UInt64(state.seq))
        registry.onChosenAll(input, item)
        execute(item, Action(kind: .primary))
    }

    private func act(_ itemId: String, _ kind: ActionKind, token: String? = nil) {
        guard let item = state.items.first(where: { $0.id == itemId }) else { return }
        execute(item, Action(kind: kind, confirmToken: token))
    }

    private func execute(_ item: Item, _ action: Action) {
        // A row that points at a Settings page (Quick capture before it is set up) opens that page.
        if action.kind == .primary, let section = item.payload.string("open_settings") {
            hide?()
            openSettings?(section)
            return
        }
        let registry = self.registry
        let id = item.source
        Task { [weak self] in
            do {
                guard let feature = registry.get(id) else { throw FeatureError.unknown(item.source) }
                let outcome = try await feature.execute(item, action)
                self?.finish(item.id, outcome)
            } catch {
                // Shown in the bar, so redacted like a log line.
                let message = Redactor.global.redact(String(describing: error))
                self?.dispatch(.actionFailed(message: message))
            }
        }
    }

    /// Hands an outcome to the reducer. A paste hides the bar and types into the app behind it (`split_paste` of the
    /// Windows shell); without Accessibility the text is only copied and the bar stays open to say so.
    private func finish(_ commandId: String, _ outcome: Outcome) {
        guard case .paste(let text, let caretBack) = outcome else {
            dispatch(.outcome(commandId: commandId, outcome))
            return
        }
        Paste.copy(text)
        guard Paste.allowed else {
            dispatch(.actionFailed(message: Paste.copiedOnly))
            return
        }
        dispatch(.outcome(commandId: commandId, .hideLauncher))
        Task.detached { Paste.sendKeys(caretBack: caretBack) }
    }

    private func webSearch(_ text: String) {
        guard let item = (registry.get("web") as? WebFeature)?.fallbackItem(text) else { return }
        execute(item, Action(kind: .primary))
    }

    private func copy(_ text: String) {
        guard !text.isEmpty else {
            dispatch(.copyDone(ok: false))
            return
        }
        opener.copy(text)
        dispatch(.copyDone(ok: true))
    }

    private func clearCopied(_ afterMs: Int) {
        Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(afterMs) * 1_000_000)
            self?.dispatch(.copiedDone)
        }
    }

    /// The blank bar's rows: the pins, then recent picks, read off the main thread.
    private func loadHome() {
        let pins = config.current.home.pins
        let store = self.store
        let apps = (registry.get("apps") as? AppsFeature)?.index
        Task.detached { [weak self] in
            let recents = (try? store?.loadFrecency()) ?? []
            let rows = HomeRows.rows(pins: pins, recents: recents, apps: apps)
            await self?.dispatch(.homeLoaded(items: rows, pins: pins))
        }
    }

    private func togglePin(_ itemId: String) {
        let known = state.items.contains { $0.id == itemId }
        var refusal: String?
        let saved = config.update { config in
            do {
                _ = try config.home.toggle(itemId, known: known)
            } catch {
                refusal = "\(error)"
            }
        }
        if let refusal {
            dispatch(.actionFailed(message: refusal))
            return
        }
        persist(saved)
        loadHome()
    }

    /// Title of the first web shortcut, read off its fallback row (`Search <title> for “x”`); `nil` when the web
    /// feature is off.
    private func webTitle() -> String? {
        let tail = " for \u{201C}x\u{201D}"
        guard let row = (registry.get("web") as? WebFeature)?.fallbackItem("x"), row.title.hasPrefix("Search "),
            row.title.hasSuffix(tail)
        else { return nil }
        return String(row.title.dropFirst("Search ".count).dropLast(tail.count))
    }
}
