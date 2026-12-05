import Foundation

/// Folders the file scan never enters. Entries use the syntax of `[apps] skip` (`SkipRules`): drive-less patterns
/// whose segments match any run of consecutive folder names (`node_modules`, `*cache*`, `target\*\deps`), `*`
/// standing for part of one name, matched ignoring case. Drive entries mean nothing on a Mac and are ignored.
/// Matching is linear in the length of the path and the pattern: no backtracking.
public struct SkipMatcher: Sendable {
    /// Folders a Mac scan leaves out whatever the config says, in the same syntax.
    public static let builtin = [
        "node_modules", ".git", "Library", "site-packages",
        #"target\*\deps"#, #"target\*\build"#, #"target\*\incremental"#,
    ]

    private let patterns: [[String]]
    private let longest: Int

    /// A matcher over `entries`. Unusable entries (empty, an empty segment, only `*`, a drive) are ignored, so an
    /// unvalidated list can neither crash nor exclude everything.
    public init(entries: [String]) {
        var compiled: [[String]] = []
        for raw in entries {
            let spelled = raw.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: "/", with: "\\")
            let entry = String(spelled.lowercased().reversed().drop(while: { $0 == "\\" }).reversed())
            let scalars = Array(entry.unicodeScalars)
            let drive = scalars.count >= 2 && scalars[1] == ":" && SkipMatcher.isLetter(scalars[0])
            if entry.isEmpty || drive {
                continue
            }
            let segments = entry.split(separator: "\\", omittingEmptySubsequences: false).map(String.init)
            if segments.contains(where: \.isEmpty) || segments.allSatisfy({ $0.allSatisfy { $0 == "*" } }) {
                continue
            }
            compiled.append(segments)
        }
        patterns = compiled
        longest = compiled.map(\.count).max() ?? 0
    }

    /// Whether the directory `name` inside `parents` (folder names from the root down) is excluded: a pattern
    /// matches its last folder names. Ancestors were already tested while walking down.
    public func excludes(parents: [String], name: String) -> Bool {
        if patterns.isEmpty {
            return false
        }
        var tail = parents.suffix(longest - 1).map { $0.lowercased() }
        tail.append(name.lowercased())
        return patterns.contains { pattern in
            pattern.count <= tail.count && zip(pattern.reversed(), tail.reversed()).allSatisfy(SkipMatcher.glob)
        }
    }

    private static func isLetter(_ scalar: Unicode.Scalar) -> Bool {
        (0x41...0x5A).contains(scalar.value) || (0x61...0x7A).contains(scalar.value)
    }

    /// Whether `text` matches `pattern`, where `*` matches any run of characters (both already lowercase).
    static func glob(_ pattern: String, _ text: String) -> Bool {
        var pieces = pattern.components(separatedBy: "*")
        let first = pieces.removeFirst()
        guard text.hasPrefix(first) else { return false }
        var rest = Substring(text.dropFirst(first.count))
        guard let last = pieces.popLast() else { return rest.isEmpty }
        for piece in pieces {
            guard let found = rest.range(of: piece) else { return false }
            rest = rest[found.upperBound...]
        }
        return rest.hasSuffix(last)
    }
}
