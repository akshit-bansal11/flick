import Foundation

/// Expanded snippet text and where the caret goes.
public struct SnippetExpansion: Equatable, Sendable {
    /// Text to paste.
    public var text: String
    /// The part of `text` after `{cursor}`; empty when there was none.
    public var tail: String

    /// Left presses after the paste to reach `{cursor}`. Windows counts Unicode scalars (an emoji is one press there,
    /// a ZWJ sequence still several); on the Mac Left moves by grapheme cluster, so this counts characters.
    public var caretBack: Int { tail.count }
}

/// Placeholder expansion (`crates/features/src/snippets/expand.rs`).
public enum SnippetExpand {
    /// True when `template` contains `{clipboard}`, so the caller knows to read the clipboard.
    public static func needsClipboard(_ template: String) -> Bool {
        template.contains("{clipboard}")
    }

    /// Expands `{date}` (YYYY-MM-DD), `{time}` (HH:MM), `{clipboard}` and `{cursor}`, with `now` read in `zone`.
    /// The first `{cursor}` marks the caret; later ones are removed. Unknown `{x}` stays literal. Text inserted for a
    /// placeholder is never expanded again. Works on Unicode scalars, as the Rust code works on `char` boundaries.
    public static func expand(_ template: String, now: Date, zone: TimeZone, clipboard: String?) -> SnippetExpansion {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = zone
        let parts = calendar.dateComponents([.year, .month, .day, .hour, .minute], from: now)
        let date = String(format: "%04d-%02d-%02d", parts.year ?? 0, parts.month ?? 0, parts.day ?? 0)
        let time = String(format: "%02d:%02d", parts.hour ?? 0, parts.minute ?? 0)
        let scalars = Array(template.unicodeScalars)
        var out = String.UnicodeScalarView()
        var caret: Int?
        var at = 0
        while let open = scalars[at...].firstIndex(of: "{") {
            out.append(contentsOf: scalars[at..<open])
            at = open
            guard let close = scalars[open...].firstIndex(of: "}") else { break }
            switch String(String.UnicodeScalarView(scalars[(open + 1)..<close])) {
            case "date": out.append(contentsOf: date.unicodeScalars)
            case "time": out.append(contentsOf: time.unicodeScalars)
            case "clipboard": out.append(contentsOf: (clipboard ?? "").unicodeScalars)
            case "cursor": caret = caret ?? out.count
            default:
                out.append("{")
                at = open + 1
                continue
            }
            at = close + 1
        }
        out.append(contentsOf: scalars[at...])
        let tail = caret.map { String(String.UnicodeScalarView(Array(out)[$0...])) } ?? ""
        return SnippetExpansion(text: String(out), tail: tail)
    }
}
