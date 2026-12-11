import Foundation

/// The Add key dialog (`AddKeyDialog.tsx`, ADR-011): the risk warning, the acknowledgement that unlocks Save, and
/// the lines a stored key is described with. The dialog hands a key to the vault once and never reads one back.
public enum KeyDialog {
    /// The box that must be ticked before Save is enabled.
    public static let acknowledgement = "I understand the risk and have set a usage limit."

    /// The dialog title.
    public static func title(replace: Bool, name: String) -> String {
        "\(replace ? "Replace" : "Add") key for \(name)"
    }

    /// The risk warning, with the Keychain where Windows names Credential Manager.
    public static func warning(host: String) -> String {
        "Your key is stored in the Keychain and is only sent to \(host). No storage is completely safe: malware on "
            + "your account, a compromised extension or a breach at the provider could still expose it. Add it at "
            + "your own risk. Before saving, set a spending or usage limit in your provider's dashboard, and use a "
            + "key created only for \(Brand.displayName) so you can revoke it on its own."
    }

    /// Save is enabled only with the box ticked, a non-blank key and no save running.
    public static func canSave(value: String, acknowledged: Bool, busy: Bool) -> Bool {
        acknowledged && !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && !busy
    }

    /// The sentence every key row shows.
    public static func keyHelp(host: String) -> String {
        "Stored in the Keychain and only sent to \(host). The key itself is never shown."
    }

    /// The stored key's line: last four characters, host and last use. Never the key.
    public static func masked(_ info: SecretInfo, now: Int64) -> String {
        "\u{2022}\u{2022}\u{2022}\u{2022} \(info.last4 ?? "") \u{00B7} \(info.host) \u{00B7} last used "
            + relative(info.lastUsed, now: now)
    }

    /// `seconds` (Unix) as "just now", "5 min ago", "3 h ago", "2 d ago" or "never".
    public static func relative(_ seconds: Int64?, now: Int64) -> String {
        guard let seconds else { return "never" }
        let age = max(0, now - seconds)
        if age < 60 { return "just now" }
        if age < 3600 { return "\(age / 60) min ago" }
        if age < 86400 { return "\(age / 3600) h ago" }
        return "\(age / 86400) d ago"
    }
}

/// Saving and deleting secrets from Settings (`commands/secrets.rs`): the acknowledgement and the host binding are
/// checked before the vault is touched. No function here returns a secret.
public enum SecretSettings {
    /// The host a secret named `name` must be bound to, per `config`.
    public static func boundHost(_ config: Config, _ name: SecretName) -> String? {
        switch name.kind {
        case "provider": return ProviderSettings.expectedHost(config, name.id)
        case "engine": return config.decision.engines[name.id].flatMap { EngineSettings.effectiveHost($0) }
        case "integration": return IntegrationSettings.boundHost(config, name.id)
        default: return nil
        }
    }

    /// Checks the acknowledgement, then that `name`'s host is the one `config` binds it to.
    public static func validate(_ config: Config, _ name: SecretName, acknowledged: Bool) throws {
        guard acknowledged else { throw SettingsError("confirm that the key is sent only to its host") }
        guard let host = boundHost(config, name), host.lowercased() == name.host.lowercased() else {
            throw SettingsError("the name host does not match the configured host")
        }
    }

    /// Validates, then saves `value` under `name` and zeroes it. Blocks on the Keychain: call it off the main
    /// thread. After a save, `bind` records the host for a provider or engine that had none.
    public static func save(
        _ value: SecretString, as name: SecretName, acknowledged: Bool, config: Config, vault: SecretVault
    ) throws {
        defer { value.zero() }
        try validate(config, name, acknowledged: acknowledged)
        switch vault.save(name, value) {
        case .saved: return
        case .invalidValue: throw SettingsError("Enter the key on one line.")
        case .failed: throw SettingsError("The Keychain refused the key. Unlock it and try again.")
        }
    }

    /// Records `name`'s host as the key host of its provider or engine when none is stored yet.
    public static func bind(_ name: SecretName, in config: inout Config) {
        switch name.kind {
        case "provider":
            ProviderSettings.bindKeyHost(name.id, host: name.host, in: &config)
        case "engine":
            if var engine = config.decision.engines[name.id], engine.keyHost == nil {
                engine.keyHost = name.host
                config.decision.engines[name.id] = engine
            }
        default:
            break
        }
    }

    /// Deletes the secret `name`. Blocks on the Keychain: call it off the main thread.
    public static func delete(_ name: SecretName, vault: SecretVault) throws {
        guard vault.info(name).present else { throw SettingsError("no such secret") }
        guard vault.delete(name) else { throw SettingsError("The Keychain still holds the key. Try again.") }
    }
}
