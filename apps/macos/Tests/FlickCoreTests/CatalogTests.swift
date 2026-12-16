import CryptoKit
import XCTest

@testable import FlickCore

final class CatalogTests: XCTestCase {
    private func pairs(_ field: String) -> [(String, String)] {
        guard field != "-" else { return [] }
        return field.split(separator: ",").map { pair in
            let parts = pair.split(separator: "=", maxSplits: 1, omittingEmptySubsequences: false)
            return (String(parts[0]), String(parts[1]))
        }
    }

    private func efforts(_ value: String) -> [String] {
        value.split(separator: ";").map(String.init)
    }

    private func number(_ value: String) -> Double? {
        value == "-" ? nil : Double(value)
    }

    func testCatalogVectors() throws {
        let rows = try Vectors.rows("catalog.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            let text = row.joined(separator: " | ")
            switch row[0] {
            case "L":
                XCTAssertEqual(ModelCatalog.lookup(row[1])?.pattern ?? "none", row[2], text)
            case "M":
                var api = ModelInfo(id: row[1])
                for (key, value) in pairs(row[2]) {
                    switch key {
                    case "efforts": api.efforts = efforts(value)
                    case "image": api.image = value == "true"
                    case "video": api.video = value == "true"
                    case "price_in": api.priceIn = number(value)
                    case "price_out": api.priceOut = number(value)
                    default: XCTFail("unknown API field \(key) in \(text)")
                    }
                }
                var want = ModelCaps()
                for (key, value) in pairs(row[4]) {
                    switch key {
                    case "efforts": want.efforts = efforts(value)
                    case "image": want.image = value == "true"
                    case "video": want.video = value == "true"
                    case "price_in": want.priceIn = number(value)
                    case "price_out": want.priceOut = number(value)
                    default: XCTFail("unknown caps field \(key) in \(text)")
                    }
                }
                XCTAssertEqual(ModelCatalog.merge(api, local: row[3] == "true"), want, text)
            default:
                XCTFail("unknown row kind in \(text)")
            }
        }
    }

    func testEntriesLoadAndAreUnique() {
        let entries = ModelCatalog.entries
        XCTAssertFalse(entries.isEmpty)
        var seen = Set<String>()
        for entry in entries {
            XCTAssertEqual(entry.pattern, entry.pattern.lowercased())
            XCTAssertTrue(seen.insert("\(entry.pattern) \(entry.kind)").inserted, entry.pattern)
        }
    }

    func testBundledCatalogMatchesItsRecordedHash() throws {
        let rows = try Vectors.rows("data-hashes.txt").filter { $0[0] == "F" && $0[2] == "catalog.json" }
        XCTAssertEqual(rows.count, 1)
        let data = try XCTUnwrap(ModelCatalog.bundledData())
        let digest = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        XCTAssertEqual(digest, rows.first?[3])
    }
}
