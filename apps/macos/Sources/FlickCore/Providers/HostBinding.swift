import Foundation

/// Host binding (ADR-011 rule 6, `crates/providers/src/http.rs`): a key goes only to the host it was entered for,
/// only over https (plain http only to this machine: `localhost`, `127.0.0.0/8`, `::1`), and changing a provider's
/// host deletes its key.
public enum HostBinding {
    /// The host of `url`, without IPv6 brackets; empty when it has none.
    static func hostName(of url: URL) -> String {
        (url.host ?? "").trimmingCharacters(in: CharacterSet(charactersIn: "[]"))
    }

    /// True when `url` names this machine.
    public static func isLoopback(_ url: URL) -> Bool {
        let host = hostName(of: url)
        if host.lowercased() == "localhost" {
            return true
        }
        var v4 = in_addr()
        if inet_pton(AF_INET, host, &v4) == 1 {
            return withUnsafeBytes(of: &v4) { $0.first == 127 }
        }
        var v6 = in6_addr()
        if inet_pton(AF_INET6, host, &v6) == 1 {
            return withUnsafeBytes(of: &v6) { Array($0) == [UInt8](repeating: 0, count: 15) + [1] }
        }
        return false
    }

    /// Allows only `boundHost`, over https (http only for loopback); throws `ProviderError` otherwise.
    public static func check(_ url: URL, boundHost: String) throws {
        let host = hostName(of: url)
        guard host.lowercased() == boundHost.lowercased() else {
            throw ProviderError.hostMismatch(bound: boundHost, actual: host)
        }
        let scheme = url.scheme?.lowercased()
        guard scheme == "https" || (scheme == "http" && isLoopback(url)) else {
            throw ProviderError.insecureUrl(host: host)
        }
    }

    /// Call when provider `id`'s base URL changes from `oldBaseUrl` to `newBaseUrl`. When the host changed and a key
    /// was bound to `oldKeyHost`, that key is deleted. True when the user must enter a key again.
    public static func onBaseUrlChange(
        vault: SecretVault, id: String, oldBaseUrl: String, oldKeyHost: String?, newBaseUrl: String
    ) -> Bool {
        let oldHost = URL(string: oldBaseUrl).map { hostName(of: $0).lowercased() }
        let newHost = URL(string: newBaseUrl).map { hostName(of: $0).lowercased() }
        guard oldHost != newHost, let oldKeyHost else { return false }
        if let name = SecretName.provider(id, host: oldKeyHost) {
            _ = vault.delete(name)
        }
        return true
    }
}
