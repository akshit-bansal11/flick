import AppKit
import FlickCore

/// Models: one pick per role (cheapest model by default) and a refresh per provider (`Models.tsx`).
@MainActor
enum ModelsPage {
    static func build(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let model = context.model
        var views: [NSView] = [
            kit.header(
                .models, title: "Models",
                summary: "Pick which model answers each job. Auto uses the cheapest model that can do it.")
        ]
        let index = model.models.index
        let sections = ModelPickRows.sections(context.data.config, index, providers: context.data.providers)
        guard !sections.isEmpty else {
            views.append(
                kit.section(
                    "Models",
                    rows: [
                        kit.row(
                            "Add a provider first",
                            summary: "Models appear here once a provider is added and its models are detected. "
                                + "Turn one on in Providers.")
                    ]))
            return views
        }
        for section in sections {
            var rows = section.rows.map { row($0, context) }
            if section.title == "Ask (?)" {
                rows += AskKeysRows.build(context)
            }
            views.append(kit.section(section.title, rows: rows))
        }
        views.append(detected(context, index))
        return views
    }

    private static func row(_ row: ModelPickRows.Row, _ context: PageContext) -> NSView {
        let kit = context.kit
        let model = context.model
        let role = row.role
        let choices = row.options.map { ($0.value, $0.label) }
        let pick = ChoiceButton(choices, selected: row.selected, label: row.label) { value in
            model.edit("model.\(role.rawValue)") { config in config.setPick(role, value.isEmpty ? nil : value) }
        }
        var body = context.failure("model.\(role.rawValue)")
        if let warning = row.warning {
            body.append(kit.note(warning))
        }
        return kit.row(row.label, summary: row.summary, controls: [pick], body: body)
    }

    private static func detected(_ context: PageContext, _ index: ModelIndex) -> NSView {
        let kit = context.kit
        let model = context.model
        let enabled = Set(ModelRoute.enabledIds(context.data.config))
        let rows = context.data.providers.filter { enabled.contains($0.id) }.map { provider in
            kit.row(
                provider.title, summary: ModelPickRows.detected(index, provider.id),
                controls: [
                    kit.button("Refresh models", label: "Refresh \(provider.title) models") {
                        model.refresher?.spawn(provider.id)
                    }
                ])
        }
        return kit.section("Detected models", rows: rows)
    }
}

/// The three rebindable Ask keys (`AskKeys.tsx`): the current chord, a recorder and Reset.
@MainActor
enum AskKeysRows {
    private static let rows = [
        (id: "model", label: "Next model"), (id: "effort", label: "Next effort"),
        (id: "tabPrev", label: "Previous mode tab"),
    ]

    static func build(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let model = context.model
        let keys = context.data.config.keys
        return rows.map { item in
            let id = item.id
            let override = keys[id].flatMap(AskKeyRules.normalize)
            let current = override ?? Shortcuts.defaultKeys(id) ?? ""
            let field = HotkeyField(label: item.label, palette: kit.palette, encode: HotkeyField.askKey) { chord in
                model.edit("askkey.\(id)") { config in try AskKeyRules.set(id, chord, in: &config) }
            }
            var controls: [NSView] = [field]
            if override != nil {
                controls.append(
                    kit.button("Reset", label: "Reset \(item.label)") {
                        model.edit("askkey.\(id)") { config in try AskKeyRules.set(id, "", in: &config) }
                    })
            }
            return kit.row(
                item.label, value: kit.mono(AskKeyRules.caps(current).joined(separator: " + ")), controls: controls,
                body: context.failure("askkey.\(id)"))
        }
    }
}
