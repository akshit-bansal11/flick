import Foundation

/// The pure text of the Models page (`modelOptions.ts` and `Models.tsx`): prices in words, the cheapest-first order,
/// one pick per role and the line that sums up each provider's models.
public enum ModelPickRows {
    /// One option of a role's menu.
    public struct Option: Equatable, Sendable {
        /// The stored `<provider>/<model>`; empty for the Auto entry.
        public let value: String
        /// The menu text.
        public let label: String
    }

    /// One role's row: its menu, the warning under it, if any, and the stored pick.
    public struct Row: Equatable, Sendable {
        /// The role this row sets.
        public let role: ModelRole
        /// The row's label.
        public let label: String
        /// The line under the label.
        public let summary: String
        /// The Auto entry first, then every indexed model of the enabled providers, cheapest first within each.
        public let options: [Option]
        /// The `value` of the option that is picked; empty for Auto.
        public let selected: String
        /// Set when the picked model is known to lack what the role needs.
        public let warning: String?
    }

    /// A page section: its title and the roles in it.
    public struct Section: Equatable, Sendable {
        /// The heading.
        public let title: String
        /// The rows under it.
        public let rows: [Row]
    }

    private static let labels: [ModelRole: (label: String, summary: String)] = [
        .ask: ("Ask model", "Answers typed after ? in the bar."),
        .translate: ("Translate model", "Translates text typed after ?= in the bar."),
        .snipText: ("Text", "Used by Snip functions that send text."),
        .snipImage: ("Image", "Used by Snip functions that send a screenshot."),
        .snipVideo: ("Video", "Used by Snip functions that send a recording."),
    ]

    private static let titles: [(String, [ModelRole])] = [
        ("Ask (?)", [.ask]), ("Translate (?=)", [.translate]), ("Snip AI", [.snipText, .snipImage, .snipVideo]),
    ]

    /// `$0.5` style amounts: up to three decimals, no trailing zeros.
    private static func usd(_ value: Double) -> String {
        let text = String(format: "%.3f", value)
        var trimmed = text
        while trimmed.hasSuffix("0") { trimmed.removeLast() }
        if trimmed.hasSuffix(".") { trimmed.removeLast() }
        return "$" + trimmed
    }

    /// Price per 1M tokens in words; "price unknown" when neither the list nor the catalog gave one.
    public static func priceText(_ caps: ModelCaps) -> String {
        if caps.priceIn == nil && caps.priceOut == nil { return "price unknown" }
        if (caps.priceIn ?? 0) + (caps.priceOut ?? 0) == 0 { return "free" }
        return "\(usd(caps.priceIn ?? 0)) in, \(usd(caps.priceOut ?? 0)) out per 1M tokens"
    }

    /// The models cheapest first: input plus output price, unknown last, ties by id.
    public static func cheapestFirst(_ records: [ModelRecord]) -> [ModelRecord] {
        records.sorted { first, second in
            let (a, b) = (first.caps.rank ?? .infinity, second.caps.rank ?? .infinity)
            if a != b { return a < b }
            return Array(first.id.utf8).lexicographicallyPrecedes(Array(second.id.utf8))
        }
    }

    /// Menu text: the id, then price, image, video and effort levels.
    public static func optionText(_ record: ModelRecord) -> String {
        var tags = [priceText(record.caps)]
        if record.caps.image { tags.append("img") }
        if record.caps.video { tags.append("video") }
        if !record.caps.efforts.isEmpty { tags.append("effort " + record.caps.efforts.joined(separator: "/")) }
        return "\(record.id) (\(tags.joined(separator: ", ")))"
    }

    /// Why Auto found nothing for `role`.
    public static func noneReason(_ role: ModelRole) -> String {
        switch role.needs {
        case .none: return "Add a provider in Providers first."
        case .image: return "No image-capable model among your providers."
        case .video: return "No video-capable model among your providers."
        }
    }

    /// The warning for a picked model that cannot do what `role` needs; `nil` when it can or is unknown.
    public static func warning(_ role: ModelRole, _ caps: ModelCaps?) -> String? {
        guard let caps else { return nil }
        let lacking: String?
        switch role.needs {
        case .image where !caps.image: lacking = "images"
        case .video where !caps.video: lacking = "video"
        default: lacking = nil
        }
        return lacking.map { "This model may not read \($0). It is sent anyway; failures come from the provider." }
    }

    /// The Auto entry: the model the cheapest rule picks now, or why none qualifies.
    static func autoText(
        _ role: ModelRole, _ index: ModelIndex, enabled: [String], titles: [String: String]
    ) -> String {
        guard let auto = ModelResolve.resolve(index, enabled: enabled, role: role, pick: nil) else {
            return "Auto: none. \(noneReason(role))"
        }
        let name = titles[auto.provider] ?? auto.provider
        let price = index.caps(auto.provider, auto.model).map { " (\(priceText($0)))" } ?? ""
        return "Auto: \(name) \u{00B7} \(auto.model)\(price)"
    }

    /// The sections and rows of the page. `providers` are the Providers page rows (titles and the enabled flag); only
    /// enabled providers with indexed models are listed. Empty when no provider is enabled.
    public static func sections(_ config: Config, _ index: ModelIndex, providers: [ProviderRow]) -> [Section] {
        let enabled = ModelRoute.enabledIds(config)
        guard !enabled.isEmpty else { return [] }
        let names = Dictionary(providers.map { ($0.id, $0.title) }, uniquingKeysWith: { first, _ in first })
        return titles.map { title, roles in
            Section(
                title: title,
                rows: roles.map { role in
                    let stored = config.pick(role)
                    let parts = stored.flatMap(ModelResolve.split)
                    let known = parts.flatMap { index.caps($0.provider, $0.model) }
                    let usable = known != nil && parts.map { enabled.contains($0.provider) } == true
                    var options = [
                        Option(value: "", label: autoText(role, index, enabled: enabled, titles: names))
                    ]
                    for id in enabled {
                        for record in cheapestFirst(index.providers[id] ?? []) {
                            let label = "\(names[id] ?? id): \(optionText(record))"
                            options.append(Option(value: "\(id)/\(record.id)", label: label))
                        }
                    }
                    let text = labels[role] ?? (role.rawValue, "")
                    return Row(
                        role: role, label: text.label, summary: text.summary, options: options,
                        selected: usable ? stored ?? "" : "", warning: usable ? warning(role, known) : nil)
                })
        }
    }

    /// The line under a provider on the Models page: how many models, and when they were read.
    public static func detected(_ index: ModelIndex, _ id: String) -> String {
        let count = index.providers[id]?.count ?? 0
        let when = index.fetched[id].map { ", updated " + String($0.prefix(10)) } ?? ""
        return "\(count) models\(when)."
    }

    /// The Providers page line: counts and capabilities of the detected models, or nothing before a first fetch.
    public static func summary(_ index: ModelIndex, _ id: String) -> String? {
        guard let records = index.providers[id] else { return nil }
        let image = records.filter { $0.caps.image }.count
        let video = records.filter { $0.caps.video }.count
        return "\(records.count) models detected, \(image) read images, \(video) read video"
    }

    /// A failed fetch in words, from the code the refresher reports.
    public static func errorText(_ code: String) -> String {
        switch code {
        case "no_key": return "Add a key to detect models."
        case "host_mismatch": return "The saved key belongs to another host. Add the key again."
        case "no_models": return "The provider returned no models."
        default: return "Could not reach the provider to detect models."
        }
    }
}
