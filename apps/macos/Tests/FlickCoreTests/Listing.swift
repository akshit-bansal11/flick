import Foundation

@testable import FlickCore

/// The flat `a.b.c = value` listing that `vectors/config.txt` is written in. The Rust side writes the same
/// listing in `crates/launcher-core/tests/vectors.rs`: strings are quoted raw, floats print as `String(Double)`,
/// arrays as `[a, b]`, tables inside arrays as `{k = v}` with sorted keys, an empty table is a leaf.
enum Listing {
    /// Every leaf of `table`, keyed by its dotted path.
    static func flatten(_ table: TomlTable) -> [String: String] {
        var out: [String: String] = [:]
        add(.table(table), path: "", to: &out)
        return out
    }

    private static func add(_ value: TomlValue, path: String, to out: inout [String: String]) {
        if case .table(let table) = value, !table.isEmpty {
            for key in table.keys {
                if let inner = table[key] {
                    add(inner, path: path.isEmpty ? key : "\(path).\(key)", to: &out)
                }
            }
            return
        }
        out[path] = render(value)
    }

    static func render(_ value: TomlValue) -> String {
        switch value {
        case .string(let text): return "\"\(text)\""
        case .integer(let number): return String(number)
        case .float(let number): return String(number)
        case .bool(let flag): return flag ? "true" : "false"
        case .datetime(let text): return text
        case .array(let items): return "[" + items.map(render).joined(separator: ", ") + "]"
        case .table(let table):
            let parts = table.keys.compactMap { key in table[key].map { "\(key) = \(render($0))" } }
            return "{" + parts.joined(separator: ", ") + "}"
        }
    }
}
