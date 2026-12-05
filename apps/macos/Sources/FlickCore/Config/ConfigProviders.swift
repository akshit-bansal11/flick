import Foundation

private typealias Preset = (id: String, entry: ProviderEntry)

/// One model provider entry.
public struct ProviderEntry: Equatable, Sendable {
    /// Enabled by the user.
    public var enabled = false
    /// Wire format: `openai` or `anthropic`.
    public var wire = "openai"
    /// Base URL.
    public var baseUrl = ""
    /// Model name.
    public var model = ""
    /// Extra models besides `model`, offered as thinking modes.
    public var models: [String] = []
    /// Host the key was entered for.
    public var keyHost: String?
    /// Optional per-provider effort override.
    public var effort: String?
    /// Supported effort levels per model id, low to max; filled by the model refresh.
    public var efforts: [String: [String]] = [:]

    /// The entry a provider table starts from before its own keys are read.
    public init() {}

    init(wire: String, baseUrl: String, keyHost: String?, model: String) {
        self.wire = wire
        self.baseUrl = baseUrl
        self.keyHost = keyHost
        self.model = model
    }

    init(_ r: TableReader) throws {
        self.init()
        enabled = try r.bool("enabled", enabled)
        wire = try r.string("wire", wire)
        baseUrl = try r.string("base_url", baseUrl)
        model = try r.string("model", model)
        models = try r.strings("models", models)
        keyHost = try r.optionalString("key_host")
        effort = try r.optionalString("effort")
        efforts = try r.stringLists("efforts")
    }

    func apply(to t: inout TomlTable) {
        t.put("enabled", enabled)
        t.put("wire", wire)
        t.put("base_url", baseUrl)
        t.put("model", model)
        t["models"] = models.isEmpty ? nil : .array(models.map { .string($0) })
        t.put("key_host", optional: keyHost)
        t.put("effort", optional: effort)
        if efforts.isEmpty {
            t["efforts"] = nil
        } else {
            t.edit("efforts") { inner in
                inner = TomlTable()
                for (id, levels) in efforts {
                    inner.put(id, strings: levels)
                }
            }
        }
    }
}

/// `[providers]`: an `order` list plus one table per provider id.
public struct Providers: Equatable, Sendable {
    /// Fallback order of provider ids.
    public var order: [String]
    /// Provider tables by id.
    public var entries: [String: ProviderEntry]

    /// The built-in presets, all disabled.
    public init() {
        func preset(_ id: String, _ wire: String, _ url: String, _ host: String?, _ model: String) -> Preset {
            (id, ProviderEntry(wire: wire, baseUrl: url, keyHost: host, model: model))
        }
        let presets = [
            preset("ollama", "openai", "http://localhost:11434/v1", nil, ""),
            preset("lmstudio", "openai", "http://localhost:1234/v1", nil, ""),
            preset("llamacpp", "openai", "http://localhost:8080/v1", nil, ""),
            preset("omniroute", "openai", "http://localhost:20128/v1", nil, "auto"),
            preset("openrouter", "openai", "https://openrouter.ai/api/v1", "openrouter.ai", ""),
            preset("anthropic", "anthropic", "https://api.anthropic.com", "api.anthropic.com", "claude-haiku-5-5"),
            preset("openai", "openai", "https://api.openai.com/v1", "api.openai.com", ""),
            preset("custom", "openai", "", "", ""),
        ]
        order = presets.map { $0.id }
        entries = Dictionary(uniqueKeysWithValues: presets.map { ($0.id, $0.entry) })
    }

    /// Reads `[providers]`. As on Windows, `order` is required, and every other key must be a table.
    init(_ r: TableReader) throws {
        order = try r.requiredStrings("order")
        entries = [:]
        for id in r.table.keys where id != "order" {
            entries[id] = try ProviderEntry(r.section(id))
        }
    }

    func apply(to t: inout TomlTable) {
        var kept = TomlTable()
        kept.put("order", strings: order)
        for (id, entry) in entries {
            var table = t[id]?.table ?? TomlTable()
            entry.apply(to: &table)
            kept[id] = .table(table)
        }
        t = kept
    }
}

/// One decision engine entry.
public struct EngineEntry: Equatable, Sendable {
    /// Enabled by the user.
    public var enabled = false
    /// Base URL, when the engine is a service.
    public var baseUrl: String?
    /// Host the key was entered for.
    public var keyHost: String?
    /// Request timeout in milliseconds.
    public var timeoutMs: UInt64?

    /// An engine entry with these values.
    public init(baseUrl: String? = nil, keyHost: String? = nil, timeoutMs: UInt64? = nil) {
        self.baseUrl = baseUrl
        self.keyHost = keyHost
        self.timeoutMs = timeoutMs
    }

    init(_ r: TableReader) throws {
        enabled = try r.bool("enabled", false)
        baseUrl = try r.optionalString("base_url")
        keyHost = try r.optionalString("key_host")
        timeoutMs = try r.optionalUInt64("timeout_ms")
    }

    func apply(to t: inout TomlTable) {
        t.put("enabled", enabled)
        t.put("base_url", optional: baseUrl)
        t.put("key_host", optional: keyHost)
        t["timeout_ms"] = timeoutMs.map { .integer(Int64($0)) }
    }
}

/// `[decision]`
public struct Decision: Equatable, Sendable {
    /// Engine order; the built-in parser always runs first.
    public var order = ["laya", "kev", "llm", "jev", "custom"]
    /// Most candidates sent.
    public var candidates: UInt32 = 8
    /// Least probability to accept an answer.
    public var threshold = 0.6
    /// Engine tables by id.
    public var engines: [String: EngineEntry] = [
        "laya": EngineEntry(baseUrl: "http://localhost:8000"),
        "kev": EngineEntry(baseUrl: ""),
        "custom": EngineEntry(baseUrl: ""),
        "llm": EngineEntry(),
        "jev": EngineEntry(baseUrl: "https://api.typesafe.ai", keyHost: "api.typesafe.ai", timeoutMs: 4000),
    ]

    /// The defaults.
    public init() {}

    /// Reads `[decision]`. As on Windows, `order`, `candidates` and `threshold` are required, and every other key
    /// must be a table.
    init(_ r: TableReader) throws {
        order = try r.requiredStrings("order")
        candidates = try r.requiredUInt32("candidates")
        threshold = try r.requiredDouble("threshold")
        engines = [:]
        for id in r.table.keys where !["order", "candidates", "threshold"].contains(id) {
            engines[id] = try EngineEntry(r.section(id))
        }
    }

    func apply(to t: inout TomlTable) {
        var kept = TomlTable()
        kept.put("order", strings: order)
        kept.put("candidates", candidates)
        kept["threshold"] = .float(threshold)
        for (id, engine) in engines {
            var table = t[id]?.table ?? TomlTable()
            engine.apply(to: &table)
            kept[id] = .table(table)
        }
        t = kept
    }
}

/// `[[integrations.webhooks]]`
public struct Webhook: Equatable, Sendable {
    /// Display name.
    public var name = ""
    /// Enabled flag.
    public var enabled = false
    /// Host of the secret URL; the secret is bound to it and is not stored here.
    public var host = ""

    /// The defaults.
    public init() {}

    init(_ r: TableReader) throws {
        name = try r.string("name", name)
        enabled = try r.bool("enabled", enabled)
        host = try r.string("host", host)
    }

    func toml() -> TomlValue {
        var table = TomlTable()
        apply(to: &table)
        return .table(table)
    }

    func apply(to t: inout TomlTable) {
        t.put("name", name)
        t.put("enabled", enabled)
        t.put("host", host)
    }
}

/// `[integrations]`. Holds no secret.
public struct Integrations: Equatable, Sendable {
    /// `[integrations.spotify]` public PKCE client id.
    public var spotifyClientId = ""
    /// `[integrations.spotify]` loopback redirect port.
    public var spotifyRedirectPort: UInt16 = 43919
    /// `[integrations.youtube]` use the YouTube API.
    public var youtubeUseApi = false
    /// `[integrations.obsidian]` vault path.
    public var obsidianVault = ""
    /// `[integrations.obsidian]` daily note file name format.
    public var obsidianDailyNoteFormat = "YYYY-MM-DD"
    /// `[integrations.obsidian]` daily note folder.
    public var obsidianDailyFolder = ""
    /// `[integrations.notion]` database id.
    public var notionDatabaseId = ""
    /// Webhooks; each URL lives in the Keychain.
    public var webhooks: [Webhook] = []
    /// Markdown capture file; empty when unset.
    public var markdownFile = ""

    /// The defaults.
    public init() {}

    init(_ r: TableReader) throws {
        let spotify = try r.section("spotify")
        spotifyClientId = try spotify.string("client_id", spotifyClientId)
        spotifyRedirectPort = try spotify.uint16("redirect_port", spotifyRedirectPort)
        youtubeUseApi = try r.section("youtube").bool("use_api", youtubeUseApi)
        let obsidian = try r.section("obsidian")
        obsidianVault = try obsidian.string("vault", obsidianVault)
        obsidianDailyNoteFormat = try obsidian.string("daily_note_format", obsidianDailyNoteFormat)
        obsidianDailyFolder = try obsidian.string("daily_folder", obsidianDailyFolder)
        notionDatabaseId = try r.section("notion").string("database_id", notionDatabaseId)
        webhooks = try r.sections("webhooks").map { try Webhook($0) }
        markdownFile = try r.string("markdown_file", markdownFile)
    }

    func apply(to t: inout TomlTable) {
        t.edit("spotify") {
            $0.put("client_id", spotifyClientId)
            $0.put("redirect_port", spotifyRedirectPort)
        }
        t.edit("youtube") { $0.put("use_api", youtubeUseApi) }
        t.edit("obsidian") {
            $0.put("vault", obsidianVault)
            $0.put("daily_note_format", obsidianDailyNoteFormat)
            $0.put("daily_folder", obsidianDailyFolder)
        }
        t.edit("notion") { $0.put("database_id", notionDatabaseId) }
        t["webhooks"] = .array(webhooks.map { $0.toml() })
        t.put("markdown_file", markdownFile)
    }
}

/// The `[features.<id>]` tables a fresh config starts with. A feature id with no table here starts as the
/// feature itself says (`Feature.defaultEnabled`).
func defaultFeatures() -> [String: TomlTable] {
    func options(_ pairs: [(String, TomlValue)] = []) -> TomlTable {
        var table = TomlTable()
        table["enabled"] = .bool(true)
        for (key, value) in pairs {
            table[key] = value
        }
        return table
    }
    func shortcut(_ keyword: String, _ name: String, _ url: String) -> TomlValue {
        var table = TomlTable()
        table["keyword"] = .string(keyword)
        table["name"] = .string(name)
        table["url"] = .string(url)
        return .table(table)
    }
    let shortcuts: [TomlValue] = [
        shortcut("g", "Google", "https://www.google.com/search?q={q}"),
        shortcut("amz", "Amazon.in", "https://www.amazon.in/s?k={q}"),
        shortcut("yt", "YouTube", "https://www.youtube.com/results?search_query={q}"),
        shortcut("gh", "GitHub", "https://github.com/search?q={q}"),
        shortcut("maps", "Maps", "https://www.google.com/maps/search/{q}"),
        shortcut("wiki", "Wikipedia", "https://en.wikipedia.org/w/index.php?search={q}"),
    ]
    return [
        "frecency": options([("half_life_days", .integer(7)), ("learn_prefixes", .bool(true))]),
        "math": options([("currency_refresh", .bool(true))]),
        "syscmd": options([("confirm_window_ms", .integer(3000))]),
        "web": options([("shortcuts", .array(shortcuts))]),
        "nlfind": options(),
        "ports": options(),
        "media": options(),
        "explain": options([("max_chars", .integer(8000))]),
        "capture": options([("default_target", .string(""))]),
    ]
}
