import Foundation

/// One on-screen window as `CGWindowListCopyWindowInfo` reports it: its layer, owner, opacity and bounds in Quartz
/// global points (origin at the main display's top-left, y down). Titles are never read.
public struct SnipWindowInfo: Equatable, Sendable {
    /// `kCGWindowNumber`.
    public var id: UInt32
    /// `kCGWindowLayer`; 0 is ordinary app windows.
    public var layer: Int
    /// `kCGWindowOwnerPID`.
    public var pid: Int32
    /// `kCGWindowAlpha`.
    public var alpha: Double
    /// `kCGWindowBounds`.
    public var bounds: SnipRect

    /// A window with these values.
    public init(id: UInt32 = 0, layer: Int, pid: Int32, alpha: Double, bounds: SnipRect) {
        self.id = id
        self.layer = layer
        self.pid = pid
        self.alpha = alpha
        self.bounds = bounds
    }
}

/// The window area's maths (`windowAt` of `geometry.ts` and the window frames of the Windows shell): which windows
/// can be picked on one display, as rectangles in that display's top-left points, front first.
public enum WindowPick {
    /// Like `frames`, pairing each clipped rectangle with its window number.
    public static func entries(
        _ windows: [SnipWindowInfo], display: SnipRect, ownPid: Int32
    ) -> [(rect: SnipRect, id: UInt32)] {
        let screen = SnipSize(w: display.w, h: display.h)
        return windows.compactMap { window in
            guard window.layer == 0, window.pid != ownPid, window.alpha > 0 else { return nil }
            guard let clipped = clip(toDisplay(window.bounds, display: display), screen) else { return nil }
            return (rect: clipped, id: window.id)
        }
    }

    /// The windows of `windows` (front to back) that can be picked on `display` (its Quartz global bounds): ordinary
    /// layer, not this app's own (`ownPid`), visible, and at least `SnipGeometry.minSide` a side once clipped to
    /// the display. A window partly off the display keeps only its part on it.
    public static func frames(_ windows: [SnipWindowInfo], display: SnipRect, ownPid: Int32) -> [SnipRect] {
        entries(windows, display: display, ownPid: ownPid).map(\.rect)
    }

    /// `r` (Quartz global points) in the top-left points of `display` (also Quartz global).
    public static func toDisplay(_ r: SnipRect, display: SnipRect) -> SnipRect {
        SnipRect(x: r.x - display.x, y: r.y - display.y, w: r.w, h: r.h)
    }

    /// The part of `r` on a screen of `screen` points; `nil` when under `SnipGeometry.minSide` a side.
    public static func clip(_ r: SnipRect, _ screen: SnipSize) -> SnipRect? {
        let (x0, y0) = (max(r.x, 0), max(r.y, 0))
        let (x1, y1) = (min(r.x + r.w, screen.w), min(r.y + r.h, screen.h))
        let clipped = SnipRect(x: x0, y: y0, w: x1 - x0, h: y1 - y0)
        return SnipGeometry.isUsable(clipped) ? clipped : nil
    }

    /// Index of the first (frontmost) rectangle containing `p`, or `nil`.
    public static func at(_ windows: [SnipRect], _ p: SnipPoint) -> Int? {
        windows.firstIndex { r in p.x >= r.x && p.x < r.x + r.w && p.y >= r.y && p.y < r.y + r.h }
    }
}
