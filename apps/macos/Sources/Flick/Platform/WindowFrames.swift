import AppKit
import FlickCore

/// The windows on one display for the window area (`CGWindowListCopyWindowInfo`, on-screen only, without desktop
/// elements). Bounds need no permission; window titles, which do, are never read.
enum WindowFrames {
    /// The windows that can be picked on `display`, front first, in its top-left points, paired with window numbers.
    static func entries(on display: CGDirectDisplayID) -> [(rect: SnipRect, id: UInt32)] {
        let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
        let raw = (CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]]) ?? []
        let windows = raw.compactMap { info -> SnipWindowInfo? in
            guard let layer = (info[kCGWindowLayer as String] as? NSNumber)?.intValue,
                let pid = (info[kCGWindowOwnerPID as String] as? NSNumber)?.int32Value,
                let bounds = info[kCGWindowBounds as String] as? NSDictionary,
                let rect = CGRect(dictionaryRepresentation: bounds as CFDictionary)
            else { return nil }
            let id = (info[kCGWindowNumber as String] as? NSNumber)?.uint32Value ?? 0
            let alpha = (info[kCGWindowAlpha as String] as? NSNumber)?.doubleValue ?? 1
            return SnipWindowInfo(id: id, layer: layer, pid: pid, alpha: alpha, bounds: snipRect(rect))
        }
        return WindowPick.entries(windows, display: snipRect(CGDisplayBounds(display)), ownPid: getpid())
    }

    /// The windows that can be picked on `display`, front first, in its top-left points.
    static func list(on display: CGDirectDisplayID) -> [SnipRect] {
        entries(on: display).map(\.rect)
    }

    private static func snipRect(_ r: CGRect) -> SnipRect {
        SnipRect(x: Double(r.minX), y: Double(r.minY), w: Double(r.width), h: Double(r.height))
    }
}
