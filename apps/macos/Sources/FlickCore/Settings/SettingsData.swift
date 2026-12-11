import Foundation

/// Everything the Settings pages draw, read at once so a page is built without waiting: the config, the features
/// with their schemas, and the providers, engines and integration secrets as metadata (never a value).
public struct SettingsData: Sendable {
    /// The config the pages show.
    public var config: Config
    /// Every registered feature, in registration order.
    public var features: [FeatureView]
    /// Providers in page order.
    public var providers: [ProviderRow]
    /// Decision engines in config order.
    public var engines: [EngineRow]
    /// Whether each integration secret (by full name) is stored.
    public var secrets: [String: Bool]

    /// Data with these values.
    public init(
        config: Config, features: [FeatureView] = [], providers: [ProviderRow] = [], engines: [EngineRow] = [],
        secrets: [String: Bool] = [:]
    ) {
        self.config = config
        self.features = features
        self.providers = providers
        self.engines = engines
        self.secrets = secrets
    }

    /// The feature `id`, when it is registered.
    public func feature(_ id: String) -> FeatureView? {
        features.first { $0.id == id }
    }

    /// Whether the secret `name` is stored.
    public func stored(_ name: SecretName?) -> Bool {
        name.map { secrets[$0.full] ?? false } ?? false
    }

    /// Reads the features from `registry` and the secret metadata from `vault`, the Keychain calls off the main
    /// thread.
    public static func load(config: Config, registry: Registry, vault: SecretVault) async -> SettingsData {
        let features = await registry.views(config)
        return await onBackground {
            var data = SettingsData.metadata(config: config, vault: vault)
            data.features = features
            return data
        }
    }

    /// The config with provider, engine and integration metadata from `vault`. Blocks on the Keychain.
    public static func metadata(config: Config, vault: SecretVault) -> SettingsData {
        let hooks = config.integrations.webhooks.map { IntegrationSettings.webhookSecret($0) }
        var secrets: [String: Bool] = [:]
        let media = [SpotifyClient.refreshName, SpotifyClient.youtubeName]
        for name in ([IntegrationSettings.notionSecret] + media + hooks).compactMap({ $0 }) {
            secrets[name.full] = vault.info(name).present
        }
        return SettingsData(
            config: config, providers: ProviderSettings.rows(config, vault: vault),
            engines: EngineSettings.rows(config, vault: vault), secrets: secrets)
    }
}
