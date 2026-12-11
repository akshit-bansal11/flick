import Foundation

/// Reads the text on the clipboard. The app reads `NSPasteboard`; tests pass a fake.
public protocol ClipboardText: Sendable {
    /// The plain text on the clipboard, if any.
    func read() -> String?
}

/// Saved text snippets after `;` (`crates/features/src/snippets/mod.rs`). Enter pastes the expanded text into the
/// window behind the bar and moves the caret to `{cursor}`. The list lives in `snippets.toml` beside config.toml;
/// edits made outside the app are picked up on the next search (modification date check in `prepare`). Row ids are
/// list positions (`snip:3`), never snippet text; the clipboard is read only when a chosen snippet has
/// `{clipboard}`.
public final class SnippetsFeature: Feature, @unchecked Sendable {
    /// Rows shown at most.
    static let limit = 16
    /// Longest subtitle, in Unicode scalars.
    static let subtitleLength = 80

    private struct State {
        /// Set while running.
        var running = false
        var list: [Snippet] = []
        /// Name and keywords of each snippet, prepared for matching when the list is read.
        var keys: [[KeywordMatch.Prepared]] = []
        /// Modification date of the file the list was read from (or failed to be read from).
        var stamp: Date?
    }

    private let file: URL
    private let clipboard: ClipboardText
    private let clock: UnixClock
    private let zone: TimeZone
    private let state = Locked(State())

    /// The feature reading `file`, the clipboard through `clipboard`, the time from `clock` shown in `timeZone`.
    public init(
        file: URL, clipboard: ClipboardText, clock: UnixClock = SystemUnixClock(), timeZone: TimeZone = .current
    ) {
        self.file = file
        self.clipboard = clipboard
        self.clock = clock
        zone = timeZone
    }

    /// `snippets`.
    public let id = "snippets"
    /// Name on the Features page.
    public let title = "Snippets"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "After `;`: paste saved text with the date, time, clipboard or a caret position filled in."
    /// On by default.
    public let defaultEnabled = true
    /// Snippets only.
    public let modes: [SearchMode] = [.snippets]
    /// No options; the list is its own file.
    public let settingsSchema = SettingsSchema()

    private func modified() -> Date? {
        (try? FileManager.default.attributesOfItem(atPath: file.path)[.modificationDate]) as? Date
    }

    /// Reads the file (writing the examples when it is missing). A file that does not parse keeps the previous
    /// list; its date is remembered so it is not read again on every keystroke.
    private func reload() {
        let list = try? SnippetFile.loadOrCreate(file)
        let keys = list?.map { ([$0.name] + $0.keywords).map(KeywordMatch.Prepared.init) }
        let stamp = modified()
        state.withLock { state in
            // `stop` may have run while the file was read.
            guard state.running else { return }
            if let list, let keys {
                state.list = list
                state.keys = keys
            }
            state.stamp = stamp
        }
    }

    public func start(_ ctx: FeatureCtx) throws {
        state.withLock { $0 = State(running: true) }
        reload()
    }

    public func stop() {
        state.withLock { $0 = State() }
    }

    public func prepare(_ input: Input) async {
        let (running, known) = state.withLock { ($0.running, $0.stamp) }
        guard running, let now = modified(), now != known else { return }
        reload()
    }

    /// The first line of `text`, at most `subtitleLength` scalars.
    static func subtitle(_ text: String) -> String {
        let first = text.split(separator: "\n", maxSplits: 1, omittingEmptySubsequences: false).first ?? ""
        return String(String.UnicodeScalarView(first.unicodeScalars.prefix(subtitleLength)))
    }

    private static func item(_ index: Int, _ snippet: Snippet, _ score: Float) -> Item {
        Item(
            id: "snip:\(index)", kind: .snippet, title: snippet.name, subtitle: subtitle(snippet.text), score: score,
            source: "snippets", actions: [.primary], payload: .object(["text": .string(snippet.text)]))
    }

    public func query(_ input: Input) -> [Item] {
        let (list, keys) = state.withLock { ($0.list, $0.keys) }
        let typed = KeywordMatch.Typed(input.text)
        if typed.scalars.isEmpty {
            return list.prefix(SnippetsFeature.limit).enumerated().map {
                SnippetsFeature.item($0.offset, $0.element, 1000 - Float($0.offset))
            }
        }
        var hits: [(index: Int, score: Float)] = []
        for (index, prepared) in keys.enumerated() {
            var best: Float?
            for key in prepared {
                if let score = KeywordMatch.score(typed, key), score > (best ?? 0) {
                    best = score
                }
            }
            if let best {
                hits.append((index, best))
            }
        }
        hits.sort { $0.score != $1.score ? $0.score > $1.score : $0.index < $1.index }
        return hits.prefix(SnippetsFeature.limit).map { SnippetsFeature.item($0.index, list[$0.index], $0.score) }
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .primary else { throw FeatureError.other("unsupported action") }
        guard let template = item.payload.string("text") else { throw FeatureError.other("no snippet text") }
        let clip = SnippetExpand.needsClipboard(template) ? clipboard.read() : nil
        let now = Date(timeIntervalSince1970: Double(clock.unixMs()) / 1000)
        let expanded = SnippetExpand.expand(template, now: now, zone: zone, clipboard: clip)
        return .paste(text: expanded.text, caretBack: expanded.caretBack)
    }
}
