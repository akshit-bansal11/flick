import XCTest

@testable import FlickCore

/// An in-memory Keychain.
final class FakeSecretBackend: SecretBackend, @unchecked Sendable {
    let items = Locked<[String: Data]>([:])
    let refuse = Locked(false)

    func write(account: String, value: Data) -> Bool {
        guard !refuse.withLock({ $0 }) else { return false }
        items.withLock { $0[account] = value }
        return true
    }

    func read(account: String) -> Data? {
        items.withLock { $0[account] }
    }

    func contains(account: String) -> Bool {
        items.withLock { $0[account] != nil }
    }

    func remove(account: String) -> Bool {
        items.withLock { $0[account] = nil }
        return true
    }
}

/// An in-memory `secret_meta` table.
final class FakeSecretMeta: SecretMetaStore, @unchecked Sendable {
    let rows = Locked<[String: SecretMetaRow]>([:])

    func putSecretMeta(_ row: SecretMetaRow) {
        rows.withLock { $0[row.name] = row }
    }

    func removeSecretMeta(_ name: String) {
        rows.withLock { $0[name] = nil }
    }

    func touchSecretMeta(_ name: String, lastUsed: Int64) {
        rows.withLock { rows in
            if let row = rows[name] {
                rows[name] = SecretMetaRow(name: row.name, host: row.host, addedAt: row.addedAt, lastUsed: lastUsed)
            }
        }
    }

    func listSecretMeta() -> [SecretMetaRow] {
        rows.withLock { $0.values.sorted { $0.name < $1.name } }
    }
}

final class SecretTests: XCTestCase {
    // Split so a scanner never sees one whole key.
    private let key = "sk-ant" + "-api03-" + "abcdefgh" + "ijklmnop" + "WXYZ"

    private func make(
        clockMs: Int64 = 1_700_000_000_000
    ) -> (SecretStore, FakeSecretBackend, FakeSecretMeta, Redactor) {
        let backend = FakeSecretBackend()
        let meta = FakeSecretMeta()
        let redactor = Redactor()
        let store = SecretStore(backend: backend, meta: meta, redactor: redactor, clock: PinnedUnixClock(ms: clockMs))
        return (store, backend, meta, redactor)
    }

    private func secretName(_ text: String) throws -> SecretName {
        try XCTUnwrap(SecretName.parse(text))
    }

    func testSecretVectorsMatchRust() throws {
        let rows = try Vectors.rows("secrets.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            XCTAssertEqual(row[0], "S")
            let found = SecretDetector.looksSecret(row[1]).map { kind -> String in
                let text = String(describing: kind)
                return text.prefix(1).uppercased() + text.dropFirst()
            }
            XCTAssertEqual(found ?? "-", row[2], "secrets.txt: \(row[1])")
        }
    }

    func testNamesFollowTheRustForm() {
        XCTAssertEqual(SecretName.provider("openai", host: "api.openai.com")?.full, "provider.openai@api.openai.com")
        XCTAssertEqual(SecretName.parse("integration.notion@api.notion.com")?.host, "api.notion.com")
        XCTAssertNil(SecretName.parse("provider.OpenAI@api.openai.com"))
        XCTAssertNil(SecretName.parse("other.x@host"))
        XCTAssertNil(SecretName.parse("provider.x@"))
        XCTAssertNil(SecretName.parse("provider@x.y"))
    }

    func testSaveTrimsStoresMetaAndRegistersTheValue() throws {
        let (store, backend, meta, redactor) = make()
        let name = try secretName("provider.anthropic@api.anthropic.com")
        XCTAssertEqual(store.save(name, SecretString("  \(key)\n")), .saved)
        XCTAssertEqual(backend.read(account: name.full), Data(key.utf8))
        XCTAssertEqual(
            meta.listSecretMeta(),
            [SecretMetaRow(name: name.full, host: "api.anthropic.com", addedAt: 1_700_000_000, lastUsed: nil)])
        let line = redactor.redact("sent \(key) now")
        XCTAssertFalse(line.contains(key))
        XCTAssertEqual(line, "sent [REDACTED] now")

        // A stored value that no key pattern knows is masked too, because saving registered it.
        let plain = "plain" + "-stored-" + "value-77"
        XCTAssertEqual(try store.save(secretName("integration.hook@hooks.example.com"), SecretString(plain)), .saved)
        XCTAssertEqual(redactor.redact("posting to /\(plain)/x"), "posting to /[REDACTED]/x")
    }

    func testEmptyMultiLineAndRefusedValuesAreNotSaved() throws {
        let (store, backend, meta, _) = make()
        let name = try secretName("provider.openai@api.openai.com")
        XCTAssertEqual(store.save(name, SecretString("   ")), .invalidValue)
        XCTAssertEqual(store.save(name, SecretString("abc\ndef")), .invalidValue)
        backend.refuse.withLock { $0 = true }
        XCTAssertEqual(store.save(name, SecretString("abcdefgh")), .failed)
        XCTAssertTrue(backend.items.withLock { $0.isEmpty })
        XCTAssertTrue(meta.listSecretMeta().isEmpty)
    }

    func testInfoNeverCarriesTheValue() throws {
        let (store, _, _, _) = make()
        let name = try secretName("provider.anthropic@api.anthropic.com")
        _ = store.save(name, SecretString(key))
        let info = store.info(name)
        XCTAssertTrue(info.present)
        XCTAssertEqual(info.last4, "WXYZ")
        XCTAssertEqual(info.host, "api.anthropic.com")
        XCTAssertEqual(info.addedAt, 1_700_000_000)
        XCTAssertFalse(String(describing: info).contains(key))
        XCTAssertEqual(store.list(), [info])

        let short = try self.secretName("provider.short@example.com")
        _ = store.save(short, SecretString("abcdefgh"))
        XCTAssertNil(store.info(short).last4)
        XCTAssertFalse(try store.info(secretName("provider.none@example.com")).present)
    }

    func testReadRecordsUseAndDeleteRemovesValueAndMeta() async throws {
        let (store, backend, meta, _) = make()
        let name = try secretName("provider.openai@api.openai.com")
        _ = store.save(name, SecretString(key))
        let secret = await store.read(name)
        XCTAssertEqual(secret?.reveal(), key)
        secret?.zero()
        XCTAssertEqual(secret?.isEmpty, true)
        XCTAssertEqual(meta.listSecretMeta().first?.lastUsed, 1_700_000_000)
        XCTAssertTrue(store.delete(name))
        XCTAssertNil(backend.read(account: name.full))
        XCTAssertTrue(meta.listSecretMeta().isEmpty)
        let missing = await store.read(name)
        XCTAssertNil(missing)
    }

    func testSecretStringNeverPrintsItsValue() {
        let secret = SecretString(key)
        XCTAssertEqual("\(secret)", "[REDACTED]")
        XCTAssertEqual(String(reflecting: secret), "[REDACTED]")
        var dumped = ""
        dump(secret, to: &dumped)
        XCTAssertFalse(dumped.contains(key))
    }

    func testHostChangeDeletesTheKey() throws {
        let (store, backend, _, _) = make()
        let name = try secretName("provider.custom@old.example.com")
        _ = store.save(name, SecretString(key))
        XCTAssertFalse(
            HostBinding.onBaseUrlChange(
                vault: store, id: "custom", oldBaseUrl: "https://old.example.com/v1", oldKeyHost: "old.example.com",
                newBaseUrl: "https://old.example.com/v2"))
        XCTAssertNotNil(backend.read(account: name.full))
        XCTAssertTrue(
            HostBinding.onBaseUrlChange(
                vault: store, id: "custom", oldBaseUrl: "https://old.example.com/v1", oldKeyHost: "old.example.com",
                newBaseUrl: "https://new.example.com/v1"))
        XCTAssertNil(backend.read(account: name.full))
        XCTAssertFalse(
            HostBinding.onBaseUrlChange(
                vault: store, id: "ollama", oldBaseUrl: "http://localhost:11434/v1", oldKeyHost: nil,
                newBaseUrl: "http://127.0.0.1:11434/v1"))
    }

    func testKeysGoOnlyToTheirHostOverHttps() throws {
        func url(_ text: String) throws -> URL { try XCTUnwrap(URL(string: text)) }
        XCTAssertNoThrow(try HostBinding.check(url("https://api.openai.com/v1"), boundHost: "api.openai.com"))
        XCTAssertNoThrow(try HostBinding.check(url("https://API.openai.com/v1"), boundHost: "api.openai.com"))
        XCTAssertNoThrow(try HostBinding.check(url("http://localhost:1234/v1"), boundHost: "localhost"))
        XCTAssertNoThrow(try HostBinding.check(url("http://127.0.0.5:8080/v1"), boundHost: "127.0.0.5"))
        XCTAssertNoThrow(try HostBinding.check(url("http://[::1]:8080/v1"), boundHost: "::1"))
        XCTAssertThrowsError(try HostBinding.check(url("http://api.openai.com/v1"), boundHost: "api.openai.com")) {
            XCTAssertEqual($0 as? ProviderError, .insecureUrl(host: "api.openai.com"))
        }
        XCTAssertThrowsError(try HostBinding.check(url("https://evil.example/v1"), boundHost: "api.openai.com")) {
            XCTAssertEqual($0 as? ProviderError, .hostMismatch(bound: "api.openai.com", actual: "evil.example"))
        }
        XCTAssertFalse(try HostBinding.isLoopback(url("http://localhost.evil.example/")))
        XCTAssertFalse(try HostBinding.isLoopback(url("http://128.0.0.1/")))
    }

    func testStoreKeepsSecretMetaRows() throws {
        let store = try Store.openInMemory()
        store.putSecretMeta(SecretMetaRow(name: "provider.a@x.com", host: "x.com", addedAt: 5, lastUsed: nil))
        store.touchSecretMeta("provider.a@x.com", lastUsed: 9)
        store.flush()
        XCTAssertEqual(
            store.listSecretMeta(), [SecretMetaRow(name: "provider.a@x.com", host: "x.com", addedAt: 5, lastUsed: 9)])
        store.removeSecretMeta("provider.a@x.com")
        store.flush()
        XCTAssertTrue(store.listSecretMeta().isEmpty)
    }
}
