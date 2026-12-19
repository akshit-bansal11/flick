import Foundation

/// The modes whose one-time prefix hint was shown, kept in `Paths.prefixHints` as mode ids separated by commas.
/// Losing the file only shows a hint again.
public enum PrefixHints {
    /// One queue for every write, so the latest list is the one that stays and no keystroke waits on the disk.
    private static let writes = DispatchQueue(label: "flick.prefix-hints")

    /// The modes named in `text`; unknown names are ignored.
    public static func parse(_ text: String) -> [Mode] {
        var seen: [Mode] = []
        for id in text.split(separator: ",") {
            if let mode = Mode(rawValue: id.trimmingCharacters(in: .whitespacesAndNewlines)), !seen.contains(mode) {
                seen.append(mode)
            }
        }
        return seen
    }

    /// The modes shown before; none when the file is missing or cannot be read.
    public static func load(from url: URL) -> [Mode] {
        (try? String(contentsOf: url, encoding: .utf8)).map(parse) ?? []
    }

    /// Remembers the modes shown. A write that fails is dropped: the hint then shows again.
    public static func save(_ modes: [Mode], to url: URL) {
        let text = modes.map(\.rawValue).joined(separator: ",")
        writes.async { try? AtomicFile.write(Data(text.utf8), to: url) }
    }
}
