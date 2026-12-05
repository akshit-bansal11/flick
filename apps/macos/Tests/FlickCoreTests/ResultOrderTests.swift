import XCTest

@testable import FlickCore

final class ResultOrderTests: XCTestCase {
    private func item(_ id: String, _ score: Float) -> Item {
        Item(id: id, kind: .app, title: id, score: score, source: "apps")
    }

    func testHighestScoreFirstAndTiesKeepFeatureOrder() {
        let rows = [item("a", 0.5), item("b", 1), item("c", 0.5), item("d", 1)]
        XCTAssertEqual(ResultOrder.sorted(rows, limit: nil).map(\.id), ["b", "d", "a", "c"])
    }

    func testLimitCutsAfterSorting() {
        let rows = [item("a", 0), item("b", 2), item("c", 1)]
        XCTAssertEqual(ResultOrder.sorted(rows, limit: 2).map(\.id), ["b", "c"])
    }
}
