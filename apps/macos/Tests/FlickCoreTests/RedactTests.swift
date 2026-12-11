import XCTest

@testable import FlickCore

final class RedactTests: XCTestCase {
    func testRedactVectorsMatchRust() throws {
        let rows = try Vectors.rows("redact.txt")
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            XCTAssertEqual(row[0], "R")
            let redactor = Redactor()
            if row[1] != "-" {
                for literal in row[1].components(separatedBy: " ; ") {
                    redactor.register(literal)
                }
            }
            XCTAssertEqual(redactor.redact(row[2]), row[3], "redact.txt: \(row[2])")
        }
    }

    func testEveryPatternCompiled() {
        XCTAssertEqual(Redactor.patternCount, SecretDetector.sourceCount + 1)
    }

    func testUnregisterAllForgetsValues() {
        let redactor = Redactor()
        let value = "stored" + "-value-" + "123"
        redactor.register(value)
        redactor.register(value)
        XCTAssertEqual(redactor.redact("x \(value) y"), "x [REDACTED] y")
        redactor.unregisterAll()
        XCTAssertEqual(redactor.redact("x \(value) y"), "x \(value) y")
    }
}
