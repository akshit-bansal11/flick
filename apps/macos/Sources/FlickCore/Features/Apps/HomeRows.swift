import Foundation

/// The list an empty bar shows: pinned items in pin order, then recent picks.
public enum HomeRows {
    /// Recent picks shown below the pins.
    public static let recentMax = 8

    /// Rows for `pins` (at most `maxPins` ids, `app:` or `file:`), then up to `recentMax` of `recents` newest first
    /// that are not pinned. Apps come from `apps`; one no longer installed is left out. Files are built from the
    /// path alone, so a missing file is reported when it is opened.
    public static func rows(pins: [String], recents: [FrecencyRow], apps: AppIndex?) -> [Item] {
        var out: [Item] = []
        for pin in pins {
            if let row = row(for: pin, kind: nil, apps: apps) {
                out.append(row)
            }
        }
        let newest = recents.filter { !pins.contains($0.itemKey) }.sorted { $0.lastUsedMs > $1.lastUsedMs }
        var shown = 0
        for recent in newest where shown < recentMax {
            if let row = row(for: recent.itemKey, kind: recent.kind, apps: apps) {
                out.append(row)
                shown += 1
            }
        }
        return out
    }

    private static func row(for key: String, kind: String?, apps: AppIndex?) -> Item? {
        if key.hasPrefix("app:") {
            return apps?.app(at: String(key.dropFirst(4))).map { AppsFeature.row($0) }
        }
        if key.hasPrefix("file:") {
            return FileItems.row(path: String(key.dropFirst(5)), isDirectory: kind == "folder")
        }
        return nil
    }
}
