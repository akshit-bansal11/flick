import AppKit
import FlickCore

/// The windows on one display for the window area (`CGWindowListCopyWindowInfo`, on-screen only, without desktop
/// elements). Bounds need no permission; window titles, which do, are never read.
enum WindowFrames {
    /// The windows that can be picked on `display`, front first, in its top-left points.
    static func list(on display: CGDirectDisplayID) -> [SnipRect] {
        let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
        let raw = (CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]]) ?? []
        let windows = raw.compactMap { info -> SnipWindowInfo? in
            guard let layer = (info[kCGWindowLayer as String] as? NSNumber)?.intValue,
                let pid = (info[kCGWindowOwnerPID as String] as? NSNumber)?.int32Value,
                let bounds = info[kCGWindowBounds as String] as? NSDictionary,
                let rect = CGRect(dictionaryRepresentation: bounds as CFDictionary)
            else { return nil }
            let alpha = (info[kCGWindowAlpha as String] as? NSNumber)?.doubleValue ?? 1
            return SnipWindowInfo(layer: layer, pid: pid, alpha: alpha, bounds: snipRect(rect))
        }
        return WindowPick.frames(windows, display: snipRect(CGDisplayBounds(display)), ownPid: getpid())
    }

    private static func snipRect(_ r: CGRect) -> SnipRect {
        SnipRect(x: Double(r.minX), y: Double(r.minY), w: Double(r.width), h: Double(r.height))
    }
}
