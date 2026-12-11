import AppKit
import ApplicationServices

/// Reads the text selected in the frontmost app for Explain this: the focused element's
/// `kAXSelectedTextAttribute`, else a simulated Cmd+C whose result is read and the pasteboard put back as it was.
/// Both need Accessibility; without it nothing is read and the bar says so. Blocking: call off the main thread.
enum SelectedText {
    /// What the bar says when Accessibility is not granted.
    static let needsAccessibility =
        "Explain this needs Accessibility: System Settings, Privacy & Security, Accessibility, then turn on Flick."

    /// Longest wait for the copied text, in 10 ms steps.
    private static let copySteps = 30
    /// `kVK_ANSI_C`.
    private static let keyC: CGKeyCode = 8

    /// Whether Flick may read other apps' interface (Accessibility).
    static var allowed: Bool { AXIsProcessTrusted() }

    /// The selected text, or `nil` when nothing is selected or it cannot be read.
    static func read() -> String? {
        if let text = viaAccessibility(), !text.isEmpty {
            return text
        }
        return viaCopy()
    }

    private static func viaAccessibility() -> String? {
        let system = AXUIElementCreateSystemWide()
        var focused: CFTypeRef?
        guard AXUIElementCopyAttributeValue(system, kAXFocusedUIElementAttribute as CFString, &focused) == .success,
            let focused, CFGetTypeID(focused) == AXUIElementGetTypeID()
        else { return nil }
        let element = unsafeDowncast(focused, to: AXUIElement.self)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, kAXSelectedTextAttribute as CFString, &value) == .success
        else { return nil }
        return value as? String
    }

    /// Cmd+C into the frontmost app; the pasteboard's previous items are restored afterwards.
    private static func viaCopy() -> String? {
        let board = NSPasteboard.general
        let saved = (board.pasteboardItems ?? []).map { item in
            item.types.compactMap { type in item.data(forType: type).map { (type, $0) } }
        }
        let before = board.changeCount
        let source = CGEventSource(stateID: .combinedSessionState)
        for down in [true, false] {
            let event = CGEvent(keyboardEventSource: source, virtualKey: keyC, keyDown: down)
            event?.flags = .maskCommand
            event?.post(tap: .cghidEventTap)
        }
        var step = 0
        while board.changeCount == before && step < copySteps {
            usleep(10_000)
            step += 1
        }
        guard board.changeCount != before else { return nil }
        let text = board.string(forType: .string)
        board.clearContents()
        let restored = saved.map { pairs -> NSPasteboardItem in
            let item = NSPasteboardItem()
            for (type, data) in pairs {
                item.setData(data, forType: type)
            }
            return item
        }
        board.writeObjects(restored)
        return text
    }
}
