import Foundation

/// How a request is sent for one role (`Route` in `commands/models.rs`).
public enum ModelRoute: Equatable, Sendable {
    /// The user's pick: this provider and model only, no fallback, its errors shown as they are.
    case pinned(provider: String, model: String)
    /// The cheapest capable model first; the other providers stay as fallback.
    case auto(provider: String, model: String)
    /// Nothing resolved (an empty index): the hub's own order and models.
    case unrouted

    /// `<provider>/<model>` of a resolved route.
    public var id: String? {
        switch self {
        case .pinned(let provider, let model), .auto(let provider, let model): return "\(provider)/\(model)"
        case .unrouted: return nil
        }
    }

    /// The route for a `resolve` result: an explicit pick is pinned, a cheapest-rule pick is auto (this includes a
    /// stale pick, which `resolve` already replaced by the cheapest model).
    public static func of(_ resolved: ResolvedModel?) -> ModelRoute {
        guard let resolved else { return .unrouted }
        return resolved.auto
            ? .auto(provider: resolved.provider, model: resolved.model)
            : .pinned(provider: resolved.provider, model: resolved.model)
    }

    /// Provider ids that are enabled, in fallback order.
    public static func enabledIds(_ config: Config) -> [String] {
        config.providers.order.filter { config.providers.entries[$0]?.enabled == true }
    }

    /// The route of `role` from the config pick. `bar` is the thinking mode the Ask bar sends: it is a choice only
    /// when it differs from the cheapest model (the bar shows the default too).
    public static func forRole(
        _ config: Config, _ index: ModelIndex, _ role: ModelRole, bar: String? = nil
    ) -> ModelRoute {
        let enabled = enabledIds(config)
        let cheapest = ModelResolve.resolve(index, enabled: enabled, role: role, pick: nil)?.id
        let chosen = bar.flatMap { $0 == cheapest ? nil : $0 }
        return of(ModelResolve.resolve(index, enabled: enabled, role: role, pick: chosen ?? config.pick(role)))
    }

    /// Sends `request` along this route. A route that cannot be built (provider off, bad URL) falls back to the hub's
    /// plain order.
    public func ask(
        _ hub: ProviderHub, _ request: ChatRequest, emit: @escaping @Sendable (HubEvent) -> Void
    ) async {
        switch self {
        case .pinned(let provider, let model):
            if let built = hub.withModel(provider, model) {
                await hub.askPinned(request, built, emit: emit)
            } else {
                await hub.ask(request, emit: emit)
            }
        case .auto(let provider, let model):
            await hub.ask(request, first: hub.withModel(provider, model), emit: emit)
        case .unrouted:
            await hub.ask(request, emit: emit)
        }
    }
}
