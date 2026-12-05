import Foundation

/// JSON re-indenting as `serde_json::to_string_pretty` does it: strict RFC 8259 input, object keys sorted
/// byte-wise (serde's `BTreeMap`), two-space indent, `"key": value`.
enum DevJson {
    private indirect enum Value {
        case null
        case bool(Bool)
        /// Already in serde's output form.
        case number(String)
        case string(String)
        case array([Value])
        case object([(String, Value)])
    }

    /// serde_json's recursion limit.
    private static let maxDepth = 128

    /// The pretty text of `text`, or `DevError.json` with a message when it is not valid JSON.
    static func format(_ text: String) throws -> String {
        var reader = Reader(bytes: Array(text.utf8))
        reader.skipSpace()
        let value = try reader.value(depth: 0)
        reader.skipSpace()
        guard reader.index == reader.bytes.count else { throw reader.error("trailing characters") }
        var out = ""
        write(value, indent: 0, into: &out)
        return out
    }

    private static func write(_ value: Value, indent: Int, into out: inout String) {
        let inner = String(repeating: "  ", count: indent + 1)
        let outer = String(repeating: "  ", count: indent)
        switch value {
        case .null: out += "null"
        case .bool(let flag): out += flag ? "true" : "false"
        case .number(let number): out += number
        case .string(let string): out += quoted(string)
        case .array(let items):
            guard !items.isEmpty else {
                out += "[]"
                return
            }
            out += "[\n"
            for (index, item) in items.enumerated() {
                out += inner
                write(item, indent: indent + 1, into: &out)
                out += index + 1 < items.count ? ",\n" : "\n"
            }
            out += outer + "]"
        case .object(let fields):
            guard !fields.isEmpty else {
                out += "{}"
                return
            }
            out += "{\n"
            for (index, field) in fields.enumerated() {
                out += inner + quoted(field.0) + ": "
                write(field.1, indent: indent + 1, into: &out)
                out += index + 1 < fields.count ? ",\n" : "\n"
            }
            out += outer + "}"
        }
    }

    /// serde_json's string escaping: `"`, `\`, the short control escapes, `\u00XX` for the other controls.
    private static func quoted(_ string: String) -> String {
        var out = "\""
        for scalar in string.unicodeScalars {
            switch scalar {
            case "\"": out += "\\\""
            case "\\": out += "\\\\"
            case "\n": out += "\\n"
            case "\r": out += "\\r"
            case "\t": out += "\\t"
            case "\u{08}": out += "\\b"
            case "\u{0C}": out += "\\f"
            default:
                if scalar.value < 0x20 {
                    out += String(format: "\\u%04x", scalar.value)
                } else {
                    out.unicodeScalars.append(scalar)
                }
            }
        }
        return out + "\""
    }

    private struct Reader {
        let bytes: [UInt8]
        var index = 0

        init(bytes: [UInt8]) {
            self.bytes = bytes
        }

        func error(_ message: String) -> DevError {
            .json("\(message) at byte \(index)")
        }

        private var current: UInt8? { index < bytes.count ? bytes[index] : nil }

        mutating func skipSpace() {
            while let byte = current, [0x20, 0x09, 0x0a, 0x0d].contains(byte) {
                index += 1
            }
        }

        private mutating func literal(_ word: String, _ value: Value) throws -> Value {
            let expected = Array(word.utf8)
            let end = index + expected.count
            guard end <= bytes.count, Array(bytes[index..<end]) == expected else {
                throw error("expected value")
            }
            index += expected.count
            return value
        }

        mutating func value(depth: Int) throws -> Value {
            guard let byte = current else { throw error("EOF while parsing a value") }
            switch byte {
            case UInt8(ascii: "n"): return try literal("null", .null)
            case UInt8(ascii: "t"): return try literal("true", .bool(true))
            case UInt8(ascii: "f"): return try literal("false", .bool(false))
            case UInt8(ascii: "\""): return .string(try string())
            case UInt8(ascii: "["), UInt8(ascii: "{"):
                guard depth < DevJson.maxDepth else { throw error("recursion limit exceeded") }
                if byte == UInt8(ascii: "[") {
                    return try array(depth: depth + 1)
                }
                return try object(depth: depth + 1)
            case UInt8(ascii: "-"), UInt8(ascii: "0")...UInt8(ascii: "9"): return .number(try number())
            default: throw error("expected value")
            }
        }

        private mutating func array(depth: Int) throws -> Value {
            index += 1
            var items: [Value] = []
            skipSpace()
            if current == UInt8(ascii: "]") {
                index += 1
                return .array(items)
            }
            while true {
                skipSpace()
                items.append(try value(depth: depth))
                skipSpace()
                switch current {
                case UInt8(ascii: ","): index += 1
                case UInt8(ascii: "]"):
                    index += 1
                    return .array(items)
                default: throw error("expected `,` or `]`")
                }
            }
        }

        private mutating func object(depth: Int) throws -> Value {
            index += 1
            var fields: [String: Value] = [:]
            skipSpace()
            if current == UInt8(ascii: "}") {
                index += 1
                return .object([])
            }
            while true {
                skipSpace()
                guard current == UInt8(ascii: "\"") else { throw error("key must be a string") }
                let key = try string()
                skipSpace()
                guard current == UInt8(ascii: ":") else { throw error("expected `:`") }
                index += 1
                skipSpace()
                fields[key] = try value(depth: depth)
                skipSpace()
                switch current {
                case UInt8(ascii: ","): index += 1
                case UInt8(ascii: "}"):
                    index += 1
                    let sorted = fields.sorted { $0.key.utf8.lexicographicallyPrecedes($1.key.utf8) }
                    return .object(sorted.map { ($0.key, $0.value) })
                default: throw error("expected `,` or `}`")
                }
            }
        }

        private mutating func hex4() throws -> UInt32 {
            guard index + 4 <= bytes.count else { throw error("EOF while parsing a string") }
            var value: UInt32 = 0
            for byte in bytes[index..<(index + 4)] {
                guard let digit = Character(Unicode.Scalar(byte)).hexDigitValue else { throw error("invalid escape") }
                value = value << 4 | UInt32(digit)
            }
            index += 4
            return value
        }

        private mutating func string() throws -> String {
            index += 1
            var out: [UInt8] = []
            while true {
                guard let byte = current else { throw error("EOF while parsing a string") }
                index += 1
                switch byte {
                case UInt8(ascii: "\""):
                    guard let text = String(bytes: out, encoding: .utf8) else { throw error("invalid unicode") }
                    return text
                case UInt8(ascii: "\\"):
                    guard let escape = current else { throw error("EOF while parsing a string") }
                    index += 1
                    let simple: [UInt8: String] = [
                        UInt8(ascii: "\""): "\"", UInt8(ascii: "\\"): "\\", UInt8(ascii: "/"): "/",
                        UInt8(ascii: "b"): "\u{08}", UInt8(ascii: "f"): "\u{0C}", UInt8(ascii: "n"): "\n",
                        UInt8(ascii: "r"): "\r", UInt8(ascii: "t"): "\t",
                    ]
                    if let text = simple[escape] {
                        out += Array(text.utf8)
                        continue
                    }
                    guard escape == UInt8(ascii: "u") else { throw error("invalid escape") }
                    var code = try hex4()
                    if (0xD800...0xDBFF).contains(code) {
                        let pair = index + 1 < bytes.count && current == UInt8(ascii: "\\")
                        guard pair, bytes[index + 1] == UInt8(ascii: "u") else {
                            throw error("lone leading surrogate")
                        }
                        index += 2
                        let low = try hex4()
                        guard (0xDC00...0xDFFF).contains(low) else { throw error("lone leading surrogate") }
                        code = 0x10000 + (code - 0xD800) << 10 + (low - 0xDC00)
                    } else if (0xDC00...0xDFFF).contains(code) {
                        throw error("lone trailing surrogate in hex escape")
                    }
                    guard let scalar = Unicode.Scalar(code) else { throw error("invalid escape") }
                    out += Array(String(scalar).utf8)
                default:
                    guard byte >= 0x20 else { throw error("control character found while parsing a string") }
                    out.append(byte)
                }
            }
        }

        /// A number token in serde's output form: integers as typed (when they fit 64 bits), others as a double.
        private mutating func number() throws -> String {
            let start = index
            if current == UInt8(ascii: "-") {
                index += 1
            }
            guard let first = current, (0x30...0x39).contains(first) else { throw error("invalid number") }
            index += 1
            if first != 0x30 {
                digits()
            }
            var integer = true
            if current == UInt8(ascii: ".") {
                integer = false
                index += 1
                guard digits() > 0 else { throw error("invalid number") }
            }
            if current == UInt8(ascii: "e") || current == UInt8(ascii: "E") {
                integer = false
                index += 1
                if current == UInt8(ascii: "+") || current == UInt8(ascii: "-") {
                    index += 1
                }
                guard digits() > 0 else { throw error("invalid number") }
            }
            let token = String(decoding: bytes[start..<index], as: UTF8.self)
            if integer {
                if let signed = Int64(token) {
                    return String(signed)
                }
                if let unsigned = UInt64(token) {
                    return String(unsigned)
                }
            }
            guard let double = Double(token), double.isFinite else { throw error("number out of range") }
            return DevJson.shortest(double)
        }

        @discardableResult
        private mutating func digits() -> Int {
            let start = index
            while let byte = current, (0x30...0x39).contains(byte) {
                index += 1
            }
            return index - start
        }
    }

    /// A finite double as serde (ryu) prints it: shortest digits, ".0" on whole numbers, `e` without a plus sign.
    static func shortest(_ value: Double) -> String {
        var text = "\(value)"
        text = text.replacingOccurrences(of: "e+", with: "e").replacingOccurrences(of: "e-0", with: "e-")
        if !text.contains(".") && !text.contains("e") && !text.contains("n") {
            text += ".0"
        }
        return text
    }
}
