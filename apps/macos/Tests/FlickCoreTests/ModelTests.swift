import XCTest

@testable import FlickCore

final class ModelTests: XCTestCase {
    private func price(_ text: String) -> Double? {
        text == "-" ? nil : Double(text)
    }

    func testModelVectors() throws {
        var index = ModelIndex()
        let rows = try Vectors.rows("models.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            let text = row.joined(separator: " | ")
            switch row[0] {
            case "N":
                index = ModelIndex()
            case "I":
                let efforts = row[7] == "-" ? [] : row[7].split(separator: ";").map(String.init)
                let caps = ModelCaps(
                    efforts: efforts, image: row[3] == "true", video: row[4] == "true", priceIn: price(row[5]),
                    priceOut: price(row[6]))
                let records = (index.providers[row[1]] ?? []) + [ModelRecord(id: row[2], caps: caps)]
                index.replace(row[1], records, fetched: "t")
            case "Q":
                let enabled = row[1] == "-" ? [] : row[1].split(separator: ";").map(String.init)
                let role = try XCTUnwrap(ModelRole.parse(row[2]), text)
                let pick = row[3] == "-" ? nil : row[3]
                let got = ModelResolve.resolve(index, enabled: enabled, role: role, pick: pick)
                    .map { "\($0.provider)/\($0.model)/\($0.auto ? "auto" : "pinned")" }
                XCTAssertEqual(got ?? "none", row[4], text)
            case "R":
                XCTAssertEqual(ModelRole.parse(row[1])?.rawValue ?? "-", row[2], text)
            case "J":
                XCTAssertEqual(ModelIndex(json: row[1]).providers.count, Int(row[2]), text)
            default:
                XCTFail("unknown row kind in \(text)")
            }
        }
    }

    func testIndexRoundTripsAndGarbageIsEmpty() {
        var index = ModelIndex()
        let caps = ModelCaps(efforts: ["low", "high"], image: true, video: false, priceIn: 0.5, priceOut: nil)
        index.replace("a", [ModelRecord(id: "m", caps: caps), ModelRecord(id: "n")], fetched: "2026-12-01T00:00:00Z")
        let back = ModelIndex(json: index.toJSON())
        XCTAssertEqual(back, index)
        XCTAssertEqual(ModelIndex(json: ""), ModelIndex())
        XCTAssertEqual(ModelIndex(json: "{\"version\":1,\"providers\":{\"a\":[{\"id\":3}]}}"), ModelIndex())
        XCTAssertEqual(ModelIndex(json: "{\"version\":1,\"providers\":{\"a\":[{\"image\":\"yes\"}]}}"), ModelIndex())
    }

    func testRemoveForgetsAProvider() {
        var index = ModelIndex()
        index.replace("a", [ModelRecord(id: "m")], fetched: "t")
        index.remove("a")
        XCTAssertEqual(index, ModelIndex())
    }

    func testPicksRoundTripThroughTheConfigFile() throws {
        var config = Config()
        config.models.translate = "openai/gpt-4o-mini"
        config.setPick(.snipVideo, "gemini/gemini-4-neon")
        config.setPick(.ask, "ollama/qwen3")
        config.keys = ["model": "Cmd+M"]
        let again = try Config(TomlParser.parse(config.text()))
        XCTAssertEqual(again.pick(.translate), "openai/gpt-4o-mini")
        XCTAssertEqual(again.pick(.snipVideo), "gemini/gemini-4-neon")
        XCTAssertEqual(again.pick(.ask), "ollama/qwen3")
        XCTAssertNil(again.pick(.snipText))
        XCTAssertEqual(again.keys, ["model": "Cmd+M"])
    }

    func testNoPicksWriteNoTables() throws {
        let text = Config().text()
        XCTAssertFalse(text.contains("[models]"))
        XCTAssertFalse(text.contains("[keys]"))
    }

    func testClearedPicksAndUnknownKeysSurvive() throws {
        var config = try Config(TomlParser.parse("[models]\ntranslate = \"a/b\"\nfuture = \"x\"\n"))
        XCTAssertEqual(config.pick(.translate), "a/b")
        config.setPick(.translate, nil)
        let text = config.text()
        XCTAssertFalse(text.contains("translate"))
        XCTAssertTrue(text.contains("future"))
    }
}
