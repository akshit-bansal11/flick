import Foundation

/// A resolved provider and model.
public struct ResolvedModel: Equatable, Sendable {
    /// Provider id.
    public let provider: String
    /// Model id.
    public let model: String
    /// True when chosen by the cheapest rule, false for an explicit pick (pinned).
    public let auto: Bool

    /// `<provider>/<model>`.
    public var id: String { "\(provider)/\(model)" }
}

/// The pick rule (`resolve` in `models.rs`).
public enum ModelResolve {
    /// A model that meets a role's needs, with the key it is ranked by.
    private struct Candidate {
        let rank: Double
        let position: Int
        let provider: String
        let model: String

        /// Rank first, then provider order, then id by bytes.
        func precedes(_ other: Candidate) -> Bool {
            if rank != other.rank { return rank < other.rank }
            if position != other.position { return position < other.position }
            return Array(model.utf8).lexicographicallyPrecedes(Array(other.model.utf8))
        }
    }

    /// Splits a pick at the first `/`; `nil` when it has none.
    static func split(_ pick: String) -> (provider: String, model: String)? {
        guard let slash = pick.firstIndex(of: "/") else { return nil }
        return (String(pick[..<slash]), String(pick[pick.index(after: slash)...]))
    }

    private static func meets(_ role: ModelRole, _ caps: ModelCaps) -> Bool {
        switch role.needs {
        case .none: return true
        case .image: return caps.image
        case .video: return caps.video
        }
    }

    /// Resolves `role`. `enabled` is the provider order. An explicit `pick` (`<provider>/<model>`) whose provider is
    /// enabled and whose model is indexed wins and is pinned. Otherwise the cheapest enabled model that meets the
    /// role's needs; an unknown price ranks last, and ties go to provider order, then id.
    public static func resolve(
        _ index: ModelIndex, enabled: [String], role: ModelRole, pick: String?
    ) -> ResolvedModel? {
        if let pick, let (provider, model) = split(pick), enabled.contains(provider),
            index.caps(provider, model) != nil
        {
            return ResolvedModel(provider: provider, model: model, auto: false)
        }
        var best: Candidate?
        for (position, provider) in enabled.enumerated() {
            for record in index.providers[provider] ?? [] where meets(role, record.caps) {
                let rank = record.caps.rank ?? Double.infinity
                let next = Candidate(rank: rank, position: position, provider: provider, model: record.id)
                if best.map(next.precedes) ?? true {
                    best = next
                }
            }
        }
        return best.map { ResolvedModel(provider: $0.provider, model: $0.model, auto: true) }
    }
}
