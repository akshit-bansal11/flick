import XCTest

@testable import FlickCore

/// `apps/desktop/src/snip/colour.test.ts` and the imaging checks of `crates/snip/src/imaging.rs`, ported.
final class SnipColourTests: XCTestCase {
    func testWritesHexAndRgb() {
        let colour = SnipColourPick(r: 12, g: 34, b: 255)
        XCTAssertEqual(colour.hex, "#0C22FF")
        XCTAssertEqual(colour.rgbText, "rgb(12, 34, 255)")
    }

    func testBlackAndWhiteAreTheLightnessEndsWithNoHue() {
        XCTAssertEqual(SnipColourPick(r: 0, g: 0, b: 0).oklchText, "oklch(0 0 0)")
        XCTAssertEqual(SnipColourPick(r: 255, g: 255, b: 255).oklchText, "oklch(1 0 0)")
    }

    func testMatchesThePublishedOklchOfSrgbRed() {
        XCTAssertEqual(SnipColourPick(r: 255, g: 0, b: 0).oklchText, "oklch(0.628 0.258 29.2)")
    }

    private func pixels(_ count: Int, _ rgb: (UInt8, UInt8, UInt8)) -> [UInt8] {
        (0..<count).flatMap { _ in [rgb.0, rgb.1, rgb.2, 255] }
    }

    func testAllBlackIsBlank() {
        XCTAssertTrue(SnipPixels.isMostlyBlack(pixels(400, (0, 0, 0))))
    }

    func testBlackWithAVisibleTextAreaIsNotBlank() {
        XCTAssertFalse(SnipPixels.isMostlyBlack(pixels(20, (255, 255, 255)) + pixels(80, (0, 0, 0))))
    }

    func testDarkThemeIsNotBlank() {
        XCTAssertFalse(SnipPixels.isMostlyBlack(pixels(400, (30, 30, 30))))
        XCTAssertFalse(SnipPixels.isMostlyBlack([]))
    }

    func testLongEdgeIsScaledDownForTheApi() {
        let big = SnipPixels.fitLongEdge(width: 3000, height: 1000, maxEdge: SnipPixels.apiMaxEdge)
        XCTAssertEqual(big.width, 1568)
        XCTAssertEqual(big.height, 523)
        let small = SnipPixels.fitLongEdge(width: 300, height: 120, maxEdge: SnipPixels.apiMaxEdge)
        XCTAssertEqual(small.width, 300)
        XCTAssertEqual(small.height, 120)
    }

    func testHexReadsOnePixel() {
        XCTAssertEqual(SnipPixels.hex([1, 2, 3, 255, 250, 128, 0, 255], at: 1), "#FA8000")
    }
}
