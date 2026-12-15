import AppKit
import FlickCore

/// The key line and buttons for a stored-or-missing secret: masked metadata or "No key", then Add or Replace and
/// Remove. Add opens the write-only sheet.
@MainActor
private func keyControls(
    _ name: SecretName?, info: SecretInfo?, present: Bool, title: String, rowKey: String, _ context: PageContext
) -> (value: NSView, controls: [NSView]) {
    let kit = context.kit
    let model = context.model
    let now = Int64(Date().timeIntervalSince1970)
    let value: NSView
    if let info, info.present {
        value = kit.mono(KeyDialog.masked(info, now: now))
    } else {
        value = present ? kit.mono("Saved") : kit.muted("No key")
    }
    guard let name else { return (value, []) }
    var controls: [NSView] = []
    if let window = context.window {
        let verb = present ? "Replace" : "Add"
        controls.append(
            kit.button(present ? "Replace" : "Add key", label: "\(verb) the key for \(title)") {
                AddKeyDialog.open(
                    on: window, name: name, title: title, replace: present, model: model, palette: kit.palette)
            })
    }
    if present {
        controls.append(
            kit.button("Remove", kind: .danger, label: "Remove the key for \(title)") {
                model.deleteSecret(name, key: rowKey)
            })
    }
    return (value, controls)
}

/// Providers: each preset with enable, base URL, model, effort and its key (`Providers.tsx`).
@MainActor
enum ProvidersPage {
    static func build(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let model = context.model
        var views: [NSView] = [
            kit.header(
                .providers, title: "AI providers",
                summary: "Ask uses the first enabled provider that answers. Nothing is on until you turn it on.")
        ]
        for (group, title) in ProviderSettings.groups {
            let rows = context.data.providers.filter { $0.group == group }
            guard !rows.isEmpty else { continue }
            var cards = rows.map { row($0, context) }
            if group == .local, model.detect != nil {
                cards.append(
                    kit.row(
                        "Find local servers", summary: "Checks the local addresses above. Nothing else is contacted.",
                        controls: [kit.button("Probe", label: "Probe local servers") { model.probe() }]))
            }
            views.append(kit.section(title, rows: cards))
        }
        return views
    }

    private static func row(_ provider: ProviderRow, _ context: PageContext) -> NSView {
        let kit = context.kit
        let model = context.model
        let id = provider.id
        let key = "provider.\(id)"
        let status = kit.text(
            provider.status(reachable: model.reachable[id]), size: Tokens.Typography.caption,
            color: kit.palette.muted)
        let toggle = kit.toggle(provider.enabled, label: provider.title) {
            model.setProvider(id, ProviderPatch(enabled: $0))
        }
        let up = kit.button("Up", label: "Move \(provider.title) up") { model.moveProvider(id, by: -1) }
        let down = kit.button("Down", label: "Move \(provider.title) down") { model.moveProvider(id, by: 1) }
        var body: [NSView] = []
        if provider.enabled, let line = detectedLine(provider.id, context) {
            body.append(kit.note(line))
        }
        if model.open.contains(key) {
            body.append(details(provider, context))
        }
        body += context.failure(key)
        let more = kit.button(model.open.contains(key) ? "Hide" : "Edit", label: "Edit \(provider.title)") {
            model.toggleOpen(key)
        }
        return kit.row(
            provider.title, summary: provider.summary, value: status, controls: [up, down, more, toggle], body: body)
    }

    /// "N models detected, X read images, Y read video" and the last refresh failure in words.
    private static func detectedLine(_ id: String, _ context: PageContext) -> String? {
        let parts = [
            ModelPickRows.summary(context.model.models.index, id),
            context.model.modelErrors[id].map(ModelPickRows.errorText),
        ]
        let text = parts.compactMap { $0 }.joined(separator: ". ")
        return text.isEmpty ? nil : text
    }

    /// Base URL, model, effort and key, under an open provider.
    private static func details(_ provider: ProviderRow, _ context: PageContext) -> NSView {
        let kit = context.kit
        let model = context.model
        let id = provider.id
        let urlKey = "url.\(id)"
        let url = context.draft(urlKey, provider.baseUrl, label: "\(provider.title) base URL")
        let saveUrl = kit.button("Save", label: "Save the base URL") {
            model.setProvider(id, ProviderPatch(baseUrl: context.text(urlKey, provider.baseUrl)))
            model.drafts[urlKey] = nil
        }
        var lines: [NSView] = [
            kit.hstack([kit.text("Base URL", weight: .medium), url, saveUrl]),
            kit.note("Changing the host removes the saved key."),
        ]
        let modelKey = "model.\(id)"
        if provider.models.isEmpty {
            let box = context.draft(modelKey, provider.model, label: "\(provider.title) model")
            let saveModel = kit.button("Save", label: "Save the model") {
                model.setProvider(id, ProviderPatch(model: context.text(modelKey, provider.model)))
                model.drafts[modelKey] = nil
            }
            lines.append(kit.hstack([kit.text("Model", weight: .medium), box, saveModel]))
        } else {
            let pick = ChoiceButton(provider.models.map { ($0, $0) }, selected: provider.model, label: "Model") {
                model.setProvider(id, ProviderPatch(model: $0))
            }
            lines.append(kit.hstack([kit.text("Model", weight: .medium), pick]))
            lines.append(
                kit.note("Extra models are the shortlist of the cheapest detected models, refreshed automatically."))
        }
        if provider.supportsEffort {
            let efforts = ProviderSettings.efforts.map { ($0.value, $0.label) }
            let effort = ChoiceButton(efforts, selected: provider.effort ?? "", label: "Effort") {
                model.setProvider(id, ProviderPatch(effort: $0))
            }
            lines.append(kit.hstack([kit.text("Effort", weight: .medium), effort]))
        }
        if provider.keyRequired {
            let key = keyControls(
                provider.secretName, info: provider.key, present: provider.key?.present ?? false,
                title: provider.title, rowKey: "provider.\(id)", context)
            lines.append(kit.hstack([kit.text("Key", weight: .medium), key.value] + key.controls))
        }
        return kit.vstack(lines, spacing: Tokens.Space.sp4)
    }
}

/// Decision engine: each engine with its switch, URL and key, and the shared limits (`Decision.tsx`).
@MainActor
enum DecisionPage {
    static func build(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let model = context.model
        let decision = context.data.config.decision
        let rows = context.data.engines.map { engine($0, context) }
        let count = context.draft("candidates", String(decision.candidates), label: "Candidates")
        let threshold = context.draft("threshold", String(decision.threshold), label: "Threshold")
        let save = kit.button("Save", label: "Save the limits") {
            do {
                let limits = try EngineSettings.limits(
                    candidates: context.text("candidates", String(decision.candidates)),
                    threshold: context.text("threshold", String(decision.threshold)))
                model.setEngine(
                    "llm", EnginePatch(candidates: limits.candidates, threshold: limits.threshold), key: "limits")
                model.drafts["candidates"] = nil
                model.drafts["threshold"] = nil
            } catch {
                model.errors["limits"] = SettingsModel.message(error)
                model.changed?()
            }
        }
        let limits = kit.row(
            "Limits", summary: "How many files an engine sees (1 to 8) and how sure it must be (0 to 1).",
            controls: [count, threshold, save], body: context.failure("limits"))
        return [
            kit.header(
                .engine, title: "Decision engine",
                summary: "Picks the file you meant from names and folders only. Never file contents, never keys."),
            kit.section("Engines", rows: rows),
            kit.section("Limits", rows: [limits]),
        ]
    }

    private static func engine(_ engine: EngineRow, _ context: PageContext) -> NSView {
        let kit = context.kit
        let model = context.model
        let id = engine.id
        let key = "engine.\(id)"
        let toggle = kit.toggle(engine.enabled, label: engine.title) {
            model.setEngine(id, EnginePatch(enabled: $0), key: key)
        }
        var body: [NSView] = []
        if engine.hasUrl {
            let urlKey = "engine.url.\(id)"
            let url = context.draft(urlKey, engine.baseUrl, placeholder: "https://", label: "\(engine.title) URL")
            let save = kit.button("Save", label: "Save the \(engine.title) URL") {
                model.setEngine(id, EnginePatch(baseUrl: context.text(urlKey, engine.baseUrl)), key: key)
                model.drafts[urlKey] = nil
            }
            body.append(kit.hstack([kit.text("URL", weight: .medium), url, save]))
            body.append(
                kit.text(EngineRow.urlHelp, size: Tokens.Typography.caption, color: kit.palette.muted, wraps: true))
        }
        if engine.needsKey {
            let keyed = keyControls(
                engine.secretName, info: nil, present: engine.keyPresent, title: engine.title, rowKey: key, context)
            body.append(kit.hstack([kit.text("Key", weight: .medium), keyed.value] + keyed.controls))
        }
        body += context.failure(key)
        let status = engine.status.map { kit.text($0, size: Tokens.Typography.caption, color: kit.palette.muted) }
        return kit.row(engine.title, summary: engine.summary, value: status, controls: [toggle], body: body)
    }
}

/// Integrations: Spotify and YouTube, quick capture targets and webhooks (`Integrations.tsx`).
@MainActor
enum IntegrationsPage {
    static func build(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let set = context.data.config.integrations
        let capture = [
            field(.obsidianVault, "Obsidian vault", set.obsidianVault, "Folder of the vault.", context),
            field(.obsidianDailyFolder, "Daily notes folder", set.obsidianDailyFolder, "Inside the vault.", context),
            field(
                .obsidianDailyFormat, "Daily note name", set.obsidianDailyNoteFormat, "For example YYYY-MM-DD.",
                context),
            field(.markdownFile, "Markdown file", set.markdownFile, "Capture appends to this file.", context),
            field(.notionDatabase, "Notion database", set.notionDatabaseId, "The database id.", context),
            notionToken(context),
        ]
        let hooks = "Each URL is stored in the Keychain, bound to its host."
        let summary = "Media and where capture sends text. All off until set."
        return [
            kit.header(.integrations, title: "Integrations", summary: summary),
            kit.section("Media", rows: [spotify(context), youtube(context)]),
            kit.section("Quick capture", rows: capture),
            kit.section("Webhooks", summary: hooks, rows: webhooks(context)),
        ]
    }

    private static func field(
        _ field: IntegrationField, _ label: String, _ value: String, _ summary: String, _ context: PageContext
    ) -> NSView {
        let kit = context.kit
        let model = context.model
        let key = "capture.\(field.rawValue)"
        let box = context.draft(key, value, label: label)
        let save = kit.button("Save", label: "Save \(label)") {
            let text = context.text(key, value)
            model.edit(key) { config in
                try IntegrationSettings.set(field, text, in: &config) { path in
                    var folder: ObjCBool = false
                    return FileManager.default.fileExists(atPath: path, isDirectory: &folder) && folder.boolValue
                }
            }
            model.drafts[key] = nil
        }
        return kit.row(label, summary: summary, controls: [box, save], body: context.failure(key))
    }

    /// Spotify (`Integrations.tsx`): the dashboard steps, the Client ID, and Connect or Disconnect.
    private static func spotify(_ context: PageContext) -> NSView {
        let kit = context.kit
        let model = context.model
        let connected = context.data.stored(SpotifyClient.refreshName)
        let clientId = context.data.config.integrations.spotifyClientId
        let redirect = SpotifyAuth.redirect(port: context.data.config.integrations.spotifyRedirectPort)
        let steps = [
            "1. Open the Spotify developer dashboard and create an app.",
            "2. Add this redirect URI: \(redirect)",
            "3. Copy the app's Client ID and paste it below.",
        ]
        let box = context.draft("spotify.client", clientId, label: "Spotify Client ID")
        let save = kit.button("Save", label: "Save Spotify Client ID") {
            model.setSpotifyClientId(context.text("spotify.client", clientId))
        }
        let muted = kit.palette.muted
        var body: [NSView] = steps.map { kit.text($0, size: Tokens.Typography.caption, color: muted, wraps: true) }
        body.append(kit.hstack([kit.text("Spotify Client ID", weight: .medium), box, save]))
        body += context.failure("spotify")
        if let note = model.notes["spotify"] {
            body.append(kit.note(note))
        }
        let action: ActionButton
        if connected {
            action = kit.button("Disconnect", label: "Disconnect Spotify") { model.disconnectSpotify() }
        } else {
            action = kit.button("Connect", kind: .primary, label: "Connect Spotify") { model.connectSpotify() }
        }
        action.isEnabled = connected || (!clientId.isEmpty && model.spotify != nil)
        return kit.row(
            "Spotify", summary: "Playing, queueing and moving playback need Spotify Premium.",
            value: connected ? kit.mono("Connected") : nil, controls: [action], body: body)
    }

    /// YouTube: an optional key of your own, then the switch that uses it.
    private static func youtube(_ context: PageContext) -> NSView {
        let model = context.model
        let name = SpotifyClient.youtubeName
        let stored = context.data.stored(name)
        let keyed = keyControls(name, info: nil, present: stored, title: "YouTube", rowKey: "youtube", context)
        let useApi = context.data.config.integrations.youtubeUseApi
        let toggle = context.kit.toggle(useApi, label: "Use the YouTube API") {
            model.setYoutubeApi($0)
        }
        return context.kit.row(
            "YouTube", summary: "Optional. Add your own YouTube API key, then switch on the API.", value: keyed.value,
            controls: keyed.controls + [toggle], body: context.failure("youtube"))
    }

    private static func notionToken(_ context: PageContext) -> NSView {
        let name = IntegrationSettings.notionSecret
        let keyed = keyControls(
            name, info: nil, present: context.data.stored(name), title: "Notion", rowKey: "notion", context)
        return context.kit.row(
            "Notion token", summary: "Sent only to \(IntegrationSettings.notionHost).", value: keyed.value,
            controls: keyed.controls, body: context.failure("notion"))
    }

    private static func webhooks(_ context: PageContext) -> [NSView] {
        let kit = context.kit
        let model = context.model
        var rows: [NSView] = context.data.config.integrations.webhooks.map { hook in
            let name = IntegrationSettings.webhookSecret(hook)
            let stored = context.data.stored(name)
            let keyed = keyControls(name, info: nil, present: stored, title: hook.name, rowKey: "webhooks", context)
            let toggle = kit.toggle(hook.enabled, label: hook.name, enabled: stored) { on in
                model.edit("webhooks") { try IntegrationSettings.setWebhook(hook.name, enabled: on, in: &$0) }
            }
            let remove = kit.button("Delete", kind: .danger, label: "Delete \(hook.name)") {
                model.removeWebhook(hook.name)
            }
            return kit.row(
                hook.name, summary: hook.host, value: keyed.value, controls: keyed.controls + [remove, toggle])
        }
        let nameBox = context.draft("hook.name", "", placeholder: "name", label: "Webhook name")
        let hostBox = context.draft("hook.host", "", placeholder: "hooks.example.com", label: "Webhook host")
        let add = kit.button("Add", label: "Add webhook") {
            let (name, host) = (context.text("hook.name", ""), context.text("hook.host", ""))
            model.edit("webhooks") { try IntegrationSettings.addWebhook(name: name, host: host, in: &$0) }
            model.drafts["hook.name"] = nil
            model.drafts["hook.host"] = nil
        }
        rows.append(kit.row("Add a webhook", controls: [nameBox, hostBox, add], body: context.failure("webhooks")))
        return rows
    }
}
