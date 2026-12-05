import Foundation

/// Why a developer utility gave no value; the message is the row's title (`DevError` of `devutils/mod.rs`).
enum DevError: Error, Equatable, CustomStringConvertible {
    case base64
    case notText
    case time
    case json(String)

    var description: String {
        switch self {
        case .base64: return "not valid base64"
        case .notText: return "result is not UTF-8 text"
        case .time: return "not a timestamp or date"
        case .json(let message): return message
        }
    }
}

/// A parsed developer-utility command.
enum DevCommand: Equatable {
    case uuidV4
    case uuidV7
    case ulid
    case password(Int)
    case base64Encode(String)
    case base64Decode(String)
    case urlEncode(String)
    case urlDecode(String)
    case sha256(String)
    case sha512(String)
    case timestamp(String?)
    case json(String)

    /// Reads "uuid v7", "pw 32", "b64 enc text", "url dec text", "sha256 text", "ts [arg]", "json text".
    static func parse(_ text: String) -> DevCommand? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let (word, rest) = split(Substring(trimmed))
        let argument = rest.isEmpty ? nil : String(rest)
        switch word.lowercased() {
        case "uuid":
            switch rest.lowercased() {
            case "", "v4": return .uuidV4
            case "v7": return .uuidV7
            default: return nil
            }
        case "ulid":
            return rest.isEmpty ? .ulid : nil
        case "password", "pw":
            guard let argument else { return .password(DevPassword.defaultLength) }
            return UInt(argument).map { .password(Int(clamping: $0)) }
        case "b64", "base64", "url":
            let (operation, value) = split(rest)
            guard !value.isEmpty else { return nil }
            let url = word.lowercased() == "url"
            switch operation.lowercased() {
            case "enc", "encode": return url ? .urlEncode(String(value)) : .base64Encode(String(value))
            case "dec", "decode": return url ? .urlDecode(String(value)) : .base64Decode(String(value))
            default: return nil
            }
        case "sha256": return argument.map(DevCommand.sha256)
        case "sha512": return argument.map(DevCommand.sha512)
        case "ts", "timestamp": return .timestamp(argument)
        case "json": return argument.map(DevCommand.json)
        default: return nil
        }
    }

    /// Rust's `split_once(char::is_whitespace)` then `trim_start` on the rest.
    private static func split(_ text: Substring) -> (Substring, Substring) {
        guard let space = text.firstIndex(where: \.isWhitespace) else { return (text, "") }
        return (text[..<space], text[text.index(after: space)...].drop { $0.isWhitespace })
    }
}
