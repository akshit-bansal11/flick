import Foundation

/// One decision engine as the Decision engine page shows it (`EngineView` in `commands/engines.rs`).
public struct EngineRow: Equatable, Sendable {
    /// Engine id.
    public let id: String
    /// Display title.
    public let title: String
    /// Enabled by the user.
    public let enabled: Bool
    /// Base URL; empty for `llm` and unset engines.
    public let baseUrl: String
    /// The host a key is bound to.
    public let keyHost: String?
    /// Whether the engine cannot be used without a key (Jev).
    public let needsKey: Bool
    /// Whether a key is stored for `keyHost`.
    public let keyPresent: Bool

    /// What the engine does, shown under its name; `nil` when Windows shows nothing.
    public var summary: String? {
        switch id {
        case "llm": return "Uses your Query provider (AI providers page). Receives file names only."
        case "laya":
            return "Runs locally: start laya-serve from the Laya package (see the docs page for setup), then point "
                + "this at it. Default http://localhost:8000."
        case "custom":
            return "Any server that implements /v1/systemone. Set its URL, then optionally add a key (sent only to "
                + "that host)."
        case "kev": return "A /v1/systemone server you run yourself. Set its URL below."
        case "jev": return "Hosted service at api.typesafe.ai. Needs your own key."
        default: return nil
        }
    }

    /// Shown under every base URL field: what it is for, and that typing alone saves nothing.
    public static let urlHelp =
        "Where Flick sends file names for this engine: https, or http for localhost. Saved when you press Save."

    /// Whether the engine has a base URL field.
    public var hasUrl: Bool { id != "llm" }

    /// The status beside the switch: only what the switch cannot say. Windows probes the engines; the Mac
    /// shows the stored state, so a missing key is all there is to add.
    public var status: String? {
        needsKey && !keyPresent ? "No key" : nil
    }

    /// Where its key is saved: `engine.<id>@<key host>`.
    public var secretName: SecretName? {
        keyHost.flatMap { SecretName.parse("engine.\(id)@\($0.lowercased())") }
    }
}

/// A change to one engine or to the shared limits; `nil` fields are left as they are.
public struct EnginePatch: Equatable, Sendable {
    /// Enabled.
    public var enabled: Bool?
    /// Base URL.
    public var baseUrl: String?
    /// Most candidates sent, 1 to 8.
    public var candidates: UInt32?
    /// Least score accepted, 0 to 1.
    public var threshold: Double?

    /// A patch with these values.
    public init(enabled: Bool? = nil, baseUrl: String? = nil, candidates: UInt32? = nil, threshold: Double? = nil) {
        self.enabled = enabled
        self.baseUrl = baseUrl
        self.candidates = candidates
        self.threshold = threshold
    }
}

/// The engine edits of `commands/engines.rs`.
public enum EngineSettings {
    /// Known engines and their titles, in default order.
    static let engines = [
        ("laya", "Laya"), ("kev", "Kev"), ("llm", "Your AI provider"), ("jev", "Jev"), ("custom", "Custom"),
    ]

    /// The host a key is bound to: the stored key host, else the base URL's host.
    public static func effectiveHost(_ engine: EngineEntry) -> String? {
        engine.keyHost ?? engine.baseUrl.flatMap { ProviderSettings.host(of: $0) }
    }

    private static func keyPresent(_ id: String, _ engine: EngineEntry, vault: SecretVault) -> Bool {
        guard let host = effectiveHost(engine), let name = SecretName.parse("engine.\(id)@\(host.lowercased())")
        else { return false }
        return vault.info(name).present
    }

    /// Every engine in config order. Asks the Keychain: call it off the main thread.
    public static func rows(_ config: Config, vault: SecretVault) -> [EngineRow] {
        var ids = config.decision.order
        for (id, _) in engines where !ids.contains(id) {
            ids.append(id)
        }
        return ids.compactMap { id in
            guard let title = engines.first(where: { $0.0 == id })?.1 else { return nil }
            let engine = config.decision.engines[id] ?? EngineEntry()
            return EngineRow(
                id: id, title: title, enabled: engine.enabled, baseUrl: engine.baseUrl ?? "",
                keyHost: effectiveHost(engine), needsKey: id == "jev",
                keyPresent: keyPresent(id, engine, vault: vault))
        }
    }

    /// Applies `patch` to engine `id`. Returns the keys a host change orphaned, to delete once the config is saved.
    public static func apply(
        _ patch: EnginePatch, to id: String, in config: inout Config, vault: SecretVault
    ) throws -> [SecretName] {
        guard engines.contains(where: { $0.0 == id }) else { throw SettingsError("no such engine") }
        if let candidates = patch.candidates, !(1...8).contains(candidates) {
            throw SettingsError("candidates is 1 to 8")
        }
        if let threshold = patch.threshold, !(0...1).contains(threshold) {
            throw SettingsError("threshold is 0 to 1")
        }
        var doomed: [SecretName] = []
        let old = config.decision.engines[id] ?? EngineEntry()
        var new = old
        if let raw = patch.baseUrl {
            guard id != "llm" else { throw SettingsError("this engine has no base URL") }
            let text = raw.trimmingCharacters(in: .whitespaces)
            if text.isEmpty {
                new.keyHost = nil
            } else {
                let invalid = SettingsError("base URL must be https (http only for localhost)")
                guard let url = URL(string: text), let host = ProviderSettings.host(of: text) else { throw invalid }
                do {
                    try HostBinding.check(url, boundHost: host)
                } catch {
                    throw invalid
                }
                new.keyHost = host
            }
            new.baseUrl = text
            let oldHost = effectiveHost(old)
            if oldHost != new.keyHost, let host = oldHost, let name = SecretName.parse("engine.\(id)@\(host)") {
                doomed.append(name)
            }
        }
        if let enabled = patch.enabled {
            if enabled && id == "jev" && !keyPresent(id, new, vault: vault) {
                throw SettingsError("add a key before enabling Jev")
            }
            if enabled && id == "custom" && (new.baseUrl ?? "").trimmingCharacters(in: .whitespaces).isEmpty {
                throw SettingsError("set a base URL before enabling Custom")
            }
            new.enabled = enabled
        }
        if let candidates = patch.candidates {
            config.decision.candidates = candidates
        }
        if let threshold = patch.threshold {
            config.decision.threshold = threshold
        }
        config.decision.engines[id] = new
        return doomed
    }

    /// The two limit boxes as numbers; the message names the box that does not parse.
    public static func limits(
        candidates: String, threshold: String
    ) throws -> (candidates: UInt32, threshold: Double) {
        guard let count = UInt32(candidates.trimmingCharacters(in: .whitespaces)) else {
            throw SettingsError("candidates is 1 to 8")
        }
        guard let score = Double(threshold.trimmingCharacters(in: .whitespaces)), score.isFinite else {
            throw SettingsError("threshold is 0 to 1")
        }
        return (count, score)
    }
}
