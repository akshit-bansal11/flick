import Foundation

/// Why the ECB XML gave no rates (`RatesError` of `math/rates.rs`).
enum MathRatesError: Error, Equatable {
    /// Not well formed.
    case xml(String)
    /// No dated `Cube` or no rates inside it.
    case empty
}

/// A currency question: "250 usd in inr", "$20 in inr".
struct MathAsk: Equatable {
    var amount: Double
    var from: String
    var to: String
}

/// One day of ECB reference rates: units of each currency per euro (`math/rates.rs`).
struct MathRates: Equatable, Sendable {
    /// ECB daily reference rates, HTTPS only.
    static let url = "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml"

    /// ECB reference date, `YYYY-MM-DD`.
    var date: String
    /// Fetch time, Unix ms.
    var fetchedAt: Int64
    /// Currency code to units per EUR; always holds EUR = 1.
    var perEur: [String: Double]

    /// Parses the ECB daily XML.
    static func parse(_ xml: String, fetchedAt: Int64) throws -> MathRates {
        var date: String?
        var perEur: [String: Double] = [:]
        for attributes in try MathXml.elements(named: "Cube", in: xml) {
            if let time = attributes["time"] {
                date = time
            }
            if let currency = attributes["currency"], let rate = attributes["rate"].flatMap(Double.init), rate > 0,
                rate.isFinite
            {
                perEur[currency.uppercased()] = rate
            }
        }
        guard let date, !perEur.isEmpty else { throw MathRatesError.empty }
        perEur["EUR"] = 1
        return MathRates(date: date, fetchedAt: fetchedAt, perEur: perEur)
    }

    /// `amount` of `from` in `to`; `nil` for an unknown currency.
    func convert(_ amount: Double, from: String, to: String) -> Double? {
        guard let target = perEur[to], let source = perEur[from] else { return nil }
        return amount * target / source
    }

    /// Whole days since the fetch, 0 when `nowMs` is earlier.
    func ageDays(_ nowMs: Int64) -> Int64 {
        max(0, nowMs.subtractingReportingOverflow(fetchedAt).partialValue / 86_400_000)
    }

    /// A symbol, word or ISO code as a code with a rate.
    private func code(_ token: String) -> String? {
        let mapped: String
        switch token.lowercased() {
        case "$", "dollar", "dollars": mapped = "USD"
        case "\u{20ac}", "euro", "euros": mapped = "EUR"
        case "\u{20b9}", "rupee", "rupees": mapped = "INR"
        case "\u{a3}", "pound", "pounds": mapped = "GBP"
        case "\u{a5}", "yen": mapped = "JPY"
        default: mapped = token.uppercased()
        }
        return perEur[mapped] == nil ? nil : mapped
    }

    private static let query: NSRegularExpression? = {
        let symbol = "[$\u{20ac}\u{20b9}\u{a3}\u{a5}]"
        // A comma only groups thousands ("1,500"), so a decimal comma ("1,5") is not a number here.
        let number = #"(?:(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]+)?|\.[0-9]+)"#
        let pattern =
            #"^(?:(?<fs>"# + symbol + #")\s*)?(?<n>"# + number + #")(?:\s*(?<fw>\p{L}+|"# + symbol
            + #"))?\s+(?:in|to|as)\s+(?<to>\p{L}+|"# + symbol + ")$"
        return try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive])
    }()

    /// Parses "250 usd in inr", "$20 in inr", "₹500 to usd" against the known currencies.
    func ask(_ text: String) -> MathAsk? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let whole = NSRange(trimmed.startIndex..., in: trimmed)
        guard let regex = MathRates.query, let match = regex.firstMatch(in: trimmed, range: whole) else { return nil }
        func group(_ name: String) -> String? {
            let range = match.range(withName: name)
            guard range.location != NSNotFound, let bounds = Range(range, in: trimmed) else { return nil }
            return String(trimmed[bounds])
        }
        let symbol = group("fs")
        let word = group("fw")
        guard symbol == nil || word == nil, let typed = symbol ?? word, let target = group("to"),
            let number = group("n"), let amount = Double(number.replacingOccurrences(of: ",", with: "")),
            let from = code(typed), let to = code(target)
        else {
            return nil
        }
        return MathAsk(amount: amount, from: from, to: to)
    }

    /// Two decimals, four under 1: "1234.50 USD", "0.5000 INR".
    static func format(_ value: Double, _ code: String) -> String {
        String(format: Swift.abs(value) >= 1 ? "%.2f" : "%.4f", value) + " " + code
    }

    /// "rates from 3 days ago" once the fetch is over two days old, else the ECB date.
    func subtitle(_ typed: String, nowMs: Int64) -> String {
        let age = ageDays(nowMs)
        return age > 2 ? "\(typed) \u{b7} rates from \(age) days ago" : "\(typed) \u{b7} ECB rates \(date)"
    }
}

/// The few XML rules the ECB file needs: tags, quoted attributes, comments and declarations; end tags must match.
/// Entities in attribute values are not decoded (the ECB file has none).
enum MathXml {
    /// The attributes of every element whose local name is `name`, in document order.
    static func elements(named name: String, in xml: String) throws -> [[String: String]] {
        let text = Array(xml.unicodeScalars)
        var open: [String] = []
        var found: [[String: String]] = []
        var index = 0
        while index < text.count {
            guard text[index] == "<" else {
                index += 1
                continue
            }
            if starts(text, index, "<?") || starts(text, index, "<!--") || starts(text, index, "<!") {
                let close: String = starts(text, index, "<?") ? "?>" : starts(text, index, "<!--") ? "-->" : ">"
                guard let end = find(text, close, from: index + 2) else { throw MathRatesError.xml("unclosed markup") }
                index = end + close.unicodeScalars.count
                continue
            }
            guard let end = tagEnd(text, from: index + 1) else { throw MathRatesError.xml("unclosed tag") }
            var body = String(String.UnicodeScalarView(text[(index + 1)..<end]))
            index = end + 1
            if body.hasPrefix("/") {
                let closing = body.dropFirst().trimmingCharacters(in: .whitespaces)
                guard open.last == closing else { throw MathRatesError.xml("end tag \(closing) does not match") }
                open.removeLast()
                continue
            }
            let selfClosing = body.hasSuffix("/")
            if selfClosing {
                body.removeLast()
            }
            let (tag, attributes) = try element(body)
            if !selfClosing {
                open.append(tag)
            }
            if tag.split(separator: ":").last.map(String.init) == name {
                found.append(attributes)
            }
        }
        return found
    }

    private static func starts(_ text: [Unicode.Scalar], _ index: Int, _ prefix: String) -> Bool {
        let scalars = Array(prefix.unicodeScalars)
        return index + scalars.count <= text.count && Array(text[index..<(index + scalars.count)]) == scalars
    }

    private static func find(_ text: [Unicode.Scalar], _ needle: String, from start: Int) -> Int? {
        var index = start
        while index < text.count {
            if starts(text, index, needle) {
                return index
            }
            index += 1
        }
        return nil
    }

    /// The `>` closing a tag, skipping quoted attribute values.
    private static func tagEnd(_ text: [Unicode.Scalar], from start: Int) -> Int? {
        var quote: Unicode.Scalar?
        var index = start
        while index < text.count {
            let scalar = text[index]
            if let open = quote {
                if scalar == open {
                    quote = nil
                }
            } else if scalar == "\"" || scalar == "'" {
                quote = scalar
            } else if scalar == ">" {
                return index
            }
            index += 1
        }
        return nil
    }

    /// Tag name and attributes of a start tag's text.
    private static func element(_ body: String) throws -> (String, [String: String]) {
        var rest = Substring(body)
        let tag = rest.prefix { !$0.isWhitespace }
        guard !tag.isEmpty else { throw MathRatesError.xml("empty tag") }
        rest = rest.dropFirst(tag.count)
        var attributes: [String: String] = [:]
        while true {
            rest = rest.drop { $0.isWhitespace }
            if rest.isEmpty {
                return (String(tag), attributes)
            }
            let key = rest.prefix { $0 != "=" && !$0.isWhitespace }
            rest = rest.dropFirst(key.count).drop { $0.isWhitespace }
            guard !key.isEmpty, rest.first == "=" else { throw MathRatesError.xml("attribute without a value") }
            rest = rest.dropFirst().drop { $0.isWhitespace }
            guard let quote = rest.first, quote == "\"" || quote == "'" else {
                throw MathRatesError.xml("unquoted attribute")
            }
            rest = rest.dropFirst()
            guard let close = rest.firstIndex(of: quote) else { throw MathRatesError.xml("unclosed attribute") }
            attributes[String(key)] = String(rest[..<close])
            rest = rest[rest.index(after: close)...]
        }
    }
}
