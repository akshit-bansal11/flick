import Foundation

/// Kinds whose Enter pastes (Rust returns `paste`); their copy is Cmd+Shift+C.
private let pasteKinds: Set<ItemKind> = [.symbol, .clip, .snippet]

/// Pure reducer: next state plus effects for the shell to run. A port of `reduce` in
/// `apps/desktop/src/launcher/reducer.ts` for the launcher core (modes, search, selection, actions, home and
/// pins); the Mac key table is `Shortcuts`.
public func reduce(_ state: LauncherState, _ event: LauncherEvent) -> LauncherResult {
    switch event {
    case .key(let key): return Step.key(state, key)
    case .activate(let index, let command):
        guard state.items.indices.contains(index) else { return Step.out(state) }
        var next = state
        next.selected = index
        return Step.open(next, command ? .location : .open)
    case .text(let text): return Step.textChange(state, text)
    case .results(let seq, let items):
        if seq != state.seq || (state.mode?.isConversational ?? false) || Step.isHome(state) {
            return Step.out(state)
        }
        var next = state
        next.items = state.mode == nil ? items + Step.fallbackRows(state) : items
        next.selected = 0
        next.armed = false
        next.pending = false
        next.enterQueued = false
        return state.enterQueued ? Step.enter(next) : Step.out(next)
    case .searchFailed(let seq):
        guard seq == state.seq else { return Step.out(state) }
        var next = state
        next.pending = false
        next.enterQueued = false
        return Step.out(next)
    case .outcome(let commandId, let outcome):
        var next = state
        next.notice = nil
        return Step.outcome(next, commandId, outcome)
    case .actionFailed(let message):
        var next = state
        next.pendingConfirm = nil
        next.notice = message
        return Step.out(next)
    case .tab(let mode): return Step.goMode(state, mode)
    case .homeLoaded(let items, let pins): return Step.homeLoaded(state, items, pins)
    case .enabledSources(let sources, let webTitle):
        var next = state
        next.enabledSources = sources
        next.webTitle = webTitle
        let load = sources.contains("ask") && state.thinkingModes.isEmpty
        return load ? Step.out(next, .loadThinkingModes) : Step.out(next)
    case .copyDone(let ok):
        var next = state
        next.copied = ok
        next.copyFailed = !ok
        return Step.out(next, .clearCopied(afterMs: copiedMs))
    case .copiedDone:
        var next = state
        next.copied = false
        next.copyFailed = false
        return Step.out(next)
    case .hintsLoaded(let modes):
        var next = state
        next.hinted = modes
        return Step.out(next)
    case .shown:
        var next = Step.fresh(state)
        next.visible = true
        return Step.out(next, .loadHome)
    case .hidden:
        let effects = Step.cancelStreaming(state) + Step.stopTranslate(state)
        return LauncherResult(state: Step.fresh(state), effects: effects)
    case .ask(let token, let event): return Step.onAsk(state, token, event)
    case .captured(let attachment): return Step.onCaptured(state, attachment)
    case .thinkingModesLoaded(let modes, let selected, let effort):
        return Step.onThinkingModes(state, modes, selected, effort)
    case .translated(let token, let result):
        guard Step.liveTranslate(state, token) else { return Step.out(state) }
        var next = state
        next.translate.status = .done
        next.translate.result = result
        return Step.out(next)
    case .translateFailed(let token, let code, let message):
        guard Step.liveTranslate(state, token) else { return Step.out(state) }
        var next = state
        next.translate.status = .error
        next.translate.error = message
        next.translate.errorCode = code
        return code == "no_provider" ? Step.out(next, .openSettings(section: "providers")) : Step.out(next)
    }
}

private enum Intent {
    case open, location
}

private enum Step {
    static func out(_ state: LauncherState, _ effects: LauncherEffect...) -> LauncherResult {
        LauncherResult(state: state, effects: effects)
    }

    /// The reset state of a show or hide: home, pins, the counters and what the shell reported are kept.
    static func fresh(_ state: LauncherState) -> LauncherState {
        var next = LauncherState(enabledSources: state.enabledSources, webTitle: state.webTitle)
        next.hinted = state.hinted
        next.home = state.home
        next.homeReady = state.homeReady
        next.pins = state.pins
        next.items = state.home
        next.seq = state.seq
        next.requestToken = state.requestToken
        next.thinkingModes = state.thinkingModes
        next.thinkingSelected = state.thinkingSelected
        next.translate = TranslateState(token: state.translate.token)
        next.query = AskState(effort: state.query.effort)
        return next
    }

    /// A cancel for the ask in flight, if one is streaming.
    static func cancelStreaming(_ state: LauncherState) -> [LauncherEffect] {
        state.query.status == .streaming ? [.cancelAsk(token: state.requestToken)] : []
    }

    /// A cancel for the translation in flight, if one is.
    static func stopTranslate(_ state: LauncherState) -> [LauncherEffect] {
        state.translate.status == .busy ? [.cancelTranslate] : []
    }

    /// True when a translate reply answers the request in flight.
    static func liveTranslate(_ state: LauncherState, _ token: Int) -> Bool {
        state.translate.status == .busy && token == state.translate.token
    }

    /// The blank all tab: no mode, nothing typed. It lists `home` instead of searching.
    static func isHome(_ state: LauncherState) -> Bool {
        state.mode == nil && state.input.trimmingCharacters(in: .whitespaces).isEmpty
    }

    // MARK: search

    /// Sets mode and input; every mode but Ask and Translate searches (the all tab only for non-blank text).
    static func search(_ state: LauncherState, _ mode: Mode?, _ input: String) -> LauncherResult {
        var next = state
        next.mode = mode
        next.input = input
        next.selected = 0
        next.pendingConfirm = nil
        next.armed = false
        next.pending = false
        next.enterQueued = false
        if mode?.isConversational ?? false {
            next.items = []
            return out(next)
        }
        if isHome(next) {
            next.items = next.home
            return isHome(state) ? out(next) : out(next, .loadHome)
        }
        let seq = state.seq + 1
        // Plain text shows the fallback rows at once, under the previous results until new ones land.
        if mode == nil {
            let kept = state.mode == nil && !isHome(state) ? state.items.filter { $0.source != "ui" } : []
            next.items = kept + fallbackRows(next)
        }
        next.seq = seq
        next.pending = true
        let wire = mode?.search.wire ?? PlainSearch.wire
        let sources = mode?.search.sources ?? PlainSearch.sources
        return out(next, .search(seq: seq, mode: wire, text: input, sources: sources, limit: mode?.search.limit))
    }

    /// Enters a mode: an ask in flight is cancelled, the attachment and the answer are cleared, and Ask reloads its
    /// thinking modes.
    static func switchMode(_ state: LauncherState, _ mode: Mode?, _ input: String) -> LauncherResult {
        var cleared = state
        cleared.items = []
        cleared.notice = nil
        cleared.firstHint = nil
        cleared.attachment = nil
        cleared.query = AskState(effort: state.query.effort)
        cleared.translate = TranslateState(token: state.translate.token)
        let searched = search(cleared, mode, input)
        let load: [LauncherEffect] = mode == .query ? [.loadThinkingModes] : []
        let stops = cancelStreaming(state) + stopTranslate(state)
        return LauncherResult(state: searched.state, effects: stops + searched.effects + load)
    }

    /// A two-character prefix mode (`?=`), else nil.
    static func twoChar(_ mode: Mode?) -> Mode? {
        mode.flatMap { $0.prefix.unicodeScalars.count == 2 ? $0 : nil }
    }

    /// `text` without its first `count` Unicode scalars, so a combining accent after a prefix stays with the rest.
    static func dropScalars(_ text: String, _ count: Int) -> String {
        String(String.UnicodeScalarView(text.unicodeScalars.dropFirst(count)))
    }

    /// The mode a text change enters by its prefix, and the text after the prefix.
    static func prefixed(_ state: LauncherState, _ text: String) -> (mode: Mode, rest: String)? {
        let modes = Mode.available(state.enabledSources)
        if state.input.isEmpty {
            // `?` entered Ask; `=` typed next completes `?=`.
            if let current = state.mode, let held = twoChar(Mode.of(current.prefix + text, among: modes)),
                held != state.mode
            {
                return (held, dropScalars(text, 1))
            }
            // A prefix counts as the first characters into an empty field, typed or pasted.
            guard let found = Mode.of(text, among: modes) else { return nil }
            return (found, dropScalars(text, found.prefix.unicodeScalars.count))
        }
        // With Ask off `?` stays text; `=` typed next still completes `?=`.
        guard state.mode == nil, state.input.unicodeScalars.count == 1,
            let found = twoChar(Mode.of(text, among: modes))
        else {
            return nil
        }
        return (found, dropScalars(text, found.prefix.unicodeScalars.count))
    }

    /// Shows what a prefix does the first time it is typed; a tab click never calls this.
    static func hintOnce(_ result: LauncherResult, _ mode: Mode) -> LauncherResult {
        guard let hinted = result.state.hinted, !hinted.contains(mode) else { return result }
        var next = result.state
        next.hinted = hinted + [mode]
        next.firstHint = mode
        return LauncherResult(state: next, effects: result.effects + [.saveHinted(hinted + [mode])])
    }

    static func textChange(_ state: LauncherState, _ text: String) -> LauncherResult {
        if let target = prefixed(state, text) {
            return hintOnce(switchMode(state, target.mode, target.rest), target.mode)
        }
        var next = state
        next.notice = nil
        if state.mode?.isConversational ?? false {
            next.input = text
            next.armed = false
            return out(next)
        }
        return search(next, state.mode, text)
    }

    // MARK: fallback rows

    private static func glyph(_ id: String) -> String {
        switch id {
        case "ui:find": return Mode.find.prefix
        case "ui:web": return "\u{2197}"
        default: return Mode.query.prefix
        }
    }

    private static func uiRow(_ id: String, _ title: String) -> Item {
        Item(
            id: id, kind: .command, title: title, icon: .glyph(glyph(id)), source: "ui", actions: [.primary])
    }

    /// Rows appended after plain-text results: Find, Web (when a web shortcut exists) and Ask.
    static func fallbackRows(_ state: LauncherState) -> [Item] {
        let text = state.input.trimmingCharacters(in: .whitespaces)
        var rows: [Item] = []
        if Mode.available(state.enabledSources).contains(.find) {
            rows.append(uiRow("ui:find", "Find files named \u{201C}\(text)\u{201D}"))
        }
        if let title = state.webTitle {
            rows.append(uiRow("ui:web", "Search \(title) for \u{201C}\(text)\u{201D}"))
        }
        if state.enabledSources?.contains("ask") ?? true {
            let chosen = state.thinkingModes.first { $0.id == state.thinkingSelected }
            let ai = chosen.map { "\($0.providerLabel) \u{00B7} \($0.model)" } ?? "your AI"
            rows.append(uiRow("ui:ask", "Ask \(ai): \u{201C}\(text)\u{201D}"))
        }
        return rows
    }

    // MARK: selection and activation

    static func move(_ state: LauncherState, _ delta: Int) -> LauncherResult {
        let count = state.items.count
        if count == 0 {
            return out(state)
        }
        var next = state
        next.selected = (state.selected + delta + count) % count
        next.armed = true
        return out(next)
    }

    /// Text a Commands result copies (`payload.value` when it has a copy action), else nil.
    static func resultValue(_ item: Item?) -> String? {
        guard let item, item.actions.contains(.copyResult), case .object(let payload) = item.payload,
            case .string(let value)? = payload["value"]
        else { return nil }
        return value
    }

    /// Enter in the list modes, and in Ask and Translate.
    static func enter(_ state: LauncherState) -> LauncherResult {
        if state.mode == .query {
            return enterAsk(state)
        }
        if state.mode == .translate {
            return enterTranslate(state)
        }
        // The rows still belong to earlier text: run Enter on this search's results instead.
        if state.pending {
            var next = state
            next.enterQueued = true
            return out(next)
        }
        return open(state, .open)
    }

    /// Translate's Enter: sends the text once; Enter again on the shown result copies Natural.
    static func enterTranslate(_ state: LauncherState) -> LauncherResult {
        let text = state.input.trimmingCharacters(in: .whitespacesAndNewlines)
        let current = state.translate
        if text.isEmpty || (current.status == .busy && current.text == text) {
            return out(state)
        }
        if current.status == .done && current.text == text {
            return copyTranslation(state, .natural)
        }
        var next = state
        next.notice = nil
        next.armed = false
        next.translate = TranslateState(token: current.token + 1)
        next.translate.status = .busy
        next.translate.text = text
        return out(next, .translate(token: next.translate.token, text: text))
    }

    /// Copies one rendering of the shown translation.
    static func copyTranslation(_ state: LauncherState, _ part: TranslatePart) -> LauncherResult {
        guard let result = state.translate.result else { return out(state) }
        var next = state
        next.translate.copiedPart = part
        return out(next, .copyText(part == .natural ? result.conversational : result.strict))
    }

    /// Enter on a fallback row.
    static func openFallback(_ state: LauncherState, _ id: String) -> LauncherResult {
        switch id {
        case "ui:find": return switchMode(state, .find, state.input)
        case "ui:web": return out(state, .webSearch(text: state.input.trimmingCharacters(in: .whitespaces)))
        case "ui:ask":
            let entered = switchMode(state, .query, state.input)
            let sent = enter(entered.state)
            return LauncherResult(state: sent.state, effects: entered.effects + sent.effects)
        default: return out(state)
        }
    }

    /// Enter on the selected row, shared by keyboard and mouse activation.
    static func open(_ state: LauncherState, _ intent: Intent) -> LauncherResult {
        guard state.items.indices.contains(state.selected) else { return out(state) }
        let item = state.items[state.selected]
        if item.source == "ui" {
            return intent == .open ? openFallback(state, item.id) : out(state)
        }
        if intent == .location {
            // Only apps and files list Location; commands, math and links have none.
            return item.actions.contains(.location) ? out(state, .reveal(itemId: item.id)) : out(state)
        }
        if let pending = state.pendingConfirm, pending.commandId == item.id {
            var next = state
            next.pendingConfirm = nil
            return out(next, .confirm(commandId: item.id, token: pending.token, kill: item.kind == .process))
        }
        // Symbol, clip and snippet rows paste on Enter; their copy is Cmd+Shift+C.
        if !pasteKinds.contains(item.kind), let value = resultValue(item) {
            return out(state, .copyText(value))
        }
        return out(state, .launch(itemId: item.id))
    }

    /// Esc: stops a translation or an answer in flight, else clears the text, else hides.
    static func onEscape(_ state: LauncherState) -> LauncherResult {
        if state.translate.status == .busy {
            var next = state
            next.translate = TranslateState(token: state.translate.token)
            return out(next, .cancelTranslate)
        }
        if state.query.status == .streaming {
            var next = state
            next.query.status = .idle
            return out(next, .cancelAsk(token: state.requestToken))
        }
        return state.input.isEmpty ? out(state, .hide) : textChange(state, "")
    }

    // MARK: tabs

    /// Selects a tab (nil is all), carrying typed text; a disabled or the current tab does nothing.
    static func goMode(_ state: LauncherState, _ mode: Mode?) -> LauncherResult {
        if mode == state.mode {
            return out(state)
        }
        if let mode, !Mode.available(state.enabledSources).contains(mode) {
            return out(state)
        }
        return switchMode(state, mode, state.input)
    }

    /// Ctrl+Tab and Ctrl+Shift+Tab: the next or previous tab, all first, wrapping.
    static func cycleTab(_ state: LauncherState, _ delta: Int) -> LauncherResult {
        let tabs: [Mode?] = [nil] + Mode.available(state.enabledSources).map { Optional($0) }
        let at = tabs.firstIndex { $0 == state.mode } ?? 0
        return goMode(state, tabs[(at + delta + tabs.count) % tabs.count])
    }

    // MARK: keys

    static func key(_ state: LauncherState, _ input: KeyInput) -> LauncherResult {
        guard let id = Shortcuts.id(for: state.mode, input) else {
            // Any key the table does not handle (Left, Right, Home, End) ends "arrowed to a result".
            guard state.armed else { return out(state) }
            var next = state
            next.armed = false
            return out(next)
        }
        if state.sheet {
            // The sheet covers the body: only its toggles and Esc act.
            guard ["sheet", "sheetAlt", "back"].contains(id) else { return out(state) }
            var next = state
            next.sheet = false
            return out(next)
        }
        // While a search is pending the rows on screen belong to earlier text: a shortcut must not act on one. Enter queues instead.
        let item = !state.pending && state.items.indices.contains(state.selected) ? state.items[state.selected] : nil
        switch id {
        case "sheet", "sheetAlt":
            var next = state
            next.sheet = true
            return out(next)
        case "down": return move(state, 1)
        case "up": return move(state, -1)
        case "open", "ask", "focus", "paste", "translate": return enter(state)
        case "location": return state.pending ? out(state) : open(state, .location)
        case "tabNext": return cycleTab(state, 1)
        case "tabPrev": return cycleTab(state, -1)
        case "back": return onEscape(state)
        case "kill":
            // Only after an arrow moved the selection; until then Delete edits text.
            guard state.armed, let item, item.kind == .process else { return out(state) }
            return out(state, .kill(itemId: item.id))
        case "leave":
            // Empty input inside a mode: step back out to the all tab.
            return state.input.isEmpty && state.mode != nil ? goMode(state, nil) : out(state)
        case "closeWindow":
            guard let item, item.kind == .window else { return out(state) }
            return out(state, .act(itemId: item.id, action: "close"))
        case "forgetClip":
            guard state.armed, let item, item.kind == .clip else { return out(state) }
            return out(state, .act(itemId: item.id, action: "delete"))
        case "copyAlt":
            if state.mode == .translate {
                return copyTranslation(state, .literal)
            }
            guard let value = resultValue(item) else { return out(state) }
            return out(state, .copyText(value))
        case "copyPath":
            guard let item, item.id.hasPrefix("file:") else { return out(state) }
            return out(state, .copyPath(itemId: item.id))
        case "copyAnswer": return state.query.text.isEmpty ? out(state) : out(state, .copyText(state.query.text))
        case "removeAttachment":
            guard state.attachment != nil else { return out(state) }
            var next = state
            next.attachment = nil
            next.notice = nil
            return out(next)
        case "model": return cycleThinking(state)
        case "effort":
            let efforts = Thinking.pick(state.thinkingModes, state.thinkingSelected)?.efforts ?? []
            guard let level = Thinking.next(efforts, state.query.effort) else { return out(state) }
            var next = state
            next.query.effort = level
            return out(next, .setEffort(level))
        case "openSettings": return out(state, .openSettings(section: "general"))
        case "pin":
            guard let item, isPinnable(item) else { return out(state) }
            return out(state, .togglePin(itemId: item.id))
        default:
            let target = Mode.allCases.first { id == "go:\($0.rawValue)" }
            return target.map { goMode(state, $0) } ?? out(state)
        }
    }

    /// True for rows that can be pinned: apps, and files or folders (the ids frecency records).
    static func isPinnable(_ item: Item) -> Bool {
        item.id.hasPrefix("app:") || item.id.hasPrefix("file:")
    }

    // MARK: Ask and Explain this

    /// Enter in Ask: sends the question (or `AskService.defaultQuestion` for attached text alone) under a new token.
    /// Blocked text is never sent.
    static func enterAsk(_ state: LauncherState) -> LauncherResult {
        let attachment = state.attachment
        if attachment?.blocked ?? false {
            return out(state)
        }
        var text = state.input.trimmingCharacters(in: .whitespaces)
        if text.isEmpty && attachment != nil {
            text = AskService.defaultQuestion
        }
        if text.isEmpty {
            return out(state)
        }
        let efforts = Thinking.pick(state.thinkingModes, state.thinkingSelected)?.efforts ?? []
        let effort = Thinking.effective(efforts, state.query.effort)
        var next = state
        next.requestToken += 1
        next.armed = false
        next.notice = nil
        next.query = AskState(effort: state.query.effort)
        next.query.status = .streaming
        let ask = LauncherEffect.ask(
            token: next.requestToken, text: text, attachment: attachment?.preview,
            effort: effort == Thinking.auto ? nil : effort, thinkingMode: state.thinkingSelected)
        return LauncherResult(state: next, effects: cancelStreaming(state) + [ask])
    }

    /// An event of an ask; dropped unless it belongs to the ask streaming now. `no_provider` opens Settings at
    /// Providers.
    static func onAsk(_ state: LauncherState, _ token: Int, _ event: HubEvent) -> LauncherResult {
        guard state.query.status == .streaming, token == state.requestToken else { return out(state) }
        var next = state
        switch event {
        case .started(let provider, let model):
            next.query.provider = provider
            next.query.model = model
        case .fallback(_, let to, _):
            next.query.provider = to
        case .thinking:
            next.query.thinking = true
        case .delta(let text):
            next.query.thinking = false
            next.query.text += text
        case .done(let provider):
            next.query.status = .done
            next.query.provider = provider
        case .error(let code, let message):
            next.query.status = .error
            next.query.error = message
            next.query.errorCode = code
            next.query.thinking = false
            if code == "no_provider" || code == "query_disabled" {
                return out(next, .openSettings(section: "providers"))
            }
        }
        return out(next)
    }

    /// Explain this: Ask opens with the capture attached, or says nothing was selected. Ignored while Ask is off.
    static func onCaptured(_ state: LauncherState, _ attachment: ExplainCapture?) -> LauncherResult {
        guard state.enabledSources?.contains("ask") ?? true else { return out(state) }
        var next = state
        next.mode = .query
        next.input = ""
        next.items = []
        next.selected = 0
        next.armed = false
        next.pendingConfirm = nil
        next.attachment = attachment
        next.notice = attachment == nil ? "No text selected" : nil
        return out(next, .loadThinkingModes)
    }

    /// The thinking modes arrived; the Ask fallback row names the chosen model, so it is rebuilt.
    static func onThinkingModes(
        _ state: LauncherState, _ modes: [ThinkingMode], _ selected: String?, _ effort: String
    ) -> LauncherResult {
        var next = state
        next.thinkingModes = modes
        next.thinkingSelected = selected
        next.query.effort = effort
        if state.mode == nil && !isHome(next) {
            next.items = next.items.filter { $0.source != "ui" } + fallbackRows(next)
        }
        return out(next)
    }

    /// Cmd+T: the next thinking mode, wrapping; nothing with fewer than two.
    static func cycleThinking(_ state: LauncherState) -> LauncherResult {
        let modes = state.thinkingModes
        guard modes.count >= 2 else { return out(state) }
        let at = modes.firstIndex { $0.id == state.thinkingSelected } ?? 0
        let chosen = modes[(at + 1) % modes.count]
        var next = state
        next.thinkingSelected = chosen.id
        return out(next, .setThinkingMode(chosen.id))
    }

    // MARK: outcomes and home

    static func outcome(_ state: LauncherState, _ commandId: String, _ outcome: Outcome) -> LauncherResult {
        var next = state
        switch outcome {
        case .needsConfirm(let token, _):
            next.pendingConfirm = LauncherState.PendingConfirm(commandId: commandId, token: token)
            return out(next)
        case .showItems(let items):
            next.items = items
            next.selected = 0
            next.pendingConfirm = nil
            next.armed = false
            return out(next)
        case .hideLauncher:
            next.pendingConfirm = nil
            return out(next, .hide)
        case .done, .copied, .paste:
            next.pendingConfirm = nil
            return out(next)
        }
    }

    static func homeLoaded(_ state: LauncherState, _ home: [Item], _ pins: [String]) -> LauncherResult {
        var next = state
        next.home = home
        next.pins = pins
        next.homeReady = true
        if !isHome(state) {
            return out(next)
        }
        // Follow the selected item when a pin moves it; else keep the index, clamped.
        let keptId = state.items.indices.contains(state.selected) ? state.items[state.selected].id : nil
        next.items = home
        next.selected = home.firstIndex { $0.id == keptId } ?? min(state.selected, max(0, home.count - 1))
        return out(next)
    }
}
