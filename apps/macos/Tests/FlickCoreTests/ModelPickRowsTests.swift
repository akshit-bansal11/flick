import XCTest

@testable import FlickCore

final class ModelPickRowsTests: XCTestCase {
    private func rows(_ config: Config) -> [ProviderRow] {
        let vault = SecretStore(backend: FakeSecretBackend(), meta: FakeSecretMeta(), redactor: Redactor())
        return ProviderSettings.rows(config, vault: vault)
    }

    private func setup() -> (Config, ModelIndex) {
        var config = Config()
        config.providers.entries["ollama"]?.enabled = true
        var index = ModelIndex()
        index.replace(
            "ollama",
            [
                ModelRecord(id: "dear", caps: ModelCaps(image: true, priceIn: 2, priceOut: 8)),
                ModelRecord(id: "cheap", caps: ModelCaps(efforts: ["low", "high"], priceIn: 0.1, priceOut: 0.4)),
                ModelRecord(id: "mystery"),
                ModelRecord(id: "gratis", caps: ModelCaps(video: true, priceIn: 0, priceOut: 0)),
            ], fetched: "2026-12-01T10:00:00Z")
        return (config, index)
    }

    func testPricesAreWrittenInWords() {
        XCTAssertEqual(ModelPickRows.priceText(ModelCaps()), "price unknown")
        XCTAssertEqual(ModelPickRows.priceText(ModelCaps(priceIn: 0, priceOut: 0)), "free")
        XCTAssertEqual(
            ModelPickRows.priceText(ModelCaps(priceIn: 0.15, priceOut: 0.6)), "$0.15 in, $0.6 out per 1M tokens")
        XCTAssertEqual(
            ModelPickRows.priceText(ModelCaps(priceIn: 3, priceOut: 15)), "$3 in, $15 out per 1M tokens")
    }

    func testModelsSortCheapestFirstUnknownLastTiesById() {
        let (_, index) = setup()
        let sorted = ModelPickRows.cheapestFirst(index.providers["ollama"] ?? [])
        XCTAssertEqual(sorted.map(\.id), ["gratis", "cheap", "dear", "mystery"])
    }

    func testOptionTextListsImageVideoAndEfforts() {
        let (_, index) = setup()
        let records = index.providers["ollama"] ?? []
        XCTAssertEqual(
            ModelPickRows.optionText(records[1]), "cheap (\u{24}0.1 in, \u{24}0.4 out per 1M tokens, effort low/high)")
        XCTAssertTrue(ModelPickRows.optionText(records[0]).hasSuffix(", img)"))
        XCTAssertTrue(ModelPickRows.optionText(records[3]).hasSuffix("free, video)"))
    }

    func testNoProviderMeansNoSections() {
        XCTAssertTrue(ModelPickRows.sections(Config(), ModelIndex(), providers: []).isEmpty)
    }

    func testEveryRoleGetsAnAutoEntryThenTheModelsCheapestFirst() {
        let (config, index) = setup()
        let sections = ModelPickRows.sections(config, index, providers: rows(config))
        XCTAssertEqual(sections.map(\.title), ["Ask (?)", "Translate (?=)", "Snip AI"])
        XCTAssertEqual(sections[2].rows.map(\.role), [.snipText, .snipImage, .snipVideo])
        let ask = sections[0].rows[0]
        XCTAssertEqual(ask.options.count, 5)
        XCTAssertTrue(ask.options[0].label.hasPrefix("Auto: Ollama \u{00B7} gratis (free)"), ask.options[0].label)
        XCTAssertEqual(ask.options[1].value, "ollama/gratis")
        XCTAssertEqual(ask.selected, "")
        XCTAssertNil(ask.warning)
        let image = sections[2].rows[1]
        XCTAssertTrue(image.options[0].label.hasPrefix("Auto: Ollama \u{00B7} dear"), image.options[0].label)
        let video = sections[2].rows[2]
        XCTAssertTrue(video.options[0].label.contains("gratis"))
    }

    func testAutoSaysWhyWhenNothingQualifies() {
        var (config, index) = setup()
        index.replace("ollama", [ModelRecord(id: "text")], fetched: "2026-12-01T10:00:00Z")
        config.providers.entries["ollama"]?.enabled = true
        let image = ModelPickRows.sections(config, index, providers: rows(config))[2].rows[1]
        XCTAssertEqual(image.options[0].label, "Auto: none. No image-capable model among your providers.")
        let video = ModelPickRows.sections(config, index, providers: rows(config))[2].rows[2]
        XCTAssertEqual(video.options[0].label, "Auto: none. No video-capable model among your providers.")
    }

    func testAPickedModelIsSelectedAndAMissingCapabilityWarnsButIsAllowed() {
        var (config, index) = setup()
        config.setPick(.snipImage, "ollama/cheap")
        config.setPick(.ask, "ollama/dear")
        let sections = ModelPickRows.sections(config, index, providers: rows(config))
        XCTAssertEqual(sections[0].rows[0].selected, "ollama/dear")
        XCTAssertNil(sections[0].rows[0].warning)
        let image = sections[2].rows[1]
        XCTAssertEqual(image.selected, "ollama/cheap")
        XCTAssertEqual(
            image.warning, "This model may not read images. It is sent anyway; failures come from the provider.")
        index.replace("ollama", [ModelRecord(id: "other")], fetched: "2026-12-01T10:00:00Z")
        let stale = ModelPickRows.sections(config, index, providers: rows(config))
        XCTAssertEqual(stale[0].rows[0].selected, "", "a pick that is no longer indexed falls back to Auto")
        XCTAssertNil(stale[0].rows[0].warning)
    }

    func testProviderLinesCountModelsAndNameFailures() {
        let (_, index) = setup()
        XCTAssertEqual(ModelPickRows.summary(index, "ollama"), "4 models detected, 1 read images, 1 read video")
        XCTAssertNil(ModelPickRows.summary(index, "groq"))
        XCTAssertEqual(ModelPickRows.detected(index, "ollama"), "4 models, updated 2026-12-01.")
        XCTAssertEqual(ModelPickRows.detected(index, "groq"), "0 models.")
        XCTAssertEqual(ModelPickRows.errorText("no_key"), "Add a key to detect models.")
        XCTAssertEqual(ModelPickRows.errorText("network"), "Could not reach the provider to detect models.")
        XCTAssertEqual(ModelPickRows.errorText("no_models"), "The provider returned no models.")
        XCTAssertTrue(ModelPickRows.errorText("host_mismatch").contains("another host"))
    }

    func testTheModelsPageSitsBetweenProvidersAndTheEngine() {
        XCTAssertEqual(SettingsPage.providers.step(1), .models)
        XCTAssertEqual(SettingsPage.models.step(1), .engine)
        XCTAssertEqual(SettingsPage.models.group, "AI")
        XCTAssertEqual(SettingsPage.resolve("models", current: .general), .models)
    }
}
