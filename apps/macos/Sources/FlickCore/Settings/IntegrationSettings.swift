import Foundation

/// A quick-capture field the Integrations page edits.
public enum IntegrationField: String, Sendable {
    /// `[integrations.obsidian] vault`.
    case obsidianVault
    /// `[integrations.obsidian] daily_folder`.
    case obsidianDailyFolder
    /// `[integrations.obsidian] daily_note_format`.
    case obsidianDailyFormat
    /// `[integrations] markdown_file`.
    case markdownFile
    /// `[integrations.notion] database_id`.
    case notionDatabase
    /// `[integrations.spotify] client_id`.
    case spotifyClientId
}

/// The integration edits of `commands/integrations.rs` that the Mac offers: the quick-capture targets, the Spotify
/// Client ID and the webhooks. Secrets (the Notion token, webhook URLs, the YouTube key) are saved through
/// `SecretSettings`, never here; the Spotify refresh token only by `SpotifyClient`.
public enum IntegrationSettings {
    /// The one host the Notion token is sent to.
    public static let notionHost = NotionSchema.host

    /// Where the Notion token is saved.
    public static var notionSecret: SecretName? { SecretName.integration("notion", host: notionHost) }

    /// Where a webhook's URL is saved: `integration.webhook.<name>@<host>`.
    public static func webhookSecret(_ hook: Webhook) -> SecretName? {
        SecretName.integration("webhook.\(hook.name)", host: hook.host)
    }

    /// The host an `integration.<id>` secret must be bound to.
    static func boundHost(_ config: Config, _ id: String) -> String? {
        if id == "notion" {
            return notionHost
        }
        if id == "youtube" {
            return SpotifyClient.youtubeHost
        }
        guard id.hasPrefix("webhook.") else { return nil }
        let name = String(id.dropFirst("webhook.".count))
        let host = config.integrations.webhooks.first { $0.name == name }?.host ?? ""
        return host.isEmpty ? nil : host
    }

    private static func slug(_ text: String, extra: String) -> Bool {
        func lowerOrDigit(_ c: Character) -> Bool { c.isASCII && (c.isLowercase || c.isNumber) }
        guard let first = text.first, lowerOrDigit(first) else { return false }
        return text.allSatisfy { lowerOrDigit($0) || extra.contains($0) }
    }

    static func checkName(_ name: String) throws {
        guard name.count <= 32, slug(name, extra: "-_") else {
            throw SettingsError("use 1 to 32 of a-z, 0-9, - and _")
        }
    }

    static func checkHost(_ host: String) throws {
        guard host.count <= 253, slug(host, extra: ".-"), !host.hasSuffix(".") else {
            throw SettingsError("enter the host only, for example hooks.example.com")
        }
    }

    /// Adds a webhook, off until its URL is stored and it is switched on.
    public static func addWebhook(name: String, host: String, in config: inout Config) throws {
        try checkName(name)
        guard !config.integrations.webhooks.contains(where: { $0.name == name }) else {
            throw SettingsError("a webhook with that name exists")
        }
        try checkHost(host)
        var hook = Webhook()
        hook.name = name
        hook.host = host
        config.integrations.webhooks.append(hook)
    }

    /// Removes a webhook. Returns where its URL was saved, to delete once the config is saved.
    public static func removeWebhook(_ name: String, in config: inout Config) throws -> SecretName? {
        guard let at = config.integrations.webhooks.firstIndex(where: { $0.name == name }) else {
            throw SettingsError("no such webhook")
        }
        return webhookSecret(config.integrations.webhooks.remove(at: at))
    }

    /// Switches a webhook on or off.
    public static func setWebhook(_ name: String, enabled: Bool, in config: inout Config) throws {
        guard let at = config.integrations.webhooks.firstIndex(where: { $0.name == name }) else {
            throw SettingsError("no such webhook")
        }
        config.integrations.webhooks[at].enabled = enabled
    }

    /// Sets one quick-capture field after checking it as Windows does. `isFolder` answers whether a path is an
    /// existing folder (the file system in the app, a fake in tests).
    public static func set(
        _ field: IntegrationField, _ raw: String, in config: inout Config, isFolder: (String) -> Bool
    ) throws {
        let value = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        switch field {
        case .obsidianVault:
            guard value.isEmpty || isFolder(value) else { throw SettingsError("that folder does not exist") }
            config.integrations.obsidianVault = value
        case .obsidianDailyFolder:
            let parts = value.split(separator: "/", omittingEmptySubsequences: true)
            guard !value.hasPrefix("/"), !parts.contains(where: { $0 == "." || $0 == ".." }) else {
                throw SettingsError("use a folder path inside the vault")
            }
            config.integrations.obsidianDailyFolder = value
        case .obsidianDailyFormat:
            guard !value.isEmpty, value.count <= 64, !value.contains(where: { "<>:\"/\\|?*".contains($0) }) else {
                throw SettingsError("not a valid file name format")
            }
            config.integrations.obsidianDailyNoteFormat = value
        case .markdownFile:
            if !value.isEmpty {
                let url = URL(fileURLWithPath: value)
                guard !value.hasSuffix("/"), !isFolder(value) else {
                    throw SettingsError("choose a file, not a folder")
                }
                guard isFolder(url.deletingLastPathComponent().path) else {
                    throw SettingsError("the file's folder does not exist")
                }
            }
            config.integrations.markdownFile = value
        case .notionDatabase:
            let hex = value.filter { $0 != "-" }
            guard value.isEmpty || (hex.count == 32 && value.allSatisfy { $0 == "-" || $0.isHexDigit }) else {
                throw SettingsError("a Notion database id is 32 hex characters")
            }
            config.integrations.notionDatabaseId = value
        case .spotifyClientId:
            guard value.count <= 64, value.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber) }) else {
                throw SettingsError("a Spotify client id is letters and digits")
            }
            config.integrations.spotifyClientId = value
        }
    }
}
