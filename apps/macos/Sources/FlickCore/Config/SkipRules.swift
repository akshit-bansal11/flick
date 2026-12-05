import Foundation

/// Exclusions a fresh config starts with, each removable in Settings. The Windows list, kept as written (the
/// config is shared); Mac scans compare these as patterns over `/` or `\` separated folder names.
public let defaultSkip = [
    "winsxs",
    "node_modules",
    "recent",
    "site-packages",
    #"target\*\deps"#,
    #"target\*\build"#,
    #"target\*\incremental"#,
]

/// Most entries `[apps] skip` may hold.
public let maxSkip = 200
/// Longest single skip entry, in characters.
public let maxSkipLength = 260

/// Why a skip entry or list was rejected. Never carries the entry text.
public enum SkipError: Error, Equatable {
    case empty
    case tooLong
    case control
    case parentDir
    case unc
    case badChar
    case malformed
    case onlyWildcards
    case wildcardWithDrive
    case tooMany
}

/// Skip list rules, a port of `validate_entry`, `validate_skip` and `sanitize_skip` in
/// `crates/launcher-core/src/config.rs`. `vectors/config.txt` pins the cases both sides must agree on.
public enum SkipRules {
    /// Validates and normalises one entry: trim, `/` to `\`, `e:` to `E:\`. Accepts a drive (`E:\`), a path under
    /// a drive (`E:\games`), or a pattern without a drive (`node_modules`, `*cache*`, `target\*\deps`) that
    /// matches any run of consecutive folder names. Entries are only ever compared to paths, never opened.
    public static func validateEntry(_ raw: String) throws -> String {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty {
            throw SkipError.empty
        }
        if trimmed.unicodeScalars.count > maxSkipLength {
            throw SkipError.tooLong
        }
        if trimmed.unicodeScalars.contains(where: { $0.properties.generalCategory == .control }) {
            throw SkipError.control
        }
        let path = trimmed.replacingOccurrences(of: "/", with: "\\")
        if path.hasPrefix("\\") {
            throw SkipError.unc
        }
        let scalars = Array(path.unicodeScalars)
        let hasDrive = scalars.count >= 2 && isAsciiLetter(scalars[0]) && scalars[1] == ":"
        if hasDrive && scalars.count > 2 && scalars[2] != "\\" {
            throw SkipError.badChar
        }
        let body = String(String.UnicodeScalarView(hasDrive ? scalars[2...] : scalars[...]))
        if body.unicodeScalars.contains(where: { ":<>\"|?".unicodeScalars.contains($0) }) {
            throw SkipError.badChar
        }
        let segments = try segments(of: body)
        if hasDrive && segments.contains(where: { $0.contains("*") }) {
            throw SkipError.wildcardWithDrive
        }
        if hasDrive {
            let letter = String(scalars[0]).uppercased()
            return "\(letter):\\" + segments.joined(separator: "\\")
        }
        if segments.allSatisfy({ segment in segment.allSatisfy { $0 == "*" } }) {
            throw SkipError.onlyWildcards
        }
        return segments.joined(separator: "\\")
    }

    /// Validates a skip list from the UI: every entry through `validateEntry`, then deduplicated
    /// case-insensitively. More than `maxSkip` entries is an error.
    public static func validate(_ entries: [String]) throws -> [String] {
        if entries.count > maxSkip {
            throw SkipError.tooMany
        }
        var seen = Set<String>()
        var out: [String] = []
        for raw in entries {
            let entry = try validateEntry(raw)
            if seen.insert(entry.lowercased()).inserted {
                out.append(entry)
            }
        }
        return out
    }

    /// Load-time cleanup of a hand-edited list: invalid entries are dropped (never a crash), duplicates removed,
    /// the list cut at `maxSkip`.
    public static func sanitize(_ entries: [String]) -> [String] {
        var seen = Set<String>()
        var out: [String] = []
        for raw in entries {
            guard let entry = try? validateEntry(raw) else { continue }
            if out.count < maxSkip && seen.insert(entry.lowercased()).inserted {
                out.append(entry)
            }
        }
        return out
    }

    private static func isAsciiLetter(_ scalar: Unicode.Scalar) -> Bool {
        (0x41...0x5A).contains(scalar.value) || (0x61...0x7A).contains(scalar.value)
    }

    private static func segments(of body: String) throws -> [String] {
        let trimmed = body.trimmingCharacters(in: CharacterSet(charactersIn: "\\"))
        if trimmed.isEmpty {
            return []
        }
        var out: [String] = []
        for segment in trimmed.split(separator: "\\", omittingEmptySubsequences: false) {
            switch segment {
            case "", ".": throw SkipError.malformed
            case "..": throw SkipError.parentDir
            default: out.append(String(segment))
            }
        }
        return out
    }
}
