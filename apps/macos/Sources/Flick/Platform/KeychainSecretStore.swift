import FlickCore
import Foundation
import Security

/// The Keychain behind `SecretStore` (ADR-011): generic passwords, service `flick`, account
/// `<kind>.<id>@<host>`, in the user's login keychain with Flick as the item's creator-trusted app. The data
/// protection keychain needs an entitlement an ad hoc signed build cannot carry, so `kSecAttrAccessible` is set but
/// the legacy keychain ignores it. Calls block; `SecretStore` keeps them off the main thread.
struct KeychainSecretStore: SecretBackend {
    private func query(_ account: String) -> [String: Any] {
        [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: Brand.appName,
            kSecAttrAccount as String: account,
        ]
    }

    /// Delete, then add; never `SecItemUpdate`. Another app could pre-create an item with this service and account
    /// and an ACL that trusts itself; updating it would hand that app the key. A fresh add is created by Flick, so
    /// its default ACL trusts only Flick. When a squatted item cannot be deleted, nothing is written.
    func write(account: String, value: Data) -> Bool {
        guard remove(account: account) else { return false }
        var added = query(account)
        added[kSecValueData as String] = value
        added[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
        return SecItemAdd(added as CFDictionary, nil) == errSecSuccess
    }

    func read(account: String) -> Data? {
        var search = query(account)
        search[kSecReturnData as String] = true
        search[kSecMatchLimit as String] = kSecMatchLimitOne
        var found: CFTypeRef?
        guard SecItemCopyMatching(search as CFDictionary, &found) == errSecSuccess else { return nil }
        return found as? Data
    }

    func contains(account: String) -> Bool {
        var search = query(account)
        search[kSecMatchLimit as String] = kSecMatchLimitOne
        return SecItemCopyMatching(search as CFDictionary, nil) == errSecSuccess
    }

    func remove(account: String) -> Bool {
        let status = SecItemDelete(query(account) as CFDictionary)
        return status == errSecSuccess || status == errSecItemNotFound
    }
}
