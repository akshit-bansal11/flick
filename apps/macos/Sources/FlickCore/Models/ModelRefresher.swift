import Foundation

/// Fetches provider model lists in the background and keeps the index and the Cmd+T shortlists current. Never
/// awaited by the action that triggers it, never more than one fetch per provider at a time, and nothing here runs
/// on the keystroke path. A failure is reported to `finished` by code only: no key, no response body.
public final class ModelRefresher: @unchecked Sendable {
    private let store: ModelStore
    private let config: ConfigBox
    private let keys: SecretReader
    private let vault: SecretVault
    private let http: ProviderHttp
    private let persist: @Sendable (Config) -> Void
    private let finished: @Sendable (_ provider: String, _ error: String?) -> Void

    /// A refresher over `store`, reading and updating `config`. `persist` saves the config after a shortlist change;
    /// `finished` hears of every refresh with its failure code, or `nil`.
    public init(
        store: ModelStore, config: ConfigBox, keys: SecretReader, vault: SecretVault, http: ProviderHttp,
        persist: @escaping @Sendable (Config) -> Void,
        finished: @escaping @Sendable (_ provider: String, _ error: String?) -> Void
    ) {
        self.store = store
        self.config = config
        self.keys = keys
        self.vault = vault
        self.http = http
        self.persist = persist
        self.finished = finished
    }

    /// The client for provider `id` from `config`, enabled or not. A provider that needs a key is bound to the host
    /// its key was entered for.
    static func provider(_ id: String, _ config: Config, keys: SecretReader, http: ProviderHttp) -> ChatProvider? {
        guard let entry = ProviderSettings.entry(config, id), let preset = ProviderSettings.preset(id),
            let baseUrl = URL(string: entry.baseUrl), baseUrl.scheme != nil, baseUrl.host != nil
        else { return nil }
        let keyHost = entry.keyHost ?? (preset.keyRequired ? ProviderSettings.expectedHost(config, id) : nil)
        let spec = ProviderSpec(
            id: id, wire: preset.wire, baseUrl: baseUrl, model: entry.model, keyHost: keyHost,
            supportsEffort: preset.supportsEffort)
        return HttpChatProvider(spec: spec, keys: keys, http: http)
    }

    /// Reads provider `id`'s list, merges it with the catalog into the index (saved to `models.json`) and rewrites
    /// the shortlist. A failed fetch leaves the index and the config untouched. Returns the failure code, or `nil`.
    public func refresh(_ id: String) async -> String? {
        let current = config.current
        guard let provider = ModelRefresher.provider(id, current, keys: keys, http: http) else { return "network" }
        let fetched: [ModelInfo]
        do {
            fetched = try await provider.fetchModels()
        } catch {
            return ModelRefresh.code(error)
        }
        let local = ProviderSettings.preset(id)?.group == .local
        let records = ModelRefresh.records(from: fetched, local: local)
        store.replace(id, records)
        var applied = false
        let saved = config.update { applied = ModelRefresh.applyShortlist(&$0, id, records) }
        guard applied else { return "no_models" }
        persist(saved)
        return nil
    }

    /// Fetches `id`'s list in a background task; does nothing when one is already running for it.
    public func spawn(_ id: String) {
        guard store.begin(id) else { return }
        Task { [self] in
            let error = await refresh(id)
            store.end(id)
            finished(id, error)
        }
    }

    /// Fetches `id`'s list when it is ready (enabled, and holding its key when it needs one); otherwise nothing.
    /// The Keychain check runs off the calling thread.
    public func refreshIfReady(_ id: String) {
        Task.detached { [self] in
            let rows = ProviderSettings.rows(config.current, vault: vault)
            if let row = rows.first(where: { $0.id == id }), ModelRefresh.ready(row) {
                spawn(id)
            }
        }
    }

    /// Startup pass: fetches every ready provider whose list is missing or stale.
    public func refreshStale() {
        Task.detached { [self] in
            let (index, now) = (store.index, Date())
            for row in ProviderSettings.rows(config.current, vault: vault) where ModelRefresh.ready(row) {
                if ModelRefresh.needsRefresh(index.fetched[row.id], now: now) {
                    spawn(row.id)
                }
            }
        }
    }
}
