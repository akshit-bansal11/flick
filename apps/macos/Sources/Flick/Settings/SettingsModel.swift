import AppKit
import FlickCore

/// What the Settings window works on, and the one place its changes go through: config edits (saved to
/// config.toml, then handed to the app to apply live), feature switches and options through the registry, and
/// secrets through the write-only vault. Keychain and registry work runs off the main thread; the page only ever
/// sees `SettingsData`, which holds key metadata and never a key.
@MainActor
final class SettingsModel {
    let config: ConfigBox
    let registry: Registry
    let context: FeatureCtx
    let vault: SecretVault
    let themes: ThemeRegistry
    let paths: Paths
    let store: Store?
    let version: String
    /// Probes the local model servers; `nil` where nothing may be probed (the gallery).
    let detect: (@Sendable () async -> [DetectedServer])?

    /// What the pages draw.
    private(set) var data: SettingsData
    /// A failure line per row key, shown under that row.
    var errors: [String: String] = [:]
    /// A status line per row key ("History cleared.").
    var notes: [String: String] = [:]
    /// Rows whose options or editor are open.
    var open: Set<String> = []
    /// Text typed into a box and not saved yet, by box key, so a redraw keeps it.
    var drafts: [String: String] = [:]
    /// The open options forms, by feature id.
    var forms: [String: SchemaFormModel] = [:]
    /// The last probe: whether each local provider answered.
    var reachable: [String: Bool] = [:]
    /// The Spotify connection the media feature uses; `nil` offscreen, where nothing may sign in.
    var spotify: SpotifyClient?
    /// A newer release the daily check found; About offers its page.
    var update: UpdateFound?
    /// What General shows about updates.
    var updateState = UpdatePageState.neverChecked
    /// Checks for an update now (Settings > General > Check now); set by the app.
    var checkNow: (() -> Void)?
    /// The model index the Models page reads.
    var models = ModelStore()
    /// Fetches provider model lists in the background; `nil` offscreen, where nothing may be contacted.
    var refresher: ModelRefresher?
    /// The failure code of each provider's last model fetch (`no_key`, `network`, `host_mismatch`, `no_models`).
    var modelErrors: [String: String] = [:]

    /// Redraws the page after the data or the page state changed.
    var changed: (() -> Void)?
    /// Opens the tour (Settings > General > Take the tour).
    var openTour: (() -> Void)?
    /// Hands a saved config to the app, which applies what it can live (hotkeys, theme, the bar's prefixes).
    var applied: ((Config) -> Void)?
    /// Registers a launcher or Explain this hotkey before it is saved; returns why it could not, or `nil`. Set by the
    /// app; a taken combo keeps the old hotkey and nothing is saved.
    var bindHotkey: ((_ id: String, _ combo: String) -> String?)?

    init(
        config: ConfigBox, registry: Registry, context: FeatureCtx, vault: SecretVault, themes: ThemeRegistry,
        paths: Paths, store: Store?, version: String, detect: (@Sendable () async -> [DetectedServer])?
    ) {
        self.config = config
        self.registry = registry
        self.context = context
        self.vault = vault
        self.themes = themes
        self.paths = paths
        self.store = store
        self.version = version
        self.detect = detect
        data = SettingsData(config: config.current)
    }

    /// Uses `data` as it is, without reading the registry or the Keychain (the gallery).
    func show(_ data: SettingsData) {
        self.data = data
    }

    /// Reads the features and the secret metadata again, then redraws.
    func reload() {
        let (current, registry, vault) = (config.current, self.registry, self.vault)
        Task { [weak self] in
            let data = await SettingsData.load(config: current, registry: registry, vault: vault)
            self?.data = data
            self?.changed?()
        }
    }

    /// The line shown for a failure: a Settings refusal as worded, anything else redacted like a log line.
    nonisolated static func message(_ error: Error) -> String {
        (error as? SettingsError)?.message ?? Redactor.global.redact(String(describing: error))
    }

    // MARK: running changes

    /// Applies `edit`; on success saves and applies the config, else shows why under `key`.
    func edit(_ key: String, _ edit: (inout Config) throws -> Void) {
        do {
            try config.tryUpdate(edit)
            errors[key] = nil
            committed()
        } catch {
            fail(key, error)
        }
    }

    /// Runs registry or Keychain work off the main thread, then saves, applies and reloads; a failure shows under
    /// `key`.
    func work(_ key: String, done: String? = nil, _ body: @escaping @Sendable () async throws -> Void) {
        Task { [weak self] in
            do {
                try await body()
                self?.errors[key] = nil
                self?.notes[key] = done
                self?.committed()
            } catch {
                self?.fail(key, error)
            }
        }
    }

    private func committed() {
        let saved = config.current
        let url = paths.config
        saved.saveInOrder(to: url) { error in
            if let error {
                Log.error("could not save the config: \(error)")
            }
        }
        applied?(saved)
        reload()
    }

    private func fail(_ key: String, _ error: Error) {
        errors[key] = SettingsModel.message(error)
        changed?()
    }

    /// Shows or hides a row's options or editor.
    func toggleOpen(_ key: String) {
        if open.remove(key) == nil {
            open.insert(key)
        }
        changed?()
    }

    // MARK: features

    /// Turns a feature on or off; off stops it.
    func setFeature(_ id: String, _ on: Bool) {
        let (registry, context) = (self.registry, self.context)
        work(id) { _ = try await registry.setEnabled(id, on, context) }
    }

    /// Saves a feature's options after the form's own check; the registry restarts it when a field asks for that.
    func saveOptions(_ id: String) {
        guard let form = forms[id] else { return }
        if let why = form.validate() {
            errors[id] = why
            changed?()
            return
        }
        let (registry, context, options) = (self.registry, self.context, form.draft)
        work(id) { _ = try await registry.setOptions(id, options, context) }
    }

    /// Turns Find (`find`) or Ask (`query`) on or off. Find's files feature restarts so it indexes or stops.
    func setMode(_ mode: String, _ on: Bool) {
        edit(mode) { config in
            if mode == "find" {
                config.modes.find.enabled = on
            } else {
                config.modes.query.enabled = on
            }
        }
        if mode == "find" {
            restart(["files"], key: mode)
        }
    }

    /// Restarts running features so they read the config again.
    func restart(_ ids: [String], key: String, done: String? = nil) {
        let (registry, context) = (self.registry, self.context)
        work(key, done: done) {
            for id in ids {
                try await registry.restart(id, context)
            }
        }
    }

    /// Starts or stops the app at login, then stores the choice.
    func setLaunchAtStartup(_ on: Bool) {
        do {
            try LoginItem.sync(wanted: on)
        } catch {
            fail("startup", error)
            return
        }
        edit("startup") { $0.general.launchAtStartup = on }
    }

    /// Switches providers on or off at once (the first run's Ask step); a refusal shows under `key`. Ask itself
    /// stays as it is.
    func switchProviders(_ steps: [(id: String, enabled: Bool)], key: String) {
        let vault = self.vault
        edit(key) { config in
            for step in steps {
                let patch = ProviderPatch(enabled: step.enabled)
                _ = try ProviderSettings.apply(patch, to: step.id, in: &config, vault: vault)
            }
        }
    }

    /// Marks the first run done.
    func completeFirstRun() {
        edit("firstrun") { FirstRun.complete(&$0) }
    }

    /// Saves one Snip option at once (`Snip.tsx`): the stored table with `key` set, through the registry's schema
    /// check; a refusal shows under `snip.<key>`.
    func setSnipOption(_ key: String, _ value: TomlValue) {
        let (registry, context) = (self.registry, self.context)
        let options = SnipGroups.saving(context.options("snip"), key, value)
        work("snip.\(key)") { _ = try await registry.setOptions("snip", options, context) }
    }

    /// Stores the capture folder (empty for `~/Pictures/<App>`) once it passes the folder rules; a refusal shows
    /// under `snip.folder`.
    func setCaptureFolder(_ path: String) {
        edit("snip.folder") { try CaptureFolderRules.set(path, in: &$0, creatable: CaptureFolder.creatable) }
    }

    /// Marks the tour done (finished or ended early).
    func finishTour() {
        edit("tour") { Tour.finish(&$0) }
    }

    /// Switches the daily update check on or off.
    func setCheckUpdates(_ on: Bool) {
        edit("updates") { $0.general.checkUpdates = on }
    }

    /// Shows or hides the Confirm clear step of Clear history (as on Windows, one click never clears).
    func confirmClearHistory(_ asking: Bool) {
        if asking {
            open.insert("history")
            notes["history"] = nil
        } else {
            open.remove("history")
        }
        changed?()
    }

    /// Forgets which results were picked: frecency, prefix learning, the caches and clipboard history, pinned items
    /// included (the same `all` scope Windows clears).
    func clearHistory() {
        store?.clear(.all)
        open.remove("history")
        notes["history"] = "History cleared."
        changed?()
    }

    /// Stores a recorded hotkey after the clash check, once the app registered it.
    func setHotkey(_ id: String, _ combo: String) {
        var trial = config.current
        do {
            try HotkeyRules.set(combo, for: id, in: &trial)
        } catch {
            fail(id, error)
            return
        }
        if let why = bindHotkey?(id, combo) {
            errors[id] = why
            changed?()
            return
        }
        edit(id) { try HotkeyRules.set(combo, for: id, in: &$0) }
    }

    // MARK: providers, engines, integrations

    func setProvider(_ id: String, _ patch: ProviderPatch) {
        let (config, vault, refresher) = (self.config, self.vault, self.refresher)
        work("provider.\(id)") {
            _ = try config.tryUpdate { try ProviderSettings.apply(patch, to: id, in: &$0, vault: vault) }
            if patch.enabled == true {
                refresher?.refreshIfReady(id)
            }
        }
    }

    /// A model fetch for provider `id` ended: its failure code is kept for the Providers page, then the pages redraw.
    func modelsRefreshed(_ id: String, _ error: String?) {
        modelErrors[id] = error
        reload()
    }

    func moveProvider(_ id: String, by step: Int) {
        edit("providers") { ProviderSettings.move(id, by: step, in: &$0) }
    }

    func setEngine(_ id: String, _ patch: EnginePatch, key: String) {
        let (config, vault) = (self.config, self.vault)
        work(key) {
            let doomed = try config.tryUpdate { try EngineSettings.apply(patch, to: id, in: &$0, vault: vault) }
            for name in doomed {
                _ = vault.delete(name)
            }
        }
    }

    func removeWebhook(_ name: String) {
        let (config, vault) = (self.config, self.vault)
        work("webhooks") {
            let secret = try config.tryUpdate { try IntegrationSettings.removeWebhook(name, in: &$0) }
            if let secret {
                _ = vault.delete(secret)
            }
        }
    }

    /// Saves the Spotify Client ID. A new id drops the connection, whose refresh token belongs to the old one.
    func setSpotifyClientId(_ text: String) {
        let before = config.current.integrations.spotifyClientId
        edit("spotify") { try IntegrationSettings.set(.spotifyClientId, text, in: &$0, isFolder: { _ in false }) }
        drafts["spotify.client"] = nil
        let after = config.current.integrations.spotifyClientId
        if !before.isEmpty, after != before, data.stored(SpotifyClient.refreshName) {
            disconnectSpotify()
        }
    }

    /// Runs the Spotify sign-in in the browser; the row then shows the account name, or why it failed.
    func connectSpotify() {
        guard let spotify else { return }
        errors["spotify"] = nil
        notes["spotify"] = "Waiting for the browser. Sign in there, then come back."
        changed?()
        Task { [weak self] in
            do {
                let name = try await spotify.connect(loopback: MacLoopback()) { url in
                    try SystemOpener().open(url: url.absoluteString)
                }
                self?.notes["spotify"] = "Connected as \(name)."
            } catch {
                self?.notes["spotify"] = nil
                self?.errors["spotify"] = SettingsModel.message(error)
            }
            self?.reload()
        }
    }

    /// Forgets the Spotify sign-in: the refresh token leaves the Keychain.
    func disconnectSpotify() {
        guard let spotify else { return }
        notes["spotify"] = nil
        work("spotify") { try await spotify.disconnect() }
    }

    /// Switches the YouTube API lookup on or off.
    func setYoutubeApi(_ on: Bool) {
        edit("youtube") { $0.integrations.youtubeUseApi = on }
    }

    /// Probes the local servers the presets name; nothing else is contacted.
    func probe() {
        guard let detect else { return }
        Task { [weak self] in
            let found = await Set(detect().map(\.presetId))
            let local = ProviderPresets.all.filter { $0.group == .local }.map(\.id)
            self?.reachable = Dictionary(uniqueKeysWithValues: local.map { ($0, found.contains($0)) })
            self?.changed?()
        }
    }

    // MARK: secrets

    /// Hands `value` to the vault once (after the acknowledgement and host checks) and zeroes it. Returns why it
    /// was refused, or `nil` when it was saved. Nothing reads it back.
    func saveSecret(_ value: SecretString, as name: SecretName, acknowledged: Bool) async -> String? {
        let (config, vault) = (self.config, self.vault)
        let failure: String? = await onBackground {
            do {
                let current = config.current
                try SecretSettings.save(value, as: name, acknowledged: acknowledged, config: current, vault: vault)
                config.update { SecretSettings.bind(name, in: &$0) }
                return nil
            } catch {
                return SettingsModel.message(error)
            }
        }
        if failure == nil {
            committed()
            if name.kind == "provider" {
                refresher?.refreshIfReady(name.id)
            }
        }
        return failure
    }

    /// Deletes a stored key or URL.
    func deleteSecret(_ name: SecretName, key: String) {
        let vault = self.vault
        work(key) { try SecretSettings.delete(name, vault: vault) }
    }
}
