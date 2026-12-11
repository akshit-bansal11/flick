import Foundation

/// Kind of secret that was recognised.
public enum SecretKind: Equatable, Sendable {
    /// Anthropic `sk-ant-` key.
    case anthropic
    /// OpenAI-style `sk-` key.
    case openAi
    /// GitHub token.
    case gitHub
    /// AWS access key id.
    case aws
    /// Slack token.
    case slack
    /// Google API key.
    case google
    /// `Bearer` authorization token.
    case bearer
    /// JSON web token.
    case jwt
    /// PEM private key header.
    case privateKey
    /// Long high-entropy token.
    case generic
}

/// The secret detector of `crates/launcher-core/src/detect.rs`. Key patterns start at a word boundary, so a key
/// glued to a letter or digit (`risk-assessment`) is ignored. 40-character hex strings (git SHAs) are not secrets.
public enum SecretDetector {
    private static let sources: [(SecretKind, String)] = [
        (.anthropic, #"\bsk-ant-[A-Za-z0-9_-]{8,}"#),
        (.openAi, #"\bsk-(?:proj-)?[A-Za-z0-9_-]{20,}"#),
        (.gitHub, #"\b(?:gh[pos]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})"#),
        (.aws, #"\bAKIA[0-9A-Z]{16}\b"#),
        (.slack, #"\bxox[abprs]-[A-Za-z0-9-]{10,}"#),
        (.google, #"\bAIza[0-9A-Za-z_-]{35}"#),
        (.bearer, #"\b(?i:bearer)\s+[A-Za-z0-9._~+/=-]{16,}"#),
        (.jwt, #"eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}"#),
        (.privateKey, #"-----BEGIN [A-Z ]*PRIVATE KEY-----"#),
    ]

    /// The compiled key patterns; the log redactor masks what they match.
    static let patterns: [(SecretKind, NSRegularExpression)] = sources.compactMap { source in
        (try? NSRegularExpression(pattern: source.1)).map { (source.0, $0) }
    }

    /// Number of compiled patterns; a test pins that every pattern compiled.
    static var compiledCount: Int { patterns.count }

    /// Number of patterns written; equals `compiledCount` when every one compiled.
    static var sourceCount: Int { sources.count }

    private static func entropy(_ word: [UInt8]) -> Double {
        var counts = [Int](repeating: 0, count: 256)
        for byte in word {
            counts[Int(byte)] += 1
        }
        let total = Double(word.count)
        return counts.filter { $0 > 0 }.reduce(0.0) { sum, count in
            let share = Double(count) / total
            return sum - share * log2(share)
        }
    }

    private static func isWordByte(_ byte: UInt8) -> Bool {
        (byte >= 48 && byte <= 57) || (byte >= 65 && byte <= 90) || (byte >= 97 && byte <= 122)
            || "_-+/=".utf8.contains(byte)
    }

    private static func generic(_ text: String) -> Bool {
        for word in text.utf8.split(whereSeparator: { !isWordByte($0) }) where word.count >= 32 {
            let bytes = Array(word)
            let letters = bytes.contains { ($0 >= 65 && $0 <= 90) || ($0 >= 97 && $0 <= 122) }
            let digits = bytes.contains { $0 >= 48 && $0 <= 57 }
            if letters && digits && entropy(bytes) >= 4.0 {
                return true
            }
        }
        return false
    }

    /// The kind of secret `text` appears to contain, if any.
    public static func looksSecret(_ text: String) -> SecretKind? {
        let whole = NSRange(text.startIndex..., in: text)
        for (kind, regex) in patterns where regex.firstMatch(in: text, range: whole) != nil {
            return kind
        }
        return generic(text) ? .generic : nil
    }
}
