import XCTest

@testable import FlickCore

/// `crates/snip/src/geometry.rs` tests and `apps/desktop/src/snip/geometry.test.ts`, ported.
final class SnipGeometryTests: XCTestCase {
    private func rect(_ x: Double, _ y: Double, _ w: Double, _ h: Double) -> SnipRect {
        SnipRect(x: x, y: y, w: w, h: h)
    }

    private func px(_ x: Int, _ y: Int, _ w: Int, _ h: Int) -> SnipPixelRect {
        SnipPixelRect(x: x, y: y, w: w, h: h)
    }

    private func pixels(_ sel: SnipRect, _ scale: Double, _ width: Int, _ height: Int) -> SnipPixelRect? {
        SnipGeometry.selectionToPixels(sel, scale: scale, width: width, height: height)
    }

    func testPixelsIdentityAtScaleOne() {
        XCTAssertEqual(pixels(rect(10, 20, 100, 50), 1, 1000, 500), px(10, 20, 100, 50))
    }

    func testPixelsScaleOnRetina() {
        XCTAssertEqual(pixels(rect(10, 20, 100, 50), 2, 2000, 1000), px(20, 40, 200, 100))
    }

    func testPixelsClampedToImage() {
        XCTAssertEqual(pixels(rect(-20, 50, 320, 350), 1, 100, 100), px(0, 50, 100, 50))
    }

    func testPixelsTooSmallIsNil() {
        XCTAssertNil(pixels(rect(10, 10, 3, 80), 1, 100, 100))
        XCTAssertNil(pixels(rect(10, 10, 80, 3), 1, 100, 100))
    }

    func testPixelsFractionalScaleRoundsEdges() {
        XCTAssertEqual(pixels(rect(10, 10, 40, 40), 1.5, 300, 300), px(15, 15, 60, 60))
    }

    func testPixelsBadScaleIsNil() {
        for scale in [0, -1, Double.nan, Double.infinity] {
            XCTAssertNil(pixels(rect(0, 0, 50, 50), scale, 100, 100))
        }
    }

    func testPixelsDraggedBackwardsStillCounts() {
        XCTAssertEqual(pixels(rect(110, 70, -100, -50), 1, 1000, 500), px(10, 20, 100, 50))
    }

    func testPixelUnderAPointFloorsOnRetina() {
        let at = SnipGeometry.pixelAt(SnipPoint(x: 10.7, y: 3.2), scale: 2)
        XCTAssertEqual(at?.x, 21)
        XCTAssertEqual(at?.y, 6)
        XCTAssertNil(SnipGeometry.pixelAt(SnipPoint(x: -1, y: 0), scale: 2))
    }

    private let screen = SnipSize(w: 1920, h: 1080)
    private let card = SnipSize(w: 440, h: 220)

    func testCardBelowWhenItFits() {
        XCTAssertEqual(SnipGeometry.cardPosition(rect(100, 100, 200, 100), card, screen), SnipPoint(x: 100, y: 208))
    }

    func testCardAboveWhenBelowDoesNotFit() {
        XCTAssertEqual(SnipGeometry.cardPosition(rect(100, 900, 200, 100), card, screen), SnipPoint(x: 100, y: 672))
    }

    func testCardClampedAtRightEdgeAndTop() {
        XCTAssertEqual(SnipGeometry.cardPosition(rect(1800, 10, 100, 1060), card, screen), SnipPoint(x: 1480, y: 0))
        XCTAssertEqual(SnipGeometry.cardPosition(rect(1800, 20, 100, 1040), card, screen), SnipPoint(x: 1480, y: 0))
    }

    func testDragRectStaysOnScreen() {
        let small = SnipSize(w: 1000, h: 600)
        let r = SnipGeometry.rectBetween(SnipPoint(x: 50, y: 50), SnipPoint(x: -40, y: -10), small)
        XCTAssertEqual(r, rect(0, 0, 50, 50))
    }

    func testCentredMovedAndResized() {
        let small = SnipSize(w: 1000, h: 600)
        let centre = SnipGeometry.centred(small)
        XCTAssertEqual(centre, rect(250, 150, 500, 300))
        XCTAssertEqual(SnipGeometry.moved(centre, -5000, 0, small).x, 0)
        XCTAssertEqual(SnipGeometry.resized(centre, 5000, -5000, small), rect(250, 150, 750, 4))
    }

    func testLoupeFlipsNearTheEdges() {
        let small = SnipSize(w: 1000, h: 600)
        XCTAssertEqual(SnipGeometry.loupePosition(SnipPoint(x: 100, y: 100), small), SnipPoint(x: 124, y: 124))
        XCTAssertEqual(SnipGeometry.loupePosition(SnipPoint(x: 990, y: 590), small), SnipPoint(x: 806, y: 382))
    }
}
