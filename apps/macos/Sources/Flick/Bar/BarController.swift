import AppKit
import FlickCore

/// Connects the bar to the features. Key presses become `KeyInput`, the pure reducer decides, and the effects it
/// returns run here: a search over the registry (`prepare` off the main thread, `query` on it), an action on a row,
/// a copy, a pin, a hide. Results come back as events, and the reducer drops a search whose number is stale.
/// State is touched on the main actor only.
@MainActor
final class BarController {
    /// The mode table names two sources differently from the Mac feature ids.
    private static let featureIds = ["files": "find", "syssettings": "winsettings"]

    private let registry: Registry
    private let config: ConfigBox
    private let store: Store?
    private let opener: Opener
    private let paths: Paths
    private var state = LauncherState()

    /// Draws a new state.
    var render: ((LauncherState) -> Void)?
    /// Hides the bar.
    var hide: (() -> Void)?

    init(registry: Registry, config: ConfigBox, store: Store?, opener: Opener, paths: Paths) {
        self.registry = registry
        self.config = config
        self.store = store
        self.opener = opener
        self.paths = paths
    }

    // MARK: events in

    /// The bar was shown.
    func shown() {
        dispatch(.shown)
    }

    /// The bar was hidden.
    func hidden() {
        dispatch(.hidden)
    }

    /// The features finished starting: tell the reducer which prefixes to offer.
    func featuresStarted() {
        dispatch(.enabledSources(sources: registry.runningIds(), webTitle: webTitle()))
    }

    /// Handles one key press. Returns false for keys the bar does not use.
    func handle(_ event: NSEvent) -> Bool {
        let flags = event.modifierFlags
        guard
            let key = KeyMap.input(
                keyCode: event.keyCode, characters: event.charactersIgnoringModifiers,
                command: flags.contains(.command), control: flags.contains(.control),
                option: flags.contains(.option), shift: flags.contains(.shift))
        else { return false }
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
        case .ask, .translate: break  // M6: Ask and Translate send to the model.
        case .openSettings: break  // M8: the Settings window.
        }
    }

    private func search(seq: Int, mode: SearchMode, text: String, sources: [String], limit: Int?) {
        let input = Input(raw: (state.mode?.prefix ?? "") + text, text: text, mode: mode, seq: UInt64(seq))
        let selection: FeatureSel =
            sources.contains("features") ? .all : .ids(sources.map { BarController.featureIds[$0] ?? $0 })
        let registry = self.registry
        Task { [weak self] in
            await registry.prepareSel(input, selection)
            let items = ResultOrder.sorted(registry.querySel(input, selection), limit: limit)
            self?.dispatch(.results(seq: seq, items: items))
        }
    }

    private func launch(_ itemId: String) {
        guard let item = state.items.first(where: { $0.id == itemId }) else { return }
        if Pins.isValid(item.id) {
            store?.recordLaunch(itemKey: item.id, kind: item.kind.rawValue, prefix: nil, atMs: Store.systemNowMs())
        }
        execute(item, Action(kind: .primary))
    }

    private func act(_ itemId: String, _ kind: ActionKind, token: String? = nil) {
        guard let item = state.items.first(where: { $0.id == itemId }) else { return }
        execute(item, Action(kind: kind, confirmToken: token))
    }

    private func execute(_ item: Item, _ action: Action) {
        let registry = self.registry
        let id = BarController.featureIds[item.source] ?? item.source
        Task { [weak self] in
            do {
                guard let feature = registry.get(id) else { throw FeatureError.unknown(item.source) }
                let outcome = try await feature.execute(item, action)
                self?.dispatch(.outcome(commandId: item.id, outcome))
            } catch {
                let message = (error as? CustomStringConvertible)?.description ?? "That did not work"
                self?.dispatch(.actionFailed(message: message))
            }
        }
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
        let url = paths.config
        Task.detached {
            do {
                try saved.save(to: url)
            } catch {
                fputs("flick: could not save the pins: \(error)\n", stderr)
            }
        }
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
