import FlickCore
import Foundation
import Security

/// Reads capture secrets (the Notion token, webhook URLs) from the Keychain: generic password, service `flick`,
/// account `integration.<id>@<host>` (ADR-011). Read only; the Settings window writes them and no command returns
/// one to the UI.
struct CaptureKeychain: CaptureSecrets {
    func secret(id: String, host: String) async -> String? {
        await onBackground { () -> String? in
            let query: [String: Any] = [
                kSecClass as String: kSecClassGenericPassword,
                kSecAttrService as String: Brand.appName,
                kSecAttrAccount as String: "integration.\(id)@\(host)",
                kSecReturnData as String: true,
                kSecMatchLimit as String: kSecMatchLimitOne,
            ]
            var found: CFTypeRef?
            guard SecItemCopyMatching(query as CFDictionary, &found) == errSecSuccess, let data = found as? Data
            else { return nil }
            return String(data: data, encoding: .utf8)
        }
    }
}
