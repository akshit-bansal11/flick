import Foundation

/// The bundled emoji data (`Resources/emoji`), byte copies of `crates/features/data/{emoji,symbols}.tsv` guarded by
/// `vectors/data-hashes.txt`.
public enum EmojiData {
    /// File names, without the extension.
    public static let files = ["emoji", "symbols"]

    /// The bytes of one bundled file.
    public static func data(_ name: String) throws -> Data {
        guard let url = Bundle.module.url(forResource: name, withExtension: "tsv", subdirectory: "emoji") else {
            throw FeatureError.start(id: "emoji", reason: "\(name).tsv is missing from the app")
        }
        return try Data(contentsOf: url)
    }
}

/// Emoji and symbols after `:` (`crates/features/src/emoji/mod.rs`). Enter pastes the glyph into the window behind
/// the bar; Cmd+Shift+C copies it. The data is parsed in `start` and dropped in `stop`. Row ids are the code points
/// (`emoji:1F600`), never typed text; recently used glyphs live in memory only. Alt codes are hidden on the Mac.
public final class EmojiFeature: Feature, @unchecked Sendable {
    /// Rows shown at most.
    static let limit = 16
    /// Recently used glyphs kept.
    static let recentsKept = 8

    private struct State {
        var index: EmojiIndex?
        /// Hex ids, newest first.
        var recents: [String] = []
    }

    private let state = Locked(State())
    private let sources: @Sendable () throws -> [String]

    /// The feature reading the bundled data, or `sources` in tests.
    public init(sources: @escaping @Sendable () throws -> [String] = { try EmojiFeature.bundled() }) {
        self.sources = sources
    }

    /// The text of the bundled files.
    public static func bundled() throws -> [String] {
        try EmojiData.files.map { String(decoding: try EmojiData.data($0), as: UTF8.self) }
    }

    /// `emoji`.
    public let id = "emoji"
    /// Name on the Features page.
    public let title = "Emoji and symbols"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page (the Windows line without Alt codes, which the Mac does not have).
    public let summary = "After `:`: find emojis and symbols by name and paste them."
    /// On by default.
    public let defaultEnabled = true
    /// Emoji only.
    public let modes: [SearchMode] = [.emoji]
    /// No options.
    public let settingsSchema = SettingsSchema()

    public func start(_ ctx: FeatureCtx) throws {
        let index = EmojiIndex.parse(try sources())
        state.withLock { $0.index = index }
    }

    public func stop() {
        state.withLock { $0 = State() }
    }

    /// True while the parsed data is held.
    var isLoaded: Bool { state.withLock { $0.index != nil } }

    private static func item(_ index: EmojiIndex, _ row: EmojiRow, _ rank: Int) -> Item {
        Item(
            id: "emoji:\(row.hex)", kind: .symbol, title: "\(row.glyph) \(row.name)", subtitle: index.groupLabel(row),
            score: 1000 - Float(rank), source: "emoji", actions: [.primary, .copyResult],
            payload: .object(["value": .string(row.glyph)]))
    }

    public func query(_ input: Input) -> [Item] {
        let (index, recents) = state.withLock { ($0.index, $0.recents) }
        guard let index else { return [] }
        var rows: [EmojiRow]
        if input.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            rows = recents.compactMap(index.byHex)
            for row in index.smileys(EmojiFeature.limit) where rows.count < EmojiFeature.limit {
                if !rows.contains(where: { $0.hex == row.hex }) {
                    rows.append(row)
                }
            }
        } else {
            rows = index.search(input.text, limit: EmojiFeature.limit)
        }
        return rows.enumerated().map { EmojiFeature.item(index, $0.element, $0.offset) }
    }

    public func onChosen(_ input: Input, _ item: Item) {
        guard item.id.hasPrefix("emoji:") else { return }
        let hex = String(item.id.dropFirst("emoji:".count))
        state.withLock { state in
            state.recents.removeAll { $0 == hex }
            state.recents.insert(hex, at: 0)
            state.recents = Array(state.recents.prefix(EmojiFeature.recentsKept))
        }
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        switch action.kind {
        case .primary:
            guard let glyph = item.payload.string("value") else { throw FeatureError.other("no glyph") }
            return .paste(text: glyph, caretBack: 0)
        case .copyResult:
            return .copied
        default:
            throw FeatureError.other("unsupported action")
        }
    }
}
