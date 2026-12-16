import Carbon.HIToolbox
import FlickCore

/// A global hotkey, registered with Carbon's `RegisterEventHotKey`, which needs no permission. It stays
/// registered until this object is released. Each hotkey has its own id, and its handler acts only on a press of
/// that id, so the launcher and Explain this hotkeys can both be registered.
final class CarbonHotkey {
    /// Distinct hotkey id for the temporary Esc stop key held only while recording.
    static let recordStopId: UInt32 = 100

    private var hotKey: EventHotKeyRef?
    private var handler: EventHandlerRef?
    private let id: UInt32
    private let action: () -> Void
    /// The combo it was registered with (`Alt+Space`).
    let accelerator: String

    /// Registers bare Esc globally while recording. Returns `nil` when macOS refuses it.
    /// UNKNOWN (open question 12): whether Carbon delivers modifierless Esc on current macOS.
    static func escape(action: @escaping () -> Void) -> CarbonHotkey? {
        CarbonHotkey(accelerator: "Esc", id: recordStopId, action: action)
    }

    /// Registers `accelerator` (`Alt+Space`) under `id`. `nil` when it cannot be parsed or another app owns the key.
    init?(accelerator: String, id: UInt32 = 1, action: @escaping () -> Void) {
        guard let chord = Chord.parse(accelerator) else { return nil }
        self.id = id
        self.action = action
        self.accelerator = accelerator
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        let installed = InstallEventHandler(
            GetApplicationEventTarget(),
            { _, event, userData in
                guard let userData else { return OSStatus(eventNotHandledErr) }
                let hotkey = Unmanaged<CarbonHotkey>.fromOpaque(userData).takeUnretainedValue()
                var pressed = EventHotKeyID()
                let read = GetEventParameter(
                    event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil,
                    MemoryLayout<EventHotKeyID>.size, nil, &pressed)
                guard read == noErr, pressed.id == hotkey.id else { return OSStatus(eventNotHandledErr) }
                hotkey.action()
                return noErr
            }, 1, &spec, Unmanaged.passUnretained(self).toOpaque(), &handler)
        guard installed == noErr else { return nil }
        let signature = "FLCK".utf8.reduce(OSType(0)) { $0 << 8 | OSType($1) }
        let hotKeyId = EventHotKeyID(signature: signature, id: id)
        let registered = RegisterEventHotKey(
            chord.keyCode, Self.carbonModifiers(chord.modifiers), hotKeyId, GetApplicationEventTarget(), 0, &hotKey)
        guard registered == noErr else {
            RemoveEventHandler(handler)
            return nil
        }
    }

    deinit {
        if let hotKey { UnregisterEventHotKey(hotKey) }
        if let handler { RemoveEventHandler(handler) }
    }

    private static func carbonModifiers(_ modifiers: Chord.Modifiers) -> UInt32 {
        var flags: UInt32 = 0
        if modifiers.contains(.command) { flags |= UInt32(cmdKey) }
        if modifiers.contains(.shift) { flags |= UInt32(shiftKey) }
        if modifiers.contains(.alt) { flags |= UInt32(optionKey) }
        if modifiers.contains(.ctrl) { flags |= UInt32(controlKey) }
        return flags
    }
}
