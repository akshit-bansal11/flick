import Foundation

/// One place a capture can go.
public struct CaptureTarget: Equatable, Sendable {
    /// `obsidian`, `markdown`, `notion` or `webhook.<name>`.
    public var id: String
    /// Row title.
    public var title: String
}

/// Quick capture: `log 250 lunch`, `note ...`, `todo ...` go to Obsidian, a Markdown file, Notion or a webhook.
/// `query` reads the config and parses text: one row per configured target, no I/O. Files and the network are
/// touched only in `execute`, off the keystroke path. Text that looks like a secret is blocked before anything is
/// written or sent. The optional provider fill of the Windows app arrives with the provider hub (step 6.2); until
/// then an unclear log line is captured as typed.
public final class CaptureFeature: Feature, @unchecked Sendable {
    static let blockedTitle = "Blocked: looks like a secret"

    /// Today and the time of day, in the local zone.
    public static let systemNow: @Sendable () -> (date: CivilDate, time: ClockTime) = {
        let parts = Calendar.current.dateComponents([.year, .month, .day, .hour, .minute], from: Date())
        return (
            CivilDate(parts.year ?? 1970, parts.month ?? 1, parts.day ?? 1),
            ClockTime(parts.hour ?? 0, parts.minute ?? 0)
        )
    }

    private let sender: CaptureSender
    private let secrets: CaptureSecrets
    private let now: @Sendable () -> (date: CivilDate, time: ClockTime)
    private let config = Locked<ConfigBox?>(nil)
    private let notionCache = Locked<(database: String, schema: NotionSchema)?>(nil)

    /// The feature sending through `transport`, reading secrets through `secrets`. `sleep` waits between retries.
    public init(
        transport: CaptureTransport, secrets: CaptureSecrets,
        now: @escaping @Sendable () -> (date: CivilDate, time: ClockTime) = CaptureFeature.systemNow,
        sleep: @escaping @Sendable (UInt64) async -> Void = { try? await Task.sleep(nanoseconds: $0 * 1_000_000) }
    ) {
        self.sender = CaptureSender(transport: transport, sleep: sleep)
        self.secrets = secrets
        self.now = now
    }

    /// `capture`.
    public let id = "capture"
    /// Name on the Features page.
    public let title = "Quick capture"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary =
        "\"log 250 lunch\", \"note ...\", \"todo ...\" go to Obsidian, a Markdown file, Notion or a webhook."
    /// On by default.
    public let defaultEnabled = true
    /// Commands.
    public let modes: [SearchMode] = [.command]
    /// No options; targets live under Integrations.
    public let settingsSchema = SettingsSchema()

    public func start(_ ctx: FeatureCtx) throws {
        config.withLock { $0 = ctx.config }
    }

    public func stop() {
        config.withLock { $0 = nil }
        notionCache.withLock { $0 = nil }
    }

    /// The configured, enabled targets, in a fixed order.
    public static func targets(_ config: Config) -> [CaptureTarget] {
        let integrations = config.integrations
        var found: [CaptureTarget] = []
        if !integrations.obsidianVault.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            found.append(CaptureTarget(id: "obsidian", title: "Add to Obsidian daily note"))
        }
        let file = integrations.markdownFile.trimmingCharacters(in: .whitespacesAndNewlines)
        let name = (file as NSString).lastPathComponent
        if !name.isEmpty && name != "/" {
            found.append(CaptureTarget(id: "markdown", title: "Append to \(name)"))
        }
        if !integrations.notionDatabaseId.isEmpty {
            found.append(CaptureTarget(id: "notion", title: "Add to Notion"))
        }
        for hook in integrations.webhooks where hook.enabled && !hook.host.isEmpty {
            found.append(CaptureTarget(id: "webhook.\(hook.name)", title: "Send to \(hook.name)"))
        }
        return found
    }

    private func row(_ id: String, _ title: String, _ subtitle: String, _ payload: JSONValue, actions: Bool) -> Item {
        Item(
            id: id, kind: .capture, title: title, subtitle: subtitle, score: 1.0, source: "capture",
            actions: actions ? [.primary] : [], payload: payload)
    }

    public func query(_ input: Input) -> [Item] {
        guard let split = CaptureParse.splitKeyword(input.text), !split.rest.isEmpty,
            let box = config.withLock({ $0 })
        else { return [] }
        let (kind, rest) = (split.kind, split.rest)
        if SecretDetector.looksSecret(rest) != nil {
            return [
                row(
                    "capture:blocked", CaptureFeature.blockedTitle,
                    "Not captured. Remove the key or token from the text.", .object(["blocked": .bool(true)]),
                    actions: false)
            ]
        }
        let targets = CaptureFeature.targets(box.current)
        if targets.isEmpty {
            return [
                row(
                    "capture:setup", "Set up quick capture", "Pick Obsidian, a Markdown file, Notion or a webhook",
                    .object(["open_settings": .string("integrations")]), actions: true)
            ]
        }
        let preview = CaptureParse.parse(kind, rest, today: now().date).preview
        let raw = input.text.trimmingCharacters(in: .whitespacesAndNewlines)
        return targets.map { target in
            row(
                "capture:\(target.id)", target.title, preview,
                .object(["target": .string(target.id), "raw": .string(raw)]), actions: true)
        }
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .primary else { throw FeatureError.other("unsupported action") }
        if item.payload.string("open_settings") != nil {
            return .done
        }
        guard let box = config.withLock({ $0 }) else { throw FeatureError.other("Quick capture is off") }
        let target = item.payload.string("target") ?? ""
        let raw = item.payload.string("raw") ?? ""
        guard let split = CaptureParse.splitKeyword(raw) else { throw FeatureError.other("Nothing to capture") }
        let (kind, rest) = (split.kind, split.rest)
        // The secret check runs before any write or send, and again here so a forged row is refused too.
        if item.payload.string("blocked") != nil || SecretDetector.looksSecret(rest) != nil {
            throw FeatureError.secretBlocked("capture")
        }
        let moment = now()
        var parsed = CaptureParse.parse(kind, rest, today: moment.date)
        if parsed.text.isEmpty {
            parsed.text = rest
        }
        let current = box.current
        guard CaptureFeature.targets(current).contains(where: { $0.id == target }) else {
            throw FeatureError.other(CaptureError.notConfigured("That target is not set up").description)
        }
        do {
            try await deliver(current, target, parsed, moment)
        } catch let error as CaptureError {
            throw FeatureError.other(error.description)
        }
        return .hideLauncher
    }

    private func deliver(
        _ config: Config, _ target: String, _ parsed: CaptureParsed, _ moment: (date: CivilDate, time: ClockTime)
    ) async throws {
        let line = parsed.line(now: moment.time)
        switch target {
        case "obsidian":
            let day = parsed.date ?? moment.date
            try await onBackground { Result { try ObsidianNote.append(config, day, line) } }.get()
        case "markdown":
            let file = config.integrations.markdownFile
            try await onBackground { Result { try MarkdownFile.append(file, line) } }.get()
        case "notion":
            try await toNotion(config, parsed, moment.date)
        default:
            try await toWebhook(config, target, parsed)
        }
    }

    private func toWebhook(_ config: Config, _ target: String, _ parsed: CaptureParsed) async throws {
        let name = target.hasPrefix("webhook.") ? String(target.dropFirst("webhook.".count)) : ""
        guard let hook = config.integrations.webhooks.first(where: { $0.name == name && $0.enabled }) else {
            throw CaptureError.notConfigured("That webhook is not enabled")
        }
        guard let url = await secrets.secret(id: "webhook.\(hook.name)", host: hook.host) else {
            throw CaptureError.notConfigured("Add the webhook URL first")
        }
        let body = JSONValue.object([
            "text": .string(parsed.text), "fields": parsed.fields,
            "time": .string(ISO8601DateFormatter().string(from: Date())),
        ])
        try await WebhookPost.post(sender, url: url, boundHost: hook.host, body: body)
    }

    private func toNotion(_ config: Config, _ parsed: CaptureParsed, _ today: CivilDate) async throws {
        let database = config.integrations.notionDatabaseId
        guard let token = await secrets.secret(id: "notion", host: NotionSchema.host) else {
            throw CaptureError.notConfigured("Add the Notion token first")
        }
        let cached = notionCache.withLock { $0 }
        let schema: NotionSchema
        if let cached, cached.database == database {
            schema = cached.schema
        } else {
            schema = try await NotionSchema.load(
                sender, base: NotionSchema.base, token: token, databaseId: database)
            notionCache.withLock { $0 = (database, schema) }
        }
        try await NotionSchema.createPage(
            sender, base: NotionSchema.base, token: token, body: schema.page(parsed, today: today))
    }
}
