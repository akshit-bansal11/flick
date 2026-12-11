import Foundation

/// Log redaction, as `crates/launcher-core/src/redact.rs` (ADR-011 rule 7): key-shaped text (the `SecretDetector`
/// patterns plus a whole PEM block) and every registered secret value become `[REDACTED]`. Matches are found on the
/// original text, merged when they overlap or touch, and masked once. Thread-safe.
public final class Redactor: @unchecked Sendable {
    /// What a match is replaced with.
    public static let mask = "[REDACTED]"
    /// Registered values shorter than this many UTF-8 bytes are ignored (too many false positives), as in Rust.
    public static let minSecretBytes = 8
    /// The process-wide redactor logs write through; the secret store registers every value it saves or reads.
    public static let global = Redactor()

    /// A PEM private key from its header through its END line, or to the end of the text when that line is missing.
    private static let pemBlock = try? NSRegularExpression(
        pattern: #"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----.*?(?:-----END [A-Z0-9 ]*PRIVATE KEY-----|\z)"#,
        options: [.dotMatchesLineSeparators])
    private static let patterns = SecretDetector.patterns.map(\.1) + [pemBlock].compactMap { $0 }

    /// Registered values as UTF-16 units, the unit `NSRegularExpression` ranges count in.
    private let literals = Locked<[[UInt16]]>([])

    /// A redactor with no registered values.
    public init() {}

    /// Number of compiled patterns; a test pins that the PEM pattern compiled.
    static var patternCount: Int { patterns.count }

    /// Registers a literal secret. Values under `minSecretBytes` bytes are ignored, and a value already registered
    /// is not added twice.
    public func register(_ value: String) {
        guard value.utf8.count >= Redactor.minSecretBytes else { return }
        let units = Array(value.utf16)
        literals.withLock { known in
            if !known.contains(units) {
                known.append(units)
            }
        }
    }

    /// Forgets every registered value, zeroing the copies.
    public func unregisterAll() {
        literals.withLock { known in
            for index in known.indices {
                known[index].withUnsafeMutableBytes { raw in
                    if let base = raw.baseAddress {
                        _ = memset_s(base, raw.count, 0, raw.count)
                    }
                }
            }
            known.removeAll()
        }
    }

    /// `text` with key patterns and registered secrets replaced by `mask`; the same string when nothing matched.
    public func redact(_ text: String) -> String {
        let units = Array(text.utf16)
        var ranges = literals.withLock { known in known.flatMap { Redactor.occurrences(of: $0, in: units) } }
        let whole = NSRange(location: 0, length: units.count)
        for pattern in Redactor.patterns {
            for match in pattern.matches(in: text, range: whole) {
                ranges.append((match.range.location, NSMaxRange(match.range)))
            }
        }
        guard !ranges.isEmpty else { return text }
        ranges.sort { $0.start != $1.start ? $0.start < $1.start : $0.end < $1.end }
        var merged: [(start: Int, end: Int)] = []
        for range in ranges {
            if let last = merged.last, range.start <= last.end {
                merged[merged.count - 1].end = max(last.end, range.end)
            } else {
                merged.append(range)
            }
        }
        let source = text as NSString
        var output = ""
        var position = 0
        for range in merged {
            output += source.substring(with: NSRange(location: position, length: range.start - position))
            output += Redactor.mask
            position = range.end
        }
        return output + source.substring(from: position)
    }

    /// Start and end of every non-overlapping occurrence of `needle` in `haystack`, left to right.
    private static func occurrences(of needle: [UInt16], in haystack: [UInt16]) -> [(start: Int, end: Int)] {
        guard !needle.isEmpty, needle.count <= haystack.count else { return [] }
        var found: [(start: Int, end: Int)] = []
        var index = 0
        while index + needle.count <= haystack.count {
            if haystack[index..<index + needle.count].elementsEqual(needle) {
                found.append((index, index + needle.count))
                index += needle.count
            } else {
                index += 1
            }
        }
        return found
    }
}
