import Foundation

/// Where the current ask is.
public enum AskStatus: Equatable, Sendable {
    /// Nothing asked yet, or cancelled.
    case idle
    /// Waiting for, or receiving, the answer.
    case streaming
    /// The answer is complete.
    case done
    /// The ask failed; `AskState.error` says why.
    case error
}

/// The Ask view's state (`QueryState` in `apps/desktop/src/launcher/reducer.ts`).
public struct AskState: Equatable, Sendable {
    /// Where the ask is.
    public var status = AskStatus.idle
    /// The answer so far: untrusted model output, shown and never acted on.
    public var text = ""
    /// Id of the provider answering.
    public var provider: String?
    /// Model answering.
    public var model: String?
    /// The error shown, without secrets or response bodies.
    public var error: String?
    /// The error's code, for example `no_provider`.
    public var errorCode: String?
    /// True while the model reasons and no text has come.
    public var thinking = false
    /// The chosen effort: `Thinking.auto` or a level.
    public var effort = Thinking.auto

    /// An idle ask keeping the chosen `effort`.
    public init(effort: String = Thinking.auto) {
        self.effort = effort
    }
}

/// One model of an enabled provider that Cmd+T can pick (`ThinkingMode` of `commands/providers.rs`).
public struct ThinkingMode: Equatable, Sendable {
    /// `provider/model`.
    public let id: String
    /// Provider id.
    public let providerId: String
    /// Provider title.
    public let providerLabel: String
    /// Model name.
    public let model: String
    /// True for a server on this machine.
    public let local: Bool
    /// Effort levels the model takes; empty when it has no reasoning control.
    public let efforts: [String]

    /// A mode with these values.
    public init(providerId: String, providerLabel: String, model: String, local: Bool, efforts: [String]) {
        id = "\(providerId)/\(model)"
        self.providerId = providerId
        self.providerLabel = providerLabel
        self.model = model
        self.local = local
        self.efforts = efforts
    }
}

/// Thinking modes and efforts (`commands/providers.rs` and `apps/desktop/src/query/effort.ts`).
public enum Thinking {
    /// No effort parameter is sent.
    public static let auto = "auto"

    /// One mode per model of each enabled provider, in fallback order: its model, its shortlist, and the model the user
    /// picked for Ask. Blank and repeated models are skipped. Efforts are what the model index knows (none when the
    /// model is not indexed) and only for a preset that can send an effort.
    public static func modes(_ settings: Config, _ index: ModelIndex) -> [ThinkingMode] {
        let config = settings.providers
        let picked = settings.pick(.ask).flatMap(ModelResolve.split)
        var modes: [ThinkingMode] = []
        for id in config.order {
            guard let entry = config.entries[id], entry.enabled,
                let preset = ProviderPresets.find(id) ?? ProviderPresets.find("custom")
            else { continue }
            var seen = Set<String>()
            let extra = picked.flatMap { $0.provider == id ? $0.model : nil }
            for raw in [entry.model] + entry.models + [extra].compactMap({ $0 }) {
                let model = raw.trimmingCharacters(in: .whitespaces)
                guard !model.isEmpty, seen.insert(model).inserted else { continue }
                let efforts = preset.supportsEffort ? index.caps(id, model)?.efforts ?? [] : []
                modes.append(
                    ThinkingMode(
                        providerId: id, providerLabel: preset.title, model: model, local: preset.group == .local,
                        efforts: efforts))
            }
        }
        return modes
    }

    /// The stored pick when it is still a mode, else the cheapest capable model when it is one, else the first mode;
    /// `nil` when there are none.
    public static func selected(_ config: Config, _ index: ModelIndex, _ modes: [ThinkingMode]) -> String? {
        let stored = config.pick(.ask)
        let auto = ModelResolve.resolve(index, enabled: ModelRoute.enabledIds(config), role: .ask, pick: stored)
        let found = [stored, auto?.id].compactMap { $0 }.first { id in modes.contains { $0.id == id } }
        return found ?? modes.first?.id
    }

    /// The mode with `id`, else the first one (the ask path falls back the same way).
    public static func pick(_ modes: [ThinkingMode], _ id: String?) -> ThinkingMode? {
        modes.first { $0.id == id } ?? modes.first
    }

    /// The stored level when the model supports it, else `auto`.
    public static func effective(_ efforts: [String], _ stored: String) -> String {
        efforts.contains(stored) ? stored : auto
    }

    /// The next of `auto` and the model's levels, wrapping; `nil` when the model has no levels.
    public static func next(_ efforts: [String], _ stored: String) -> String? {
        guard !efforts.isEmpty else { return nil }
        let cycle = [auto] + efforts
        let at = cycle.firstIndex(of: effective(efforts, stored)) ?? 0
        return cycle[(at + 1) % cycle.count]
    }
}
