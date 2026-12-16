import Foundation

/// All options of one feature.
public struct SettingsSchema: Equatable, Sendable {
    /// Fields in display order.
    public var fields: [Field]

    /// A schema with these fields.
    public init(fields: [Field] = []) {
        self.fields = fields
    }
}

/// Column of a `FieldKind.keyedList`.
public struct Column: Equatable, Sendable {
    /// Key in each row table.
    public var key: String
    /// Column header.
    public var label: String

    /// A column with these values.
    public init(key: String, label: String) {
        self.key = key
        self.label = label
    }
}

/// Control type of a field.
public enum FieldKind: Equatable, Sendable {
    /// Toggle.
    case bool
    /// Number with bounds.
    case number(min: Double, max: Double, step: Double)
    /// Free text.
    case text(placeholder: String)
    /// One of a fixed set of strings.
    case select(options: [String])
    /// List of strings.
    case stringList
    /// List of rows with string columns (for example web shortcuts).
    case keyedList(columns: [Column])
    /// Multi-line text, such as a prompt; at most `SchemaCheck.maxLongText` characters.
    case longText(placeholder: String)
    /// Folder or file path.
    case path
    /// Secret entered through the Add-key flow; never stored in config.
    case secret(nameTemplate: String)
}

/// One option.
public struct Field: Equatable, Sendable {
    /// Key inside `[features.<id>]`.
    public var key: String
    /// Label shown in the UI.
    public var label: String
    /// Help text under the label.
    public var help: String
    /// Control type.
    public var kind: FieldKind
    /// Default value.
    public var defaultValue: JSONValue
    /// True when changing it needs a stop then start.
    public var restart: Bool

    /// A field with these values.
    public init(
        key: String, label: String, help: String = "", kind: FieldKind, defaultValue: JSONValue = .null,
        restart: Bool = false
    ) {
        self.key = key
        self.label = label
        self.help = help
        self.kind = kind
        self.defaultValue = defaultValue
        self.restart = restart
    }
}

/// Checks `[features.<id>]` tables against a schema, as `crates/features/src/schema.rs` does.
public enum SchemaCheck {
    /// Longest `FieldKind.longText` value, in characters (`MAX_LONG_TEXT` of `crates/features/src/schema.rs`).
    public static let maxLongText = 4000

    /// Checks every key of `table` that the schema knows. Unknown keys (such as `enabled`) pass.
    public static func validate(_ schema: SettingsSchema, _ table: TomlTable) throws {
        for field in schema.fields {
            if let value = table[field.key] {
                try check(field, value)
            }
        }
    }

    private static func number(_ value: TomlValue) -> Double? {
        switch value {
        case .integer(let whole): return Double(whole)
        case .float(let real): return real
        default: return nil
        }
    }

    private static func bad(_ key: String, _ why: String) -> FeatureError {
        .options("\(key): \(why)")
    }

    private static func check(_ field: Field, _ value: TomlValue) throws {
        let key = field.key
        switch field.kind {
        case .bool:
            if value.bool == nil { throw bad(key, "expected true or false") }
        case .number(let min, let max, _):
            guard let number = SchemaCheck.number(value) else { throw bad(key, "expected a number") }
            if number < min || number > max {
                throw bad(key, "must be between \(format(min)) and \(format(max))")
            }
        case .text, .path:
            if value.string == nil { throw bad(key, "expected text") }
        case .longText:
            guard let text = value.string else { throw bad(key, "expected text") }
            if text.unicodeScalars.count > maxLongText {
                throw bad(key, "at most \(maxLongText) characters")
            }
        case .select(let options):
            guard let text = value.string, options.contains(text) else {
                throw bad(key, "not one of the allowed values")
            }
        case .stringList:
            guard let list = value.array, list.allSatisfy({ $0.string != nil }) else {
                throw bad(key, "expected a list of text")
            }
        case .keyedList(let columns):
            guard let rows = value.array else { throw bad(key, "expected a list of rows") }
            for row in rows {
                guard let table = row.table else { throw bad(key, "each row must be a table") }
                if columns.contains(where: { column in table[column.key].map { $0.string == nil } ?? false }) {
                    throw bad(key, "row values must be text")
                }
            }
        case .secret:
            throw bad(key, "secrets are never stored in config")
        }
    }

    private static func format(_ number: Double) -> String {
        number == number.rounded() ? String(Int64(number)) : String(number)
    }
}
