import FlickCore
import Foundation

/// Drops the events features emit: nothing in the Mac app listens yet (the Settings window is milestone 8).
struct DiscardEvents: EventSink {
    func emit(_ name: String, payload: JSONValue) {}
}

/// The Keychain secret store and the HTTP client provider calls share (ADR-011). The hub is built from the live
/// `[providers]` config for each ask, as on Windows, so a provider changed in Settings applies at once.
struct ProviderSetup: Sendable {
    /// The vault: values in the Keychain, metadata in the store's `secret_meta`. Every value it saves or reads is
    /// registered with `Redactor.global`, so log lines mask it.
    let secrets: SecretStore
    /// The model index and its cache file.
    let models: ModelStore
    private let http = ProviderHttp()

    /// The vault over the Keychain, its metadata in `store` (none when the store did not open), and the model index
    /// over `models` (in memory only unless a cache file is given).
    init(store: Store?, models: ModelStore = ModelStore()) {
        secrets = SecretStore(backend: KeychainSecretStore(), meta: store)
        self.models = models
    }

    /// The background model-list fetcher over this setup's vault, index and transport.
    func refresher(
        config: ConfigBox, persist: @escaping @Sendable (Config) -> Void,
        finished: @escaping @Sendable (String, String?) -> Void
    ) -> ModelRefresher {
        ModelRefresher(
            store: models, config: config, keys: secrets, vault: secrets, http: http, persist: persist,
            finished: finished)
    }

    /// The enabled providers of `providers` in fallback order, reading keys from the vault.
    func hub(_ providers: Providers) -> ProviderHub {
        ProviderHub.fromConfig(providers, keys: secrets, http: http)
    }

    /// Probes the local model servers the presets name (Settings' Probe button); nothing else is contacted.
    func detect() async -> [DetectedServer] {
        await LocalDetect.detect(http)
    }

    /// The decision engines `config` turned on; the LLM picker asks the first enabled provider.
    func engines(_ config: Config) -> [DecisionEngine] {
        DecisionEngines.build(config, keys: secrets, http: http, llm: hub(config.providers).first)
    }
}

/// Registers every built feature with its Mac platform classes. Which of them run is the config's decision
/// (`Registry.applyConfig`).
enum FeatureSetup {
    /// Adds the features to `registry`, in the order their rows are listed on a score tie.
    static func register(
        in registry: Registry, paths: Paths, providers: ProviderSetup, spotify: SpotifyClient, snip: SnipStarter
    ) async {
        let opener = SystemOpener()
        let home = paths.home.path
        let support = paths.supportDirectory
        let find = FindFeature(
            opener: opener,
            environment: FindFeature.Environment(
                home: home, snapshotFile: support.appendingPathComponent("index-files.bin"),
                volumes: { FeatureSetup.externalVolumes() }, watcher: FsEvents()))
        let features: [Feature] = [
            AppsFeature(
                catalog: ApplicationsCatalog(home: home), opener: opener,
                cacheFile: support.appendingPathComponent("apps.json")),
            find,
            NlFindFeature(index: find.index, opener: opener, home: home, engines: { providers.engines($0) }),
            RecentFeature(source: SpotlightRecents(), opener: opener),
            SysCmdFeature(exec: MacPower()),
            WebFeature(opener: opener),
            PortsFeature(os: MacProcesses()),
            MediaFeature(backend: MacMediaKeys(), opener: opener, spotify: spotify),
            CaptureFeature(transport: HttpTransport(), secrets: CaptureKeychain()),
            LinksFeature(opener: opener, home: home),
            SysSettingsFeature(opener: SystemSettingsOpener(), appearance: SystemAppearance()),
            // Rates download only from math's start task, while it is on: HTTPS, at most 64 KB, within 10 s.
            MathFeature(transport: HttpTransport(maxBody: MathFeature.maxBody)),
            DevUtilsFeature(),
            ExplainFeature(),
            SnipFeature(starter: snip),
            SnippetsFeature(file: paths.snippets, clipboard: PasteboardText()),
            EmojiFeature(),
            TranslateFeature(),
            WindowsFeature(source: MacWindows(), settings: SystemSettingsOpener()),
            ClipboardFeature(source: MacPasteboard()),
        ]
        for feature in features {
            await registry.register(feature)
        }
    }

    /// The mounted volumes that are not the startup disk: external and network drives under /Volumes.
    private static func externalVolumes() -> [String] {
        let keys: [URLResourceKey] = [.volumeIsInternalKey]
        let mounted =
            FileManager.default.mountedVolumeURLs(includingResourceValuesForKeys: keys, options: [.skipHiddenVolumes])
            ?? []
        return mounted.filter { url in
            url.path.hasPrefix("/Volumes/") && (try? url.resourceValues(forKeys: Set(keys)).volumeIsInternal) != true
        }.map(\.path)
    }
}
