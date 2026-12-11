import Foundation

/// A validated secret name `<kind>.<id>@<host>`, all lowercase, as `SecretName` in `crates/providers/src/secret.rs`:
/// kind is `provider`, `engine`, `integration` or `test`; the host is the one host the secret may be sent to
/// (ADR-011 rule 6). It is also the Keychain account.
public struct SecretName: Equatable, Hashable, Sendable, CustomStringConvertible {
    private static let kinds = ["provider", "engine", "integration", "test"]

    /// The kind.
    public let kind: String
    /// The id between kind and host.
    public let id: String
    /// The host the secret is bound to.
    public let host: String

    /// The full entry name.
    public var full: String { "\(kind).\(id)@\(host)" }

    public var description: String { full }

    private init(kind: String, id: String, host: String) {
        self.kind = kind
        self.id = id
        self.host = host
    }

    /// The name `text` spells; `nil` when it does not follow the form.
    public static func parse(_ text: String) -> SecretName? {
        guard let at = text.firstIndex(of: "@"), let dot = text.firstIndex(of: "."), dot < at else { return nil }
        let kind = String(text[..<dot])
        let id = String(text[text.index(after: dot)..<at])
        let host = String(text[text.index(after: at)...])
        guard kinds.contains(kind), slugOk(id, extra: "._-"), slugOk(host, extra: ".-") else { return nil }
        return SecretName(kind: kind, id: id, host: host)
    }

    /// A provider key bound to `host`: `provider.<id>@<host>`.
    public static func provider(_ id: String, host: String) -> SecretName? {
        parse("provider.\(id)@\(host)")
    }

    /// An integration secret (a webhook URL, the Notion token): `integration.<id>@<host>`.
    public static func integration(_ id: String, host: String) -> SecretName? {
        parse("integration.\(id)@\(host)")
    }

    private static func slugOk(_ text: String, extra: String) -> Bool {
        func lowerOrDigit(_ c: Character) -> Bool { c.isASCII && (c.isLowercase || c.isNumber) }
        guard let first = text.first, lowerOrDigit(first) else { return false }
        return text.allSatisfy { lowerOrDigit($0) || extra.contains($0) }
    }
}

/// What the UI may know about a secret (ADR-011 rule 2). There is no value field.
public struct SecretInfo: Equatable, Sendable {
    /// Entry name.
    public let name: String
    /// Whether a value is stored.
    public let present: Bool
    /// Last four characters, only for values of 16 or more characters.
    public let last4: String?
    /// Bound host.
    public let host: String
    /// Unix seconds when stored.
    public let addedAt: Int64?
    /// Unix seconds when last used.
    public let lastUsed: Int64?
}

/// One `secret_meta` row: never the value.
public struct SecretMetaRow: Equatable, Sendable {
    /// Entry name.
    public let name: String
    /// Bound host.
    public let host: String
    /// Unix seconds when stored.
    public let addedAt: Int64
    /// Unix seconds when last used.
    public let lastUsed: Int64?

    /// A row with these values.
    public init(name: String, host: String, addedAt: Int64, lastUsed: Int64?) {
        self.name = name
        self.host = host
        self.addedAt = addedAt
        self.lastUsed = lastUsed
    }
}

/// The outcome of saving a secret.
public enum SecretSaveResult: Equatable, Sendable {
    /// Saved in the Keychain.
    case saved
    /// Empty, or more than one line: nothing was saved.
    case invalidValue
    /// The Keychain refused (locked, or the call failed): nothing was saved.
    case failed
}

/// Persistence for `SecretMetaRow`: the `secret_meta` table of the store.
public protocol SecretMetaStore: Sendable {
    /// Inserts or replaces a row.
    func putSecretMeta(_ row: SecretMetaRow)
    /// Removes a row; absent is fine.
    func removeSecretMeta(_ name: String)
    /// Sets `last_used`; nothing for a missing name.
    func touchSecretMeta(_ name: String, lastUsed: Int64)
    /// Every row, by name.
    func listSecretMeta() -> [SecretMetaRow]
}

/// The raw Keychain calls the store makes (generic password, service `flick`, account = the secret name); the seam
/// tests replace. Calls block: keep them off the main thread.
public protocol SecretBackend: Sendable {
    /// Saves or replaces the value; false when the Keychain refused.
    func write(account: String, value: Data) -> Bool
    /// The stored bytes (the caller zeroes them); `nil` when none is stored or the call failed.
    func read(account: String) -> Data?
    /// Whether an item exists, without reading its value.
    func contains(account: String) -> Bool
    /// Deletes the item; true when it is gone afterwards (absent counts).
    func remove(account: String) -> Bool
}

/// The write-only vault the UI talks to (ADR-011 rule 2): save, delete and describe. No member returns a secret
/// value; the only read path is `SecretReader`, which the request code holds and the UI never does.
public protocol SecretVault: Sendable {
    /// Saves `value` (trimmed; empty or multi-line is refused) under `name`. The caller zeroes `value`.
    func save(_ name: SecretName, _ value: SecretString) -> SecretSaveResult
    /// Deletes the value and its metadata. False when the Keychain still holds it.
    func delete(_ name: SecretName) -> Bool
    /// Describes one secret without exposing it.
    func info(_ name: SecretName) -> SecretInfo
    /// Describes every secret that has metadata.
    func list() -> [SecretInfo]
}

/// Where the request code reads a secret at the moment it builds a request. Never handed to the UI.
public protocol SecretReader: Sendable {
    /// The secret saved under `name`; `nil` when none is. The caller zeroes it right after building the request.
    func read(_ name: SecretName) async -> SecretString?
}

/// The secret vault (ADR-011, `SecretVault` in `crates/providers/src/secret.rs`): values in the Keychain through
/// `backend`, metadata (added, last used) in `secret_meta`, never the value. Every value saved or read is registered
/// with `redactor`, so the log masks it. The UI holds this as `SecretVault`, which has no getter; only the request
/// code holds it as `SecretReader`. The synchronous calls block on the Keychain: keep them off the main thread.
public final class SecretStore: SecretVault, SecretReader, @unchecked Sendable {
    private let backend: SecretBackend
    private let meta: SecretMetaStore?
    private let redactor: Redactor
    private let clock: UnixClock

    /// A vault over `backend` and `meta`, registering values with `redactor`, timed by `clock`.
    public init(
        backend: SecretBackend, meta: SecretMetaStore?, redactor: Redactor = Redactor.global,
        clock: UnixClock = SystemUnixClock()
    ) {
        self.backend = backend
        self.meta = meta
        self.redactor = redactor
        self.clock = clock
    }

    public func save(_ name: SecretName, _ value: SecretString) -> SecretSaveResult {
        let trimmed = value.reveal().trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, !trimmed.contains(where: \.isNewline) else { return .invalidValue }
        var data = Data(trimmed.utf8)
        defer { data.resetBytes(in: 0..<data.count) }
        guard backend.write(account: name.full, value: data) else { return .failed }
        redactor.register(trimmed)
        meta?.putSecretMeta(SecretMetaRow(name: name.full, host: name.host, addedAt: nowSeconds(), lastUsed: nil))
        return .saved
    }

    public func delete(_ name: SecretName) -> Bool {
        guard backend.remove(account: name.full) else { return false }
        meta?.removeSecretMeta(name.full)
        return true
    }

    public func info(_ name: SecretName) -> SecretInfo {
        var last4: String?
        var present = false
        if let secret = fetch(name) {
            present = true
            let text = secret.reveal()
            last4 = text.count >= 16 ? String(text.suffix(4)) : nil
            secret.zero()
        } else {
            present = backend.contains(account: name.full)
        }
        let row = meta?.listSecretMeta().first { $0.name == name.full }
        return SecretInfo(
            name: name.full, present: present, last4: last4, host: name.host, addedAt: row?.addedAt,
            lastUsed: row?.lastUsed)
    }

    public func list() -> [SecretInfo] {
        (meta?.listSecretMeta() ?? []).compactMap { SecretName.parse($0.name) }.map { info($0) }
    }

    public func read(_ name: SecretName) async -> SecretString? {
        await onBackground { [self] () -> SecretString? in
            guard let secret = fetch(name) else { return nil }
            redactor.register(secret.reveal())
            meta?.touchSecretMeta(name.full, lastUsed: nowSeconds())
            return secret
        }
    }

    /// The stored value, the Keychain's copy of the bytes zeroed.
    private func fetch(_ name: SecretName) -> SecretString? {
        guard var data = backend.read(account: name.full) else { return nil }
        defer { data.resetBytes(in: 0..<data.count) }
        return SecretString(utf8: data)
    }

    private func nowSeconds() -> Int64 {
        clock.unixMs() / 1000
    }
}
