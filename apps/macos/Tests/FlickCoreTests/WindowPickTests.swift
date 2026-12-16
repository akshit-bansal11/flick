import XCTest

@testable import FlickCore

/// The window area's maths: Quartz global points to one display, clipping, filtering and the window under a point.
final class WindowPickTests: XCTestCase {
    private func window(_ x: Double, _ y: Double, _ w: Double, _ h: Double, layer: Int = 0, pid: Int32 = 7)
        -> SnipWindowInfo
    {
        SnipWindowInfo(layer: layer, pid: pid, alpha: 1, bounds: SnipRect(x: x, y: y, w: w, h: h))
    }

    func testASecondDisplayAboveAndLeftOfTheMainOne() {
        // Quartz puts the main display's top-left at 0,0; a display up and to the left has negative origins.
        let display = SnipRect(x: -1920, y: -1080, w: 1920, h: 1080)
        let r = WindowPick.toDisplay(SnipRect(x: -1800, y: -1000, w: 400, h: 300), display: display)
        XCTAssertEqual(r, SnipRect(x: 120, y: 80, w: 400, h: 300))
        let frames = WindowPick.frames([window(-1800, -1000, 400, 300)], display: display, ownPid: 1)
        XCTAssertEqual(frames, [SnipRect(x: 120, y: 80, w: 400, h: 300)])
    }

    func testAWindowPartlyOffTheDisplayKeepsOnlyItsPartOnIt() {
        let display = SnipRect(x: 0, y: 0, w: 1440, h: 900)
        let windows = [window(1240, 800, 400, 300), window(-100, -50, 300, 200)]
        let frames = WindowPick.frames(windows, display: display, ownPid: 1)
        XCTAssertEqual(frames, [SnipRect(x: 1240, y: 800, w: 200, h: 100), SnipRect(x: 0, y: 0, w: 200, h: 150)])
    }

    func testOnlyOrdinaryVisibleWindowsOfOtherAppsOnTheDisplay() {
        let display = SnipRect(x: 0, y: 0, w: 1440, h: 900)
        var hidden = window(10, 10, 100, 100)
        hidden.alpha = 0
        let windows = [
            window(10, 10, 100, 100, layer: 25),  // the menu bar and status items
            window(10, 10, 100, 100, pid: 1),  // this app
            hidden,
            window(2000, 10, 100, 100),  // another display
            window(10, 10, 2, 100),  // too thin
            window(20, 30, 100, 100),
        ]
        let frames = WindowPick.frames(windows, display: display, ownPid: 1)
        XCTAssertEqual(frames, [SnipRect(x: 20, y: 30, w: 100, h: 100)])
    }

    func testTheFrontmostWindowUnderThePointerWins() {
        let windows = [SnipRect(x: 50, y: 50, w: 100, h: 100), SnipRect(x: 0, y: 0, w: 400, h: 400)]
        XCTAssertEqual(WindowPick.at(windows, SnipPoint(x: 60, y: 60)), 0)
        XCTAssertEqual(WindowPick.at(windows, SnipPoint(x: 10, y: 10)), 1)
        XCTAssertEqual(WindowPick.at(windows, SnipPoint(x: 150, y: 60)), 1)
        XCTAssertNil(WindowPick.at(windows, SnipPoint(x: 400, y: 10)))
    }

    func testEachAreaMapsToPixels() {
        // Retina: 2 pixels a point. Rectangle, window (clipped frame) and the whole screen all go through the crop.
        let (w, h) = (2880, 1800)
        let rect = SnipGeometry.selectionToPixels(SnipRect(x: 10, y: 20, w: 30, h: 40), scale: 2, width: w, height: h)
        XCTAssertEqual(rect, SnipPixelRect(x: 20, y: 40, w: 60, h: 80))
        let frame = WindowPick.clip(SnipRect(x: 1240, y: 800, w: 400, h: 300), SnipSize(w: 1440, h: 900))
        XCTAssertEqual(
            frame.flatMap { SnipGeometry.selectionToPixels($0, scale: 2, width: w, height: h) },
            SnipPixelRect(x: 2480, y: 1600, w: 400, h: 200))
        let whole = SnipRect(x: 0, y: 0, w: 1440, h: 900)
        let screen = SnipGeometry.selectionToPixels(whole, scale: 2, width: w, height: h)
        XCTAssertEqual(screen, SnipPixelRect(x: 0, y: 0, w: 2880, h: 1800))
        XCTAssertEqual(
            SnipGeometry.selectionToPixels(SnipRect(x: 0, y: 0, w: 1440, h: 900), scale: 1, width: 1440, height: 900),
            SnipPixelRect(x: 0, y: 0, w: 1440, h: 900))
    }

    func testTheScreenshotToastNamesTheFile() {
        var s = SnipState()
        s.phase = .result
        s.result = .shot(path: "/Users/a/Pictures/Flick/shot-20261216-093000.png")
        XCTAssertEqual(SnipCard.toast(s), "Screenshot copied and saved: shot-20261216-093000.png")
    }

    func testEntriesKeepWindowNumbers() {
        let display = SnipRect(x: 0, y: 0, w: 1440, h: 900)
        let windows = [
            SnipWindowInfo(id: 42, layer: 0, pid: 7, alpha: 1, bounds: SnipRect(x: 10, y: 20, w: 300, h: 200)),
            SnipWindowInfo(id: 99, layer: 0, pid: 1, alpha: 1, bounds: SnipRect(x: 10, y: 20, w: 300, h: 200)),
        ]
        let picked = WindowPick.entries(windows, display: display, ownPid: 1)
        XCTAssertEqual(picked.count, 1)
        XCTAssertEqual(picked[0].id, 42)
        XCTAssertEqual(picked[0].rect, SnipRect(x: 10, y: 20, w: 300, h: 200))
    }
}
