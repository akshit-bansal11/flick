import Foundation

/// One TOML value. Date-times keep their source text (`datetime`): Flick reads none, but a hand-edited file may
/// hold one, and a write must return it unchanged.
public enum TomlValue: Equatable, Sendable {
    case string(String)
    case integer(Int64)
    case float(Double)
    case bool(Bool)
    case datetime(String)
    case array([TomlValue])
    case table(TomlTable)

    /// The string, when this is one.
    public var string: String? {
        if case .string(let value) = self { return value }
        return nil
    }

    /// The boolean, when this is one.
    public var bool: Bool? {
        if case .bool(let value) = self { return value }
        return nil
    }

    /// The integer, when this is one.
    public var integer: Int64? {
        if case .integer(let value) = self { return value }
        return nil
    }

    /// The array, when this is one.
    public var array: [TomlValue]? {
        if case .array(let value) = self { return value }
        return nil
    }

    /// The table, when this is one.
    public var table: TomlTable? {
        if case .table(let value) = self { return value }
        return nil
    }
}

/// A TOML table: key to value. Keys are written sorted (the Windows app's `toml` crate sorts too), so a file
/// read and written again keeps every key and value, not its order or comments.
public struct TomlTable: Equatable, Sendable {
    /// The entries.
    public private(set) var entries: [String: TomlValue]

    /// A table with these entries.
    public init(_ entries: [String: TomlValue] = [:]) {
        self.entries = entries
    }

    /// True when there are no entries.
    public var isEmpty: Bool { entries.isEmpty }

    /// The keys, sorted.
    public var keys: [String] { entries.keys.sorted() }

    /// The value of `key`; assigning `nil` removes it.
    public subscript(key: String) -> TomlValue? {
        get { entries[key] }
        set { entries[key] = newValue }
    }

    /// Edits the table under `key` in place: the existing table, or an empty one when `key` is absent or holds
    /// something else.
    public mutating func edit(_ key: String, _ body: (inout TomlTable) -> Void) {
        var inner = entries[key]?.table ?? TomlTable()
        body(&inner)
        entries[key] = .table(inner)
    }
}
