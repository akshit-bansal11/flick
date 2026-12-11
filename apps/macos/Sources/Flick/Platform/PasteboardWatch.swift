import AppKit
import FlickCore

/// The general pasteboard for clipboard history. `ClipboardFeature` polls `changeCount` only while it is on and not
/// paused (macOS has no copy notification); the types are checked for exclusion markers before any text is read.
/// Nothing here logs or keeps the text.
struct MacPasteboard: PasteboardSource {
    func changeCount() -> Int {
        NSPasteboard.general.changeCount
    }

    func types() -> [String] {
        NSPasteboard.general.types?.map(\.rawValue) ?? []
    }

    func text() -> String? {
        NSPasteboard.general.string(forType: .string)
    }

    func frontApp() async -> String {
        await MainActor.run { NSWorkspace.shared.frontmostApplication?.localizedName ?? "" }
    }
}
