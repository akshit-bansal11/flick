import XCTest

@testable import FlickCore

final class SseTests: XCTestCase {
    private func bytes(_ hex: String) -> [UInt8] {
        var output: [UInt8] = []
        var index = hex.startIndex
        while let next = hex.index(index, offsetBy: 2, limitedBy: hex.endIndex), index < hex.endIndex {
            if let byte = UInt8(hex[index..<next], radix: 16) {
                output.append(byte)
            }
            index = next
        }
        return output
    }

    private func show(_ events: [SseEvent]) -> String {
        events.isEmpty ? "-" : events.map { "\($0.event ?? "-")>\($0.data)" }.joined(separator: " ;; ")
    }

    func testSseVectorsMatchRust() throws {
        let rows = try Vectors.rows("sse.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            XCTAssertEqual(row[0], "S")
            let chunks = row[1].split(separator: " ").map { bytes(String($0)) }
            let parser = SseParser()
            let events = try chunks.flatMap { try parser.push($0) }
            XCTAssertEqual(show(events), row[2], "sse.txt: \(row[1])")

            // Every two-way split of the whole input gives the same events.
            let whole = chunks.flatMap { $0 }
            for at in 0...whole.count {
                let split = SseParser()
                let again = try split.push(whole[..<at]) + split.push(whole[at...])
                XCTAssertEqual(show(again), row[2], "sse.txt split at \(at): \(row[1])")
            }
        }
    }

    func testOverlongLineIsADecodeError() {
        let parser = SseParser()
        let line = [UInt8](repeating: 0x61, count: SseParser.maxLineBytes + 1)
        XCTAssertThrowsError(try parser.push(line)) {
            XCTAssertEqual($0 as? ProviderError, .decode("sse line too long"))
        }
    }
}
