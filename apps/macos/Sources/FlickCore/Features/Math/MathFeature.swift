import Foundation

/// Inline math, units, time zones and ECB currency rates (`crates/features/src/math/mod.rs`). The item's
/// `payload.value` is the plain result; on `copyResult` the shell copies it and `execute` answers `.copied`.
public final class MathFeature: Feature, @unchecked Sendable {
    /// Refetch when the cache is older than a day (the ECB publishes once per working day).
    static let maxAgeMs: Int64 = 24 * 3_600_000
    /// Waits after a failed fetch: 1 min, 5 min, then a day.
    static let retryMs: [Int64] = [60_000, 300_000, maxAgeMs]
    /// The ECB file is a few KB; anything bigger is not it.
    public static let maxBody = 64 * 1024

    private let transport: CaptureTransport?
    private let clock: UnixClock
    private let sleep: @Sendable (Int64) async throws -> Void
    private let rates = Locked<MathRates?>(nil)

    /// Waits `milliseconds`; throws once the task is cancelled.
    public static func realSleep(_ milliseconds: Int64) async throws {
        try await Task.sleep(nanoseconds: UInt64(min(max(milliseconds, 0), 1 << 40)) * 1_000_000)
    }

    /// The feature fetching rates through `transport` (`nil`: cached rates only), timed by `clock`; `sleep` waits
    /// the given milliseconds and throws once cancelled.
    public init(
        transport: CaptureTransport?, clock: UnixClock = SystemUnixClock(),
        sleep: @escaping @Sendable (Int64) async throws -> Void = { try await MathFeature.realSleep($0) }
    ) {
        self.transport = transport
        self.clock = clock
        self.sleep = sleep
    }

    /// `math`.
    public let id = "math"
    /// Name on the Features page.
    public let title = "Inline math and units"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "Results while you type after `=`: math, units, time zones and currency."
    /// On by default.
    public let defaultEnabled = true
    /// Commands and calc.
    public let modes: [SearchMode] = [.command, .calc]
    /// Whether to fetch rates.
    public let settingsSchema = SettingsSchema(fields: [
        Field(
            key: "currency_refresh", label: "Update currency rates",
            help: "Fetch ECB rates once a day. Off uses the last saved rates.", kind: .bool,
            defaultValue: .bool(true), restart: true)
    ])

    public func start(_ ctx: FeatureCtx) throws {
        let network = ctx.options(id)["currency_refresh"]?.bool ?? true
        let store = ctx.store
        ctx.tasks.spawn { [self] in
            CalcZones.warm()
            await refresh(store: store, network: network)
        }
    }

    public func stop() {
        rates.withLock { $0 = nil }
    }

    /// Cached rates of the latest ECB date, plus EUR = 1; `nil` when there are none.
    static func cached(_ store: Store) -> MathRates? {
        guard let rows = try? store.ratesLoad(), let latest = rows.map(\.rateDate).max() else { return nil }
        // Only the latest date: currencies the ECB dropped keep older rows that must not mix in.
        let current = rows.filter { $0.rateDate == latest }
        var perEur = Dictionary(current.map { ($0.currency, $0.perEur) }, uniquingKeysWith: { first, _ in first })
        perEur["EUR"] = 1
        return MathRates(date: latest, fetchedAt: current.map(\.fetchedAt).max() ?? 0, perEur: perEur)
    }

    /// Cache first, then at most one fetch a day, never on the keystroke path.
    func refresh(store: Store?, network: Bool) async {
        if let store, let saved = MathFeature.cached(store) {
            rates.withLock { $0 = saved }
        }
        guard network, let transport else { return }
        var failures = 0
        while !Task.isCancelled {
            let fetchedAt = rates.withLock { $0?.fetchedAt }
            let age = fetchedAt.map { clock.unixMs() - $0 } ?? Int64.max
            var wait = MathFeature.maxAgeMs - age
            if age >= MathFeature.maxAgeMs {
                if let fresh = try? await fetch(transport) {
                    failures = 0
                    store?.ratesUpsert(
                        fresh.perEur.map { code, perEur in
                            RateRow(currency: code, perEur: perEur, rateDate: fresh.date, fetchedAt: fresh.fetchedAt)
                        })
                    rates.withLock { $0 = fresh }
                    wait = MathFeature.maxAgeMs
                } else {
                    wait = MathFeature.retryMs[min(failures, MathFeature.retryMs.count - 1)]
                    failures += 1
                }
            }
            do {
                try await sleep(wait)
            } catch {
                return
            }
        }
    }

    private func fetch(_ transport: CaptureTransport) async throws -> MathRates {
        guard let url = URL(string: MathRates.url) else { throw FeatureError.other("bad rates URL") }
        let reply = try await transport.send(CaptureRequest(method: "GET", url: url))
        guard (200..<300).contains(reply.status) else { throw FeatureError.other("rates fetch failed") }
        guard reply.body.count <= MathFeature.maxBody else { throw FeatureError.other("response too large") }
        return try MathRates.parse(String(decoding: reply.body, as: UTF8.self), fetchedAt: clock.unixMs())
    }

    private static func norm(_ text: String) -> String {
        text.split(whereSeparator: \.isWhitespace).joined(separator: " ")
    }

    /// Row `row` of the answer to `text`; later rows rank lower, so they keep their order.
    private static func item(_ text: String, _ value: String, _ subtitle: String, row: Int = 0) -> Item {
        Item(
            id: row == 0 ? "math:\(text)" : "math:\(text)#\(row)", kind: .result, title: value, subtitle: subtitle,
            score: 1000 - Float(row), source: "math", actions: [.copyResult],
            payload: .object(["value": .string(value)]))
    }

    public func query(_ input: Input) -> [Item] {
        let text = input.text.trimmingCharacters(in: .whitespacesAndNewlines)
        // Cheap reject before the clock or the evaluator.
        guard text.utf8.contains(where: { (48...57).contains($0) }) || text.lowercased().hasPrefix("now ") else {
            return []
        }
        let now = clock.unixMs()
        if let current = rates.withLock({ $0 }), let ask = current.ask(text),
            let amount = current.convert(ask.amount, from: ask.from, to: ask.to)
        {
            let subtitle = current.subtitle(MathFeature.norm(text), nowMs: now)
            return [MathFeature.item(text, MathRates.format(amount, ask.to), subtitle)]
        }
        if let zones = CalcZones.convert(text, nowMs: now) {
            let subtitle = zones.note.isEmpty ? MathFeature.norm(text) : "\(MathFeature.norm(text)) · \(zones.note)"
            return zones.rows.enumerated().map { MathFeature.item(text, $1, subtitle, row: $0) }
        }
        guard let value = CalcEval.evaluate(text) else { return [] }
        return [MathFeature.item(text, value, MathFeature.norm(text))]
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .copyResult else { throw FeatureError.other("unsupported action") }
        return .copied
    }
}
