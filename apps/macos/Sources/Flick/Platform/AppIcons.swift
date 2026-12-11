import AppKit

/// Application icons from `NSWorkspace`, kept in a small least-recently-used cache. Main thread only: rows draw on
/// the main thread, and no icon is read while the user types (a row asks when it is drawn).
@MainActor
final class AppIcons {
    private let cache = NSCache<NSString, NSImage>()

    init(limit: Int = 64) {
        cache.countLimit = limit
    }

    /// The icon of the file or bundle at `path`, `size` points square.
    func icon(forFile path: String, size: CGFloat) -> NSImage {
        if let known = cache.object(forKey: path as NSString), known.size.width == size {
            return known
        }
        let image = NSWorkspace.shared.icon(forFile: path)
        image.size = NSSize(width: size, height: size)
        cache.setObject(image, forKey: path as NSString)
        return image
    }
}
