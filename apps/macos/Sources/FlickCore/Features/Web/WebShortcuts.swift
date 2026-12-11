import Foundation

/// One validated web shortcut.
struct WebShortcut: Equatable, Sendable {
    var keyword: String
    var title: String
    var url: String
    var host: String
}

/// The validated shortcuts of `[features.web]`.
struct WebShortcuts: Sendable {
    /// Built-in shortcuts: keyword, title, URL template.
    static let defaults: [(keyword: String, title: String, url: String)] = [
        ("g", "Google", "https://www.google.com/search?q={q}"),
        ("yt", "YouTube", "https://www.youtube.com/results?search_query={q}"),
        ("gh", "GitHub", "https://github.com/search?q={q}"),
        ("amz", "Amazon", "https://www.amazon.in/s?k={q}"),
        ("maps", "Google Maps", "https://www.google.com/maps/search/{q}"),
        ("wiki", "Wikipedia", "https://en.wikipedia.org/w/index.php?search={q}"),
    ]

    /// Everything except RFC 3986 unreserved characters is escaped; spaces become `%20`.
    static let queryAllowed = CharacterSet(
        charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.~")

    private(set) var list: [WebShortcut] = []
    private var byKeyword: [String: Int] = [:]

    /// Percent-encodes `text` for a `{q}` slot.
    static func encode(_ text: String) -> String {
        text.addingPercentEncoding(withAllowedCharacters: queryAllowed) ?? ""
    }

    /// The text between `://` and the next `/`, `?` or `#`.
    static func host(of url: String) -> String {
        var rest = Substring(url)
        if let scheme = url.range(of: "://") {
            rest = url[scheme.upperBound...]
        }
        return String(rest.prefix { !"/?#".contains($0) })
    }

    /// The defaults, which pass validation (a test pins that).
    static var standard: WebShortcuts {
        (try? WebShortcuts(rows: defaults)) ?? WebShortcuts()
    }

    private init() {}

    /// Validates rows of keyword, title, URL.
    init(rows: [(keyword: String, title: String, url: String)]) throws {
        for row in rows {
            let key = row.keyword.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            if key.isEmpty || key.contains(where: \.isWhitespace) {
                throw FeatureError.options("shortcuts: keyword \"\(row.keyword)\" must be non-empty, no spaces")
            }
            if byKeyword[key] != nil {
                throw FeatureError.options("shortcuts: duplicate keyword \"\(key)\"")
            }
            let url = row.url.trimmingCharacters(in: .whitespacesAndNewlines)
            let lower = url.lowercased()
            guard lower.hasPrefix("http://") || lower.hasPrefix("https://"), url.contains("{q}") else {
                throw FeatureError.options("shortcuts: url for \"\(key)\" must be http(s) and contain {q}")
            }
            // The scheme is stored lowercase so `execute`, which accepts only lowercase http(s), opens an
            // `HTTPS://` template too. The scheme is ASCII, so the offset is the same in both strings.
            let schemeEnd = lower.range(of: "://")?.lowerBound ?? lower.startIndex
            let schemeLength = lower.distance(from: lower.startIndex, to: schemeEnd)
            let fixed = String(lower.prefix(schemeLength)) + String(url.dropFirst(schemeLength))
            let title = row.title.trimmingCharacters(in: .whitespacesAndNewlines)
            byKeyword[key] = list.count
            let host = WebShortcuts.host(of: fixed)
            list.append(WebShortcut(keyword: key, title: title.isEmpty ? key : title, url: fixed, host: host))
        }
    }

    /// Reads `shortcuts`; absent means defaults, present replaces them.
    static func load(_ options: TomlTable) throws -> WebShortcuts {
        guard let rows = options["shortcuts"]?.array else { return standard }
        let parsed = rows.compactMap(\.table).map { table in
            (
                keyword: table["keyword"]?.string ?? "", title: table["title"]?.string ?? "",
                url: table["url"]?.string ?? ""
            )
        }
        return try WebShortcuts(rows: parsed)
    }

    /// The row for `<keyword> <text>`; `nil` when the first word is no keyword.
    func rows(for text: String) -> [Item] {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let split = trimmed.firstIndex(where: \.isWhitespace)
        let word = String(split.map { trimmed[..<$0] } ?? trimmed[...])
        let rest = split.map { String(trimmed[$0...]).trimmingCharacters(in: .whitespacesAndNewlines) } ?? ""
        let lower = word.lowercased()
        let found = byKeyword[lower] ?? fuzzyIndex(lower)
        guard let at = found else { return [] }
        let shortcut = list[at]
        let title = rest.isEmpty ? "Type to search \(shortcut.title)…" : "Search \(shortcut.title) for “\(rest)”"
        let actions: [ActionKind] = rest.isEmpty ? [] : [.primary]
        let url = rest.isEmpty ? "" : shortcut.url.replacingOccurrences(of: "{q}", with: WebShortcuts.encode(rest))
        return [
            Item(
                id: "web:\(shortcut.keyword)", kind: .command, title: title, subtitle: shortcut.host, score: 1.0,
                source: "web", actions: actions, payload: .object(["url": .string(url)]))
        ]
    }

    /// Typo: keywords of 4+ characters only; short ones would match too much.
    private func fuzzyIndex(_ word: String) -> Int? {
        let long = list.map(\.keyword).filter { $0.count >= 4 }
        return FuzzyPick.pick(word, long).flatMap { byKeyword[$0] }
    }
}
