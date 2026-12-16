import XCTest

@testable import FlickCore

final class RefreshTests: XCTestCase {
    private func temporaryFile() throws -> URL {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("flick-models-\(UUID().uuidString)", isDirectory: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: directory) }
        return directory.appendingPathComponent("models.json")
    }

    func testNeedsRefreshWhenMissingGarbageOrOlderThanAWeek() {
        let now = Date()
        let stamp = { (age: TimeInterval) in ModelStore.stamp(now.addingTimeInterval(-age)) }
        XCTAssertTrue(ModelRefresh.needsRefresh(nil, now: now))
        XCTAssertTrue(ModelRefresh.needsRefresh("yesterday", now: now))
        XCTAssertFalse(ModelRefresh.needsRefresh(stamp(60), now: now))
        XCTAssertFalse(ModelRefresh.needsRefresh(stamp(6 * 86_400), now: now))
        XCTAssertTrue(ModelRefresh.needsRefresh(stamp(8 * 86_400), now: now))
    }

    func testOneRefreshPerProviderAtATime() {
        let store = ModelStore()
        XCTAssertTrue(store.begin("a"))
        XCTAssertFalse(store.begin("a"))
        XCTAssertTrue(store.begin("b"))
        store.end("a")
        XCTAssertTrue(store.begin("a"))
    }

    func testIndexIsWrittenAndReadBack() throws {
        let file = try temporaryFile()
        let store = ModelStore(file: file)
        XCTAssertTrue(store.replace("a", [ModelRecord(id: "m", caps: ModelCaps(priceIn: 1, priceOut: 2))]))
        XCTAssertEqual(ModelStore(file: file).index.caps("a", "m")?.priceOut, 2)
        try Data("garbage".utf8).write(to: file)
        XCTAssertEqual(ModelStore(file: file).index, ModelIndex())
    }

    func testShortlistKeepsTheChosenModelAndCapsAtTwenty() {
        var config = Config()
        var entry = ProviderEntry()
        entry.baseUrl = "http://localhost:11434/v1"
        entry.model = "chosen"
        config.providers.entries["ollama"] = entry
        let records = (0..<30).map { ModelRecord(id: "m\($0)", caps: ModelCaps(priceIn: Double(30 - $0), priceOut: 0)) }
        XCTAssertTrue(ModelRefresh.applyShortlist(&config, "ollama", records + [ModelRecord(id: "chosen")]))
        let kept = config.providers.entries["ollama"]
        XCTAssertEqual(kept?.model, "chosen")
        XCTAssertEqual(kept?.models.count, 20)
        XCTAssertEqual(kept?.models.first, "m29")
        XCTAssertFalse(kept?.models.contains("chosen") ?? true)
        XCTAssertTrue(config.providers.order.contains("ollama"))
    }

    func testShortlistTakesTheFirstModelWhenNoneIsSetAndRefusesAnEmptyList() {
        var config = Config()
        XCTAssertTrue(ModelRefresh.applyShortlist(&config, "ollama", [ModelRecord(id: "a"), ModelRecord(id: "b")]))
        XCTAssertEqual(config.providers.entries["ollama"]?.model, "a")
        XCTAssertEqual(config.providers.entries["ollama"]?.models, ["b"])
        let before = config
        XCTAssertFalse(ModelRefresh.applyShortlist(&config, "ollama", []))
        XCTAssertEqual(config, before)
    }

    func testRecordsDropEmptyAndRepeatedIdsAndMergeTheCatalog() {
        let fetched = [ModelInfo(id: " gpt-4o "), ModelInfo(id: "gpt-4o"), ModelInfo(id: "  "), ModelInfo(id: "x")]
        let records = ModelRefresh.records(from: fetched, local: true)
        XCTAssertEqual(records.map(\.id), ["gpt-4o", "x"])
        XCTAssertEqual(records[0].caps.priceIn, 2.5)
        XCTAssertEqual(records[1].caps.priceIn, 0)
    }

    func testFailureCodes() {
        XCTAssertEqual(ModelRefresh.code(ProviderError.noKey(host: "h")), "no_key")
        XCTAssertEqual(ModelRefresh.code(ProviderError.hostMismatch(bound: "a", actual: "b")), "host_mismatch")
        XCTAssertEqual(ModelRefresh.code(ProviderError.status(500)), "network")
    }

    func testAKeyedProviderIsNotReadyWithoutItsKey() throws {
        let vault = SecretStore(backend: FakeSecretBackend(), meta: FakeSecretMeta(), redactor: Redactor())
        var config = Config()
        try ProviderSettings.apply(ProviderPatch(enabled: true), to: "openai", in: &config, vault: vault)
        try ProviderSettings.apply(ProviderPatch(enabled: true), to: "ollama", in: &config, vault: vault)
        var rows = ProviderSettings.rows(config, vault: vault)
        XCTAssertFalse(try XCTUnwrap(rows.first { $0.id == "openai" }.map(ModelRefresh.ready)))
        XCTAssertTrue(try XCTUnwrap(rows.first { $0.id == "ollama" }.map(ModelRefresh.ready)))
        let name = try XCTUnwrap(SecretName.provider("openai", host: "api.openai.com"))
        _ = vault.save(name, SecretString("sk-" + "test" + "refreshkey" + "abcdefgh"))
        rows = ProviderSettings.rows(config, vault: vault)
        XCTAssertTrue(try XCTUnwrap(rows.first { $0.id == "openai" }.map(ModelRefresh.ready)))
    }

    func testAFailedFetchKeepsTheOldIndexAndASuccessReplacesIt() async throws {
        let file = try temporaryFile()
        let store = ModelStore(file: file)
        store.replace("ollama", [ModelRecord(id: "old")])
        let config = ConfigBox(Config())
        var entry = ProviderEntry()
        entry.enabled = true
        entry.baseUrl = "http://localhost:11434/v1"
        config.update { $0.providers.entries["ollama"] = entry }
        let saved = Locked<[Config]>([])
        let outcome = Locked<(status: Int, body: String)>((500, ""))
        StubProtocol.handler.withLock {
            $0 = { _ in
                let reply = outcome.withLock { $0 }
                return (reply.status, Data(reply.body.utf8))
            }
        }
        StubProtocol.seen.withLock { $0 = [] }
        let configuration = URLSessionConfiguration.ephemeral
        configuration.protocolClasses = [StubProtocol.self]
        let vault = SecretStore(backend: FakeSecretBackend(), meta: FakeSecretMeta(), redactor: Redactor())
        let refresher = ModelRefresher(
            store: store, config: config, keys: FakeKeys(), vault: vault,
            http: ProviderHttp(configuration: configuration),
            persist: { config in saved.withLock { $0.append(config) } }, finished: { _, _ in })
        let failed = await refresher.refresh("ollama")
        XCTAssertEqual(failed, "network")
        XCTAssertNotNil(store.index.caps("ollama", "old"))
        XCTAssertTrue(saved.withLock { $0.isEmpty })

        outcome.withLock { $0 = (200, "{\"models\":[]}") }
        let empty = await refresher.refresh("ollama")
        XCTAssertEqual(empty, "no_models")
        XCTAssertNil(store.index.caps("ollama", "old"))
    }
}
