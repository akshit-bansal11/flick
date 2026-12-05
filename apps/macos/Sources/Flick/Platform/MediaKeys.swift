import AppKit
import FlickCore

/// Presses the media keys with system-defined events (`NX_SYSDEFINED`), which any player that listens to the
/// keyboard media keys receives. The Mac has one play/pause key, so Play and Pause both toggle.
struct MacMediaKeys: MediaBackend {
    /// The event could not be built.
    struct Failed: Error {}

    /// `NX_KEYTYPE_PLAY`, `NX_KEYTYPE_NEXT`, `NX_KEYTYPE_PREVIOUS`.
    private static func keyCode(_ cmd: MediaCmd) -> Int {
        switch cmd {
        case .playPause, .play, .pause: return 16
        case .next: return 17
        case .previous: return 18
        }
    }

    func control(_ cmd: MediaCmd) async throws {
        let key = MacMediaKeys.keyCode(cmd)
        try post(key, down: true)
        try post(key, down: false)
    }

    private func post(_ key: Int, down: Bool) throws {
        let state = down ? 0xA : 0xB
        let flags = NSEvent.ModifierFlags(rawValue: UInt(state << 8))
        guard
            let event = NSEvent.otherEvent(
                with: .systemDefined, location: .zero, modifierFlags: flags, timestamp: 0, windowNumber: 0,
                context: nil, subtype: 8, data1: (key << 16) | (state << 8), data2: -1),
            let cgEvent = event.cgEvent
        else { throw Failed() }
        cgEvent.post(tap: .cghidEventTap)
    }
}
