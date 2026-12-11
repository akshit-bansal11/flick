import AppKit
import ApplicationServices
import FlickCore

/// Pastes text into the app behind the bar (`win::paste::paste_text`): the text goes on the pasteboard, marked
/// transient so clipboard managers skip it, then Cmd+V and `caretBack` Left presses are posted. Posting keys needs
/// Accessibility; without it the text is only copied and the bar says to press Cmd+V. The text is never logged.
enum Paste {
    /// What the bar says when the text was copied but could not be pasted.
    static let copiedOnly =
        "Copied, press Cmd+V to paste. To paste for you, \(Brand.displayName) needs Accessibility: System Settings, "
        + "Privacy & Security, Accessibility."

    /// `kVK_ANSI_V`.
    private static let keyV: CGKeyCode = 9
    /// `kVK_LeftArrow`.
    private static let keyLeft: CGKeyCode = 123
    /// Time for the app behind the bar to take the keyboard back after the bar hides, in microseconds.
    private static let focusWait: useconds_t = 80_000

    /// Whether the app may post keys to other apps (Accessibility).
    static var allowed: Bool { AXIsProcessTrusted() }

    /// Puts `text` on the general pasteboard, marked transient (`org.nspasteboard.TransientType`).
    static func copy(_ text: String) {
        let board = NSPasteboard.general
        board.clearContents()
        board.setString(text, forType: .string)
        board.setData(Data(), forType: NSPasteboard.PasteboardType("org.nspasteboard.TransientType"))
    }

    /// Waits for the focus to return, then posts Cmd+V and `caretBack` Left presses. Blocking: call off the main
    /// thread.
    static func sendKeys(caretBack: Int) {
        usleep(focusWait)
        let source = CGEventSource(stateID: .combinedSessionState)
        press(keyV, flags: .maskCommand, source)
        for _ in 0..<max(caretBack, 0) {
            press(keyLeft, flags: [], source)
        }
    }

    /// Key down then key up with exactly `flags`, so a held Shift never turns the Left presses into a selection.
    private static func press(_ key: CGKeyCode, flags: CGEventFlags, _ source: CGEventSource?) {
        for down in [true, false] {
            let event = CGEvent(keyboardEventSource: source, virtualKey: key, keyDown: down)
            event?.flags = flags
            event?.post(tap: .cghidEventTap)
        }
    }
}

/// The general pasteboard's plain text, read for `{clipboard}` when a snippet that has it is chosen.
struct PasteboardText: ClipboardText {
    func read() -> String? {
        NSPasteboard.general.string(forType: .string)
    }
}
