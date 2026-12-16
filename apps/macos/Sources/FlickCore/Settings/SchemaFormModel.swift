import Foundation

/// The options form of one feature, built from its `SettingsSchema` (`SchemaForm.tsx`): a draft of every field's
/// value, edited per field kind, checked, then saved whole through `Registry.setOptions`. Secret fields are shown as
/// a note and never take part in the draft.
public struct SchemaFormModel: Equatable, Sendable {
    /// Shown under a field whose change restarts the feature.
    public static let restartNote = "Applies after restart of this feature."
    /// Shown in place of a secret field's control.
    public static let secretNote = "Set in Providers; never stored in config."

    /// The fields, in display order.
    public let fields: [Field]
    /// The values to save: `options`, else each field's default.
    public private(set) var draft: TomlTable

    /// A form over `schema`, starting from the stored `options`.
    public init(schema: SettingsSchema, options: TomlTable) {
        fields = schema.fields
        var draft = TomlTable()
        for field in fields where !field.isSecret {
            draft[field.key] = options[field.key] ?? SchemaFormModel.toml(field.defaultValue, field.kind)
        }
        self.draft = draft
    }

    // MARK: reading

    /// The switch value of a bool field.
    public func bool(_ key: String) -> Bool {
        draft[key]?.bool ?? false
    }

    /// The text of a text, path or select field, or a number field's text.
    public func text(_ key: String) -> String {
        switch draft[key] {
        case .string(let text): return text
        case .integer(let whole): return String(whole)
        case .float(let real): return real == real.rounded() && abs(real) < 1e15 ? String(Int64(real)) : String(real)
        default: return ""
        }
    }

    /// The items of a string list field.
    public func list(_ key: String) -> [String] {
        draft[key]?.array?.compactMap(\.string) ?? []
    }

    /// The rows of a keyed list field; a missing column reads as empty.
    public func rows(_ key: String) -> [[String: String]] {
        (draft[key]?.array ?? []).map { row in
            (row.table?.entries ?? [:]).compactMapValues(\.string)
        }
    }

    // MARK: editing

    /// Sets a bool field.
    public mutating func setBool(_ key: String, _ on: Bool) {
        draft[key] = .bool(on)
    }

    /// Sets a text, path or select field.
    public mutating func setText(_ key: String, _ text: String) {
        draft[key] = .string(text)
    }

    /// Sets a number field from what was typed. Text that is not a number is kept, and `validate` reports it.
    public mutating func setNumber(_ key: String, _ text: String) {
        let trimmed = text.trimmingCharacters(in: .whitespaces)
        guard let field = fields.first(where: { $0.key == key }), let number = Double(trimmed), number.isFinite
        else {
            draft[key] = .string(trimmed)
            return
        }
        draft[key] = SchemaFormModel.number(number, field.kind)
    }

    /// Adds `text` (trimmed) to a string list. False when it is empty or already listed.
    @discardableResult
    public mutating func addItem(_ key: String, _ text: String) -> Bool {
        let item = text.trimmingCharacters(in: .whitespacesAndNewlines)
        var items = list(key)
        guard !item.isEmpty, !items.contains(item) else { return false }
        items.append(item)
        draft[key] = .array(items.map { .string($0) })
        return true
    }

    /// Removes the item at `index` from a string list.
    public mutating func removeItem(_ key: String, at index: Int) {
        var items = list(key)
        guard items.indices.contains(index) else { return }
        items.remove(at: index)
        draft[key] = .array(items.map { .string($0) })
    }

    /// Appends an empty row to a keyed list.
    public mutating func addRow(_ key: String) {
        guard case .keyedList(let columns)? = kind(key) else { return }
        var table = rows(key)
        table.append(Dictionary(uniqueKeysWithValues: columns.map { ($0.key, "") }))
        setRows(key, table)
    }

    /// Sets one cell of a keyed list.
    public mutating func editRow(_ key: String, at index: Int, column: String, _ value: String) {
        var table = rows(key)
        guard table.indices.contains(index) else { return }
        table[index][column] = value
        setRows(key, table)
    }

    /// Moves a keyed list row from `from` to `to`.
    public mutating func moveRow(_ key: String, from: Int, to: Int) {
        var table = rows(key)
        guard table.indices.contains(from), table.indices.contains(to) else { return }
        table.insert(table.remove(at: from), at: to)
        setRows(key, table)
    }

    /// Removes a keyed list row.
    public mutating func removeRow(_ key: String, at index: Int) {
        var table = rows(key)
        guard table.indices.contains(index) else { return }
        table.remove(at: index)
        setRows(key, table)
    }

    // MARK: saving

    /// The first problem with the draft, worded as Windows words it; `nil` when it can be saved. Numbers and
    /// long-text lengths are checked here; `Registry.setOptions` runs the full schema check.
    public func validate() -> String? {
        for field in fields {
            switch field.kind {
            case .number(let min, let max, _):
                guard let number = SchemaFormModel.double(draft[field.key]) else {
                    return "\(field.label): enter a number"
                }
                if number < min || number > max {
                    let range = "\(SchemaFormModel.plain(min)) and \(SchemaFormModel.plain(max))"
                    return "\(field.label): must be between \(range)"
                }
            case .longText:
                if let text = draft[field.key]?.string, text.unicodeScalars.count > SchemaCheck.maxLongText {
                    return "\(field.label): at most \(SchemaCheck.maxLongText) characters"
                }
            default:
                continue
            }
        }
        return nil
    }

    // MARK: helpers

    private func kind(_ key: String) -> FieldKind? {
        fields.first { $0.key == key }?.kind
    }

    private mutating func setRows(_ key: String, _ table: [[String: String]]) {
        draft[key] = .array(table.map { row in .table(TomlTable(row.mapValues { .string($0) })) })
    }

    private static func double(_ value: TomlValue?) -> Double? {
        switch value {
        case .integer(let whole): return Double(whole)
        case .float(let real): return real
        default: return nil
        }
    }

    private static func plain(_ number: Double) -> String {
        number == number.rounded() ? String(Int64(number)) : String(number)
    }

    /// A whole number stays an integer when the field steps by whole numbers, as the Rust side reads it.
    private static func number(_ number: Double, _ kind: FieldKind) -> TomlValue {
        if case .number(_, _, let step) = kind, step != step.rounded() {
            return .float(number)
        }
        return number == number.rounded() && abs(number) < 1e15 ? .integer(Int64(number)) : .float(number)
    }

    /// A schema default as TOML; `nil` for JSON null.
    static func toml(_ value: JSONValue, _ kind: FieldKind) -> TomlValue? {
        switch value {
        case .null: return nil
        case .bool(let on): return .bool(on)
        case .number(let real): return number(real, kind)
        case .string(let text): return .string(text)
        case .array(let items): return .array(items.compactMap { toml($0, .text(placeholder: "")) })
        case .object(let pairs): return .table(TomlTable(pairs.compactMapValues { toml($0, .text(placeholder: "")) }))
        }
    }
}

extension Field {
    /// True for a secret field, entered through the Add key flow and never stored in config.
    public var isSecret: Bool {
        if case .secret = kind { return true }
        return false
    }
}
