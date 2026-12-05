import Foundation

/// Where a typed query matches a row title, for the accent-coloured match mark.
public enum Highlight {
    /// The first case- and diacritic-insensitive occurrence of `query` in `title`; `nil` for an empty query
    /// or no match. The Windows bar highlights per matched character; this is the Mac stand-in until the
    /// matcher lands (2.3).
    public static func range(of query: String, in title: String) -> Range<String.Index>? {
        let needle = query.trimmingCharacters(in: .whitespaces)
        guard !needle.isEmpty else { return nil }
        return title.range(of: needle, options: [.caseInsensitive, .diacriticInsensitive])
    }
}
