import AppKit
import FlickCore

/// A feature's options drawn from its `SettingsSchema` (`SchemaForm.tsx`), one control per field kind. Edits go
/// to the feature's `SchemaFormModel` draft; Save checks it and hands it to the registry, which saves config.toml
/// and restarts the feature when a field asks for that.
@MainActor
enum SchemaFormView {
    /// The fields of feature `id`, then Save and Cancel.
    static func build(_ id: String, _ context: PageContext) -> [NSView] {
        guard let form = context.model.forms[id] else { return [] }
        let kit = context.kit
        var views: [NSView] = form.fields.map { field(id, $0, form, context) }
        views += context.failure(id)
        let model = context.model
        let save = kit.button("Save", kind: .primary, label: "Save options") { model.saveOptions(id) }
        let cancel = kit.button("Cancel", label: "Cancel options") {
            model.forms[id] = nil
            model.errors[id] = nil
            model.toggleOpen("options.\(id)")
        }
        views.append(kit.hstack([save, cancel]))
        return views
    }

    private static func field(
        _ id: String, _ field: Field, _ form: SchemaFormModel, _ context: PageContext
    ) -> NSView {
        let kit = context.kit
        let model = context.model
        var notes: [NSView] = []
        if !field.help.isEmpty {
            notes.append(kit.note(field.help))
        }
        if field.restart {
            notes.append(kit.note(SchemaFormModel.restartNote))
        }
        let key = field.key
        let control: NSView
        switch field.kind {
        case .bool:
            control = PillSwitch(isOn: form.bool(key), label: field.label, palette: kit.palette, enabled: true) {
                model.forms[id]?.setBool(key, $0)
            }
        case .number:
            control = edit(form.text(key), field.label, mono: true) { model.forms[id]?.setNumber(key, $0) }
        case .text(let placeholder):
            let box = EditField(form.text(key), placeholder: placeholder, mono: false, label: field.label)
            box.onChange = { model.forms[id]?.setText(key, $0) }
            control = box
        case .path:
            control = edit(form.text(key), field.label, mono: true) { model.forms[id]?.setText(key, $0) }
        case .longText(let placeholder):
            let area = TextAreaField(
                form.text(key), placeholder: placeholder, label: field.label, palette: kit.palette,
                width: Tokens.Settings.textWidth)
            area.onChange = { model.forms[id]?.setText(key, $0) }
            return kit.vstack([kit.text(field.label, weight: .medium)] + notes + [area])
        case .select(let options):
            control = ChoiceButton(options.map { ($0, $0) }, selected: form.text(key), label: field.label) {
                model.forms[id]?.setText(key, $0)
            }
        case .secret:
            control = kit.muted(SchemaFormModel.secretNote)
        case .stringList:
            return kit.vstack([kit.text(field.label, weight: .medium)] + notes + list(id, key, form, context))
        case .keyedList(let columns):
            let table = rows(id, key, columns, form, context)
            return kit.vstack([kit.text(field.label, weight: .medium)] + notes + table)
        }
        let line = kit.hstack([kit.text(field.label, weight: .medium), control])
        return kit.vstack([line] + notes)
    }

    private static func edit(
        _ value: String, _ label: String, mono: Bool, _ changed: @escaping (String) -> Void
    ) -> EditField {
        let box = EditField(value, mono: mono, label: label)
        box.onChange = changed
        return box
    }

    /// A string list: each item with Remove, then a box and Add.
    private static func list(
        _ id: String, _ key: String, _ form: SchemaFormModel, _ context: PageContext
    ) -> [NSView] {
        let kit = context.kit
        let model = context.model
        var views: [NSView] = form.list(key).enumerated().map { index, item in
            kit.hstack([
                kit.mono(item),
                kit.button("Remove", kind: .danger, label: "Remove \(item)") {
                    model.forms[id]?.removeItem(key, at: index)
                    model.changed?()
                },
            ])
        }
        let draftKey = "form.\(id).\(key)"
        let box = context.draft(draftKey, "", label: "New item")
        let add = kit.button("Add", label: "Add item") {
            if model.forms[id]?.addItem(key, model.drafts[draftKey] ?? "") == true {
                model.drafts[draftKey] = nil
            }
            model.changed?()
        }
        views.append(kit.hstack([box, add]))
        return views
    }

    /// A keyed list: one line of boxes per row with Up, Down and Remove, then Add row.
    private static func rows(
        _ id: String, _ key: String, _ columns: [Column], _ form: SchemaFormModel, _ context: PageContext
    ) -> [NSView] {
        let kit = context.kit
        let model = context.model
        let all = form.rows(key)
        var views: [NSView] = all.enumerated().map { index, row in
            var parts: [NSView] = columns.map { column in
                let box = EditField(row[column.key] ?? "", mono: true, label: "\(column.label), row \(index + 1)")
                box.onChange = { model.forms[id]?.editRow(key, at: index, column: column.key, $0) }
                return box
            }
            parts.append(
                kit.button("Up", label: "Move row \(index + 1) up") {
                    model.forms[id]?.moveRow(key, from: index, to: index - 1)
                    model.changed?()
                })
            parts.append(
                kit.button("Down", label: "Move row \(index + 1) down") {
                    model.forms[id]?.moveRow(key, from: index, to: index + 1)
                    model.changed?()
                })
            parts.append(
                kit.button("Remove", kind: .danger, label: "Remove row \(index + 1)") {
                    model.forms[id]?.removeRow(key, at: index)
                    model.changed?()
                })
            return kit.hstack(parts, spacing: Tokens.Space.sp2)
        }
        views.append(
            kit.button("Add row") {
                model.forms[id]?.addRow(key)
                model.changed?()
            })
        return views
    }
}
