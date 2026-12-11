import AppKit
import FlickCore

/// Opens, reveals and copies through `NSWorkspace` and `NSPasteboard`.
struct SystemOpener: Opener {
    /// Why a path or link could not be opened. The text never carries the path.
    struct Failed: Error, CustomStringConvertible {
        let description: String
    }

    func open(path: String) throws {
        let url = URL(fileURLWithPath: path)
        if url.pathExtension.lowercased() == "app" {
            NSWorkspace.shared.openApplication(
                at: url, configuration: NSWorkspace.OpenConfiguration(), completionHandler: nil)
        } else if !NSWorkspace.shared.open(url) {
            throw Failed(description: "could not open that file")
        }
    }

    func open(url: String) throws {
        guard let link = URL(string: url), ["http", "https"].contains(link.scheme?.lowercased() ?? ""),
            NSWorkspace.shared.open(link)
        else { throw Failed(description: "could not open that link") }
    }

    func reveal(path: String) {
        NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: path)])
    }

    /// Marked transient (`org.nspasteboard.TransientType`), so clipboard history skips Flick's own copies.
    func copy(_ text: String) {
        Paste.copy(text)
    }
}
