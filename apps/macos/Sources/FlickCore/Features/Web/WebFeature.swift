import Foundation

/// Web shortcuts: `<keyword> <text>` opens a URL template with `{q}` filled in (`crates/features/src/web/mod.rs`).
/// A bare keyword yields a hint row with no actions, so a half-typed shortcut never launches a browser.
public final class WebFeature: Feature, @unchecked Sendable {
    private let opener: Opener
    private let shortcuts = Locked(WebShortcuts.standard)

    /// The feature opening links through `opener`.
    public init(opener: Opener) {
        self.opener = opener
    }

    /// `web`.
    public let id = "web"
    /// Name on the Features page.
    public let title = "Web shortcuts"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "A keyword plus text opens a URL template with {q}."
    /// On by default.
    public let defaultEnabled = true
    /// Commands.
    public let modes: [SearchMode] = [.command]

    public var settingsSchema: SettingsSchema {
        let rows: [JSONValue] = WebShortcuts.defaults.map {
            .object(["keyword": .string($0.keyword), "title": .string($0.title), "url": .string($0.url)])
        }
        return SettingsSchema(fields: [
            Field(
                key: "shortcuts", label: "Shortcuts",
                help: "Keyword, title and an http(s) URL containing {q}. Order is kept.",
                kind: .keyedList(columns: [
                    Column(key: "keyword", label: "Keyword"), Column(key: "title", label: "Title"),
                    Column(key: "url", label: "URL"),
                ]), defaultValue: .array(rows), restart: true)
        ])
    }

    public func start(_ ctx: FeatureCtx) throws {
        let options = ctx.options(id)
        try SchemaCheck.validate(settingsSchema, options)
        let loaded = try WebShortcuts.load(options)
        shortcuts.withLock { $0 = loaded }
    }

    public func stop() {
        shortcuts.withLock { $0 = WebShortcuts.standard }
    }

    public func query(_ input: Input) -> [Item] {
        guard input.mode == .command else { return [] }
        return shortcuts.withLock { $0.rows(for: input.text) }
    }

    /// The row `query` builds for `<first keyword> <text>`, with id `web:fallback`; `nil` for blank text or no
    /// shortcuts. The plain-text "Search <title>" row of the Open list.
    public func fallbackItem(_ text: String) -> Item? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, let first = shortcuts.withLock({ $0.list.first }) else { return nil }
        let probe = shortcuts.withLock { $0.rows(for: "\(first.keyword) \(trimmed)") }
        guard var item = probe.first else { return nil }
        item.id = "web:fallback"
        return item
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .primary else { throw FeatureError.other("unsupported action") }
        guard let url = item.payload.string("url"), url.hasPrefix("http://") || url.hasPrefix("https://") else {
            throw FeatureError.other("item has no URL")
        }
        // The error never carries the URL: it holds the user's search text.
        do {
            try opener.open(url: url)
        } catch {
            throw FeatureError.other("Could not open that link")
        }
        return .hideLauncher
    }
}
