import Foundation

/// One saved snippet (`Snippet` of `crates/features/src/snippets/file.rs`).
public struct Snippet: Equatable, Sendable {
    /// Name shown in the list.
    public var name: String
    /// Template text; see `SnippetExpand`.
    public var text: String
    /// Extra search words.
    public var keywords: [String]

    /// A snippet with these values.
    public init(name: String, text: String, keywords: [String] = []) {
        self.name = name
        self.text = text
        self.keywords = keywords
    }
}

/// The `snippets.toml` file beside config.toml: tolerant parse, atomic write, first-run examples.
public enum SnippetFile {
    /// Most snippets kept.
    public static let maxSnippets = 500

    /// Examples written on first start.
    public static let examples = [
        Snippet(name: "Today's date", text: "{date}", keywords: ["date", "today"]),
        Snippet(name: "Email sign-off", text: "Best regards,\n{cursor}", keywords: ["signature", "regards"]),
    ]

    /// Parses file text. Entries without a name or text, or with keywords that are not a list of text, are skipped;
    /// the second value counts them. Only text that is not TOML at all is an error.
    public static func parse(_ text: String) throws -> (list: [Snippet], skipped: Int) {
        guard let entries = try TomlParser.parse(text)["snippet"]?.array else { return ([], 0) }
        var list: [Snippet] = []
        var skipped = 0
        for entry in entries {
            guard let table = entry.table, let name = table["name"]?.string, let body = table["text"]?.string,
                !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, list.count < maxSnippets
            else {
                skipped += 1
                continue
            }
            var keywords: [String] = []
            if let value = table["keywords"] {
                guard let words = value.array?.compactMap(\.string), words.count == value.array?.count else {
                    skipped += 1
                    continue
                }
                keywords = words
            }
            list.append(Snippet(name: name, text: body, keywords: keywords))
        }
        return (list, skipped)
    }

    /// The file text of `list`; empty keyword lists are left out.
    public static func serialize(_ list: [Snippet]) -> String {
        let entries = list.map { snippet -> TomlValue in
            var table = TomlTable(["name": .string(snippet.name), "text": .string(snippet.text)])
            if !snippet.keywords.isEmpty {
                table["keywords"] = .array(snippet.keywords.map { .string($0) })
            }
            return .table(table)
        }
        return TomlWriter.write(TomlTable(["snippet": .array(entries)]))
    }

    /// Reads the file; writes the examples first when it does not exist. A file that is not TOML throws, so the
    /// caller keeps its previous list.
    public static func loadOrCreate(_ url: URL) throws -> [Snippet] {
        guard FileManager.default.fileExists(atPath: url.path) else {
            try AtomicFile.write(Data(serialize(examples).utf8), to: url)
            return examples
        }
        return try parse(String(contentsOf: url, encoding: .utf8)).list
    }
}
