import Foundation

/// What a feature needs from the shell to act on a result: open, reveal and copy. The app implements it with
/// `NSWorkspace` and `NSPasteboard`; tests pass a fake.
public protocol Opener: Sendable {
    /// Opens a file, folder or application bundle with its default handler.
    func open(path: String) throws
    /// Opens an `http` or `https` link in the default browser.
    func open(url: String) throws
    /// Shows `path` selected in Finder.
    func reveal(path: String)
    /// Puts `text` on the clipboard.
    func copy(_ text: String)
}
