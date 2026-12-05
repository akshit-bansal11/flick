import Foundation

/// Writes a `TomlTable` as TOML text. Keys come out sorted, scalars before sub-tables, so the text is stable.
public enum TomlWriter {
    /// The TOML text of `table`.
    public static func write(_ table: TomlTable) -> String {
        var out = ""
        emit(table, path: [], isElement: false, into: &out)
        return out
    }

    private static func emit(_ table: TomlTable, path: [String], isElement: Bool, into out: inout String) {
        var scalars: [String] = []
        var children: [String] = []
        var arrays: [String] = []
        for key in table.keys {
            guard let value = table[key] else { continue }
            switch value {
            case .table: children.append(key)
            case .array(let items) where isTableArray(items): arrays.append(key)
            default: scalars.append(key)
            }
        }
        if !path.isEmpty, isElement || !scalars.isEmpty || (children.isEmpty && arrays.isEmpty) {
            if !out.isEmpty {
                out += "\n"
            }
            let name = path.map(formatKey).joined(separator: ".")
            out += isElement ? "[[\(name)]]\n" : "[\(name)]\n"
        }
        for key in scalars {
            if let value = table[key] {
                out += "\(formatKey(key)) = \(inline(value))\n"
            }
        }
        for key in children {
            if let child = table[key]?.table {
                emit(child, path: path + [key], isElement: false, into: &out)
            }
        }
        for key in arrays {
            for item in table[key]?.array ?? [] {
                if let element = item.table {
                    emit(element, path: path + [key], isElement: true, into: &out)
                }
            }
        }
    }

    private static func isTableArray(_ items: [TomlValue]) -> Bool {
        !items.isEmpty && items.allSatisfy { $0.table != nil }
    }

    private static func formatKey(_ key: String) -> String {
        let bare = !key.isEmpty && key.unicodeScalars.allSatisfy(isBareKeyScalar)
        return bare ? key : quote(key)
    }

    private static func isBareKeyScalar(_ scalar: Unicode.Scalar) -> Bool {
        switch scalar {
        case "a"..."z", "A"..."Z", "0"..."9", "_", "-": return true
        default: return false
        }
    }

    private static func inline(_ value: TomlValue) -> String {
        switch value {
        case .string(let text): return quote(text)
        case .integer(let number): return String(number)
        case .float(let number): return float(number)
        case .bool(let flag): return flag ? "true" : "false"
        case .datetime(let text): return text
        case .array(let items): return "[" + items.map(inline).joined(separator: ", ") + "]"
        case .table(let table): return inlineTable(table)
        }
    }

    private static func inlineTable(_ table: TomlTable) -> String {
        if table.isEmpty {
            return "{}"
        }
        let pairs = table.keys.compactMap { key in table[key].map { "\(formatKey(key)) = \(inline($0))" } }
        return "{ " + pairs.joined(separator: ", ") + " }"
    }

    private static func float(_ number: Double) -> String {
        if number.isNaN {
            return "nan"
        }
        if number.isInfinite {
            return number < 0 ? "-inf" : "inf"
        }
        return String(number)
    }

    private static func quote(_ text: String) -> String {
        var out = "\""
        for scalar in text.unicodeScalars {
            switch scalar {
            case "\"": out += "\\\""
            case "\\": out += "\\\\"
            case "\n": out += #"\n"#
            case "\t": out += #"\t"#
            case "\r": out += #"\r"#
            case "\u{08}": out += #"\b"#
            case "\u{0C}": out += #"\f"#
            default:
                if scalar.value < 0x20 || scalar.value == 0x7F {
                    out += #"\u"# + String(format: "%04X", scalar.value)
                } else {
                    out.unicodeScalars.append(scalar)
                }
            }
        }
        return out + "\""
    }
}
