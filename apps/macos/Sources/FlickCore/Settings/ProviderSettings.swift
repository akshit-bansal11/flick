import Foundation

/// One provider as the Providers page shows it (`ProviderView` in `commands/providers.rs`). It carries key
/// metadata only, never a key.
public struct ProviderRow: Equatable, Sendable {
    /// Provider id.
    public let id: String
    /// Display title.
    public let title: String
    /// The page section it is listed in.
    public let group: ProviderGroup
    /// Enabled by the user.
    public let enabled: Bool
    /// Base URL.
    public let baseUrl: String
    /// Model name.
    public let model: String
    /// Extra models.
    public let models: [String]
    /// Whether the provider cannot be used without a key.
    public let keyRequired: Bool
    /// The stored key's metadata; `nil` when no key is stored.
    public let key: SecretInfo?
    /// Whether an effort level may be sent.
    public let supportsEffort: Bool
    /// The stored effort override: `fast`, `think` or `nil` (auto).
    public let effort: String?

    /// The base URL's host; empty when it has none.
    public var host: String { ProviderSettings.host(of: baseUrl) ?? "" }

    /// The line under the title (`describe` in Providers.tsx).
    public var summary: String {
        if keyRequired { return "Uses your own API key, sent only to \(host)." }
        if group == .local { return "Runs on this Mac at \(host)." }
        return "Free gateway at \(host). No key needed."
    }

    /// The status pill's text; `reachable` is the probe's answer, `nil` before a probe.
    public func status(reachable: Bool?) -> String {
        if keyRequired { return key == nil ? "No key" : "Key saved" }
        guard let reachable else { return "Not probed" }
        return reachable ? "Detected" : "Not running"
    }

    /// Where a key for this provider is saved: the stored key's own name, else `provider.<id>@<base URL host>`.
    public var secretName: SecretName? {
        key.flatMap { SecretName.parse($0.name) } ?? SecretName.provider(id, host: host.lowercased())
    }
}

/// A change to one provider; `nil` fields are left as they are.
public struct ProviderPatch: Equatable, Sendable {
    /// Enabled.
    public var enabled: Bool?
    /// Base URL.
    public var baseUrl: String?
    /// Model name.
    public var model: String?
    /// Extra models.
    public var models: [String]?
    /// Effort: empty for auto, `fast` or `think`.
    public var effort: String?

    /// A patch with these values.
    public init(
        enabled: Bool? = nil, baseUrl: String? = nil, model: String? = nil, models: [String]? = nil,
        effort: String? = nil
    ) {
        self.enabled = enabled
        self.baseUrl = baseUrl
        self.model = model
        self.models = models
        self.effort = effort
    }
}

/// The provider edits of `commands/providers.rs`: the same rules, run on a `Config` the caller saves.
public enum ProviderSettings {
    /// Most extra models kept, and the longest model name.
    static let maxModels = 20
    static let maxModelLength = 100
    /// The effort choices a provider row offers, as stored: auto (empty), fast, think.
    public static let efforts: [(value: String, label: String)] = [("", "Auto"), ("fast", "Fast"), ("think", "Think")]

    /// The section titles, in page order.
    public static let groups: [(group: ProviderGroup, title: String)] = [
        (.local, "Local"), (.freeGateway, "Free gateways"), (.ownKey, "Your own key"),
    ]

    /// The host of `url`, without IPv6 brackets; `nil` when it has none.
    public static func host(of url: String) -> String? {
        guard let parsed = URL(string: url.trimmingCharacters(in: .whitespaces)), parsed.scheme != nil else {
            return nil
        }
        let host = HostBinding.hostName(of: parsed)
        return host.isEmpty ? nil : host
    }

    /// The preset of `id`; unknown ids use Custom, as on Windows.
    static func preset(_ id: String) -> ProviderPreset? {
        ProviderPresets.find(id) ?? ProviderPresets.find("custom")
    }

    /// The config entry of `id`, or one made from its preset; `nil` for an unknown id with no entry.
    public static func entry(_ config: Config, _ id: String) -> ProviderEntry? {
        if let entry = config.providers.entries[id] {
            return entry
        }
        guard let preset = ProviderPresets.find(id) else { return nil }
        var entry = ProviderEntry()
        entry.wire = preset.wire == .anthropic ? "anthropic" : "openai"
        entry.baseUrl = preset.defaultBaseUrl
        return entry
    }

    /// The host a key for `id` is bound to: the stored `key_host`, else the preset's host, else the base URL's.
    public static func expectedHost(_ config: Config, _ id: String) -> String? {
        guard let entry = entry(config, id) else { return nil }
        if let bound = entry.keyHost {
            return bound
        }
        return host(of: ProviderPresets.find(id)?.defaultBaseUrl ?? "") ?? host(of: entry.baseUrl)
    }

    /// The config order first, then the remaining presets, then the remaining entries.
    public static func orderedIds(_ config: Config) -> [String] {
        var ids: [String] = []
        let all = config.providers.order + ProviderPresets.all.map(\.id) + config.providers.entries.keys.sorted()
        for id in all where !ids.contains(id) {
            ids.append(id)
        }
        return ids
    }

    /// Every provider in page order with its key metadata. Asks the Keychain: call it off the main thread.
    public static func rows(_ config: Config, vault: SecretVault) -> [ProviderRow] {
        orderedIds(config).compactMap { id in
            guard let entry = entry(config, id), let preset = preset(id) else { return nil }
            let name = expectedHost(config, id).flatMap { SecretName.provider(id, host: $0.lowercased()) }
            let key = name.map { vault.info($0) }.flatMap { $0.present ? $0 : nil }
            return ProviderRow(
                id: id, title: ProviderPresets.find(id)?.title ?? id, group: preset.group, enabled: entry.enabled,
                baseUrl: entry.baseUrl, model: entry.model, models: entry.models, keyRequired: preset.keyRequired,
                key: key, supportsEffort: preset.supportsEffort, effort: entry.effort)
        }
    }

    /// Applies `patch` to provider `id`. A base URL must be https (http only for this machine); when its host
    /// changes, the key bound to the old host is deleted from `vault` (ADR-011 rule 6) and the binding moves to the
    /// new host. Returns true when the user must enter a key again.
    @discardableResult
    public static func apply(
        _ patch: ProviderPatch, to id: String, in config: inout Config, vault: SecretVault
    ) throws -> Bool {
        guard let old = entry(config, id) else { throw SettingsError("no such provider") }
        var new = old
        if let enabled = patch.enabled {
            new.enabled = enabled
        }
        if let model = patch.model {
            new.model = model.trimmingCharacters(in: .whitespaces)
        }
        if let models = patch.models {
            let cleaned = models.map { String($0.trimmingCharacters(in: .whitespaces).prefix(maxModelLength)) }
            new.models = Array(cleaned.filter { !$0.isEmpty }.prefix(maxModels))
        }
        if let effort = patch.effort {
            guard ["", "fast", "think"].contains(effort) else { throw SettingsError("effort is fast or think") }
            new.effort = effort.isEmpty ? nil : effort
        }
        var keyNeeded = false
        if let raw = patch.baseUrl {
            let text = raw.trimmingCharacters(in: .whitespaces)
            let invalid = SettingsError("base URL must be https (http only for localhost)")
            guard let url = URL(string: text), let newHost = host(of: text) else { throw invalid }
            do {
                try HostBinding.check(url, boundHost: newHost)
            } catch {
                throw invalid
            }
            new.baseUrl = text
            let moved = host(of: old.baseUrl)?.lowercased() != newHost.lowercased()
            keyNeeded = HostBinding.onBaseUrlChange(
                vault: vault, id: id, oldBaseUrl: old.baseUrl, oldKeyHost: old.keyHost, newBaseUrl: text)
            // Custom starts unbound (an empty key host): its first URL picks the host its key is bound to.
            if moved || (new.keyHost ?? "").isEmpty {
                new.keyHost = newHost
            }
        }
        config.providers.entries[id] = new
        if !config.providers.order.contains(id) {
            config.providers.order.append(id)
        }
        return keyNeeded
    }

    /// Moves provider `id` one place up (`-1`) or down (`1`) among the providers of its own group, as the Windows
    /// arrows do. Nothing happens at the group's edge.
    public static func move(_ id: String, by step: Int, in config: inout Config) {
        let ids = orderedIds(config)
        let group = { (id: String) in preset(id)?.group }
        guard let from = ids.firstIndex(of: id) else { return }
        var to = from + step
        while ids.indices.contains(to) && group(ids[to]) != group(id) {
            to += step
        }
        guard ids.indices.contains(to) else { return }
        var order = ids
        order.insert(order.remove(at: from), at: to)
        for each in order where config.providers.entries[each] == nil {
            config.providers.entries[each] = entry(config, each)
        }
        config.providers.order = order
    }

    /// Writes the key host of provider `id` after its first key is saved, so requests can find the key.
    public static func bindKeyHost(_ id: String, host: String, in config: inout Config) {
        guard var entry = entry(config, id), entry.keyHost == nil else { return }
        entry.keyHost = host
        config.providers.entries[id] = entry
        if !config.providers.order.contains(id) {
            config.providers.order.append(id)
        }
    }
}
