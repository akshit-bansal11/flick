import Foundation

/// A time of day, 24 hour.
public struct ClockTime: Equatable, Sendable {
    /// Hour, 0 to 23.
    public var hour: Int
    /// Minute, 0 to 59.
    public var minute: Int

    /// A time of day.
    public init(_ hour: Int, _ minute: Int) {
        self.hour = hour
        self.minute = minute
    }

    /// `HH:MM`.
    public var text: String { String(format: "%02d:%02d", hour, minute) }
}

extension CivilDate {
    /// `YYYY-MM-DD`.
    public var iso: String { String(format: "%04d-%02d-%02d", year, month, day) }
}

/// Which keyword started the input.
public enum CaptureKind: Equatable, Sendable {
    /// `log ...`: an entry, usually with an amount.
    case log
    /// `note ...`: raw text.
    case note
    /// `todo ...`: a task.
    case todo
}

/// One captured entry (`crates/features/src/capture/parse.rs`). Parsing is local and pure.
public struct CaptureParsed: Equatable, Sendable {
    /// Keyword used.
    public var kind: CaptureKind
    /// The text without the recognised fields (raw text for notes and todos).
    public var text = ""
    /// First amount found (`250`, `$12.50`, `1.5k`).
    public var amount: Double?
    /// `#tags`, lowercase, without the `#`.
    public var tags: [String] = []
    /// Date word or ISO date.
    public var date: CivilDate?
    /// `HH:MM`.
    public var time: ClockTime?

    /// An empty entry of `kind`.
    public init(kind: CaptureKind) {
        self.kind = kind
    }
}

/// Parser of capture input: `log 250 lunch #food yesterday 12:30`, `note ...`, `todo ...`.
public enum CaptureParse {
    /// Splits the leading keyword from the rest. `nil` when the text is not a capture. "log" is too short to fuzz
    /// ("logs" would collide), so only note and todo accept a typo.
    public static func splitKeyword(_ text: String) -> (kind: CaptureKind, rest: String)? {
        let trimmed = String(text.drop(while: \.isWhitespace))
        guard let split = trimmed.firstIndex(where: \.isWhitespace) else { return nil }
        let head = trimmed[..<split].lowercased()
        let rest = String(trimmed[split...]).trimmingCharacters(in: .whitespacesAndNewlines)
        switch head {
        case "log": return (.log, rest)
        case "note": return (.note, rest)
        case "todo": return (.todo, rest)
        default:
            switch FuzzyPick.pick(head, ["note", "todo"]) {
            case "note": return (.note, rest)
            case "todo": return (.todo, rest)
            default: return nil
            }
        }
    }

    private static func amount(_ token: Substring) -> Double? {
        let stripped = token.drop(while: { "\u{20b9}$\u{20ac}\u{a3}".contains($0) })
        var number = stripped
        var multiplier = 1.0
        if let last = stripped.last, last == "k" || last == "K" {
            number = stripped.dropLast()
            multiplier = 1000
        }
        guard !number.isEmpty, number.allSatisfy({ $0.isASCII && ($0.isNumber || $0 == ".") }) else { return nil }
        return Double(number).map { $0 * multiplier }
    }

    private static func numbers(_ token: Substring, separator: Character) -> [Int]? {
        let parts = token.split(separator: separator, omittingEmptySubsequences: false)
        let values = parts.map { (part: Substring) -> Int? in
            part.isEmpty || !part.allSatisfy({ $0.isASCII && $0.isNumber }) ? nil : Int(part)
        }
        return values.contains { $0 == nil } ? nil : values.compactMap { $0 }
    }

    private static func date(_ token: Substring, today: CivilDate) -> CivilDate? {
        switch token.lowercased() {
        case "today": return today
        case "yesterday": return today.adding(days: -1)
        case "tomorrow": return today.adding(days: 1)
        default: break
        }
        guard let parts = numbers(token, separator: "-"), parts.count == 3 else { return nil }
        let (year, month, day) = (parts[0], parts[1], parts[2])
        guard (0...9999).contains(year), (1...12).contains(month), day >= 1,
            day <= CivilDate.lastDay(year: year, month: month).day
        else { return nil }
        return CivilDate(year, month, day)
    }

    private static func time(_ token: Substring) -> ClockTime? {
        guard token.contains(":"), let parts = numbers(token, separator: ":"), parts.count == 2,
            (0...23).contains(parts[0]), (0...59).contains(parts[1])
        else { return nil }
        return ClockTime(parts[0], parts[1])
    }

    private static func tag(_ token: Substring) -> String? {
        guard token.first == "#" else { return nil }
        let body = token.dropFirst()
        guard !body.isEmpty, body.allSatisfy({ $0.isLetter || $0.isNumber || $0 == "_" || $0 == "-" }) else {
            return nil
        }
        return body.lowercased()
    }

    /// Parses the text after the keyword. `today` is passed in so tests are stable.
    public static func parse(_ kind: CaptureKind, _ rest: String, today: CivilDate) -> CaptureParsed {
        var parsed = CaptureParsed(kind: kind)
        let tokens = rest.split(whereSeparator: \.isWhitespace)
        if kind != .log {
            parsed.text = rest.trimmingCharacters(in: .whitespacesAndNewlines)
            parsed.tags = tokens.compactMap(tag)
            return parsed
        }
        var words: [Substring] = []
        for token in tokens {
            if let found = tag(token) {
                parsed.tags.append(found)
            } else if parsed.amount == nil, let found = amount(token) {
                parsed.amount = found
            } else if parsed.date == nil, let found = date(token, today: today) {
                parsed.date = found
            } else if parsed.time == nil, let found = time(token) {
                parsed.time = found
            } else {
                words.append(token)
            }
        }
        parsed.text = words.joined(separator: " ")
        return parsed
    }
}

extension CaptureParsed {
    private static func formatAmount(_ value: Double) -> String {
        value == value.rounded(.towardZero) ? String(format: "%.0f", value) : String(format: "%.2f", value)
    }

    /// Short preview for the row subtitle.
    public var preview: String {
        var parts: [String] = []
        if let amount {
            parts.append(CaptureParsed.formatAmount(amount))
        }
        if !text.isEmpty {
            parts.append(text)
        }
        parts += tags.map { "#\($0)" }
        if let date {
            parts.append(date.iso)
        }
        return parts.joined(separator: " \u{b7} ")
    }

    /// The `fields` object sent to a webhook.
    public var fields: JSONValue {
        let name: String
        switch kind {
        case .log: name = "log"
        case .note: name = "note"
        case .todo: name = "todo"
        }
        return .object([
            "kind": .string(name),
            "amount": amount.map { JSONValue.number($0) } ?? JSONValue.null,
            "tags": .array(tags.map { .string($0) }),
            "date": date.map { JSONValue.string($0.iso) } ?? JSONValue.null,
            "time": time.map { JSONValue.string($0.text) } ?? JSONValue.null,
        ])
    }

    /// The Markdown line to append, given the current time for entries without one.
    public func line(now: ClockTime) -> String {
        let flat = text.replacingOccurrences(of: "\r", with: " ").replacingOccurrences(of: "\n", with: " ")
        var out = kind == .todo ? "- [ ] \(flat)" : "- \((time ?? now).text) \(flat)"
        if let amount {
            out += " (\(CaptureParsed.formatAmount(amount)))"
        }
        if kind == .log {
            for tag in tags {
                out += " #\(tag)"
            }
        }
        return out
    }
}
