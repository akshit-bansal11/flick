import Carbon.HIToolbox
import FlickCore

/// A global hotkey, registered with Carbon's `RegisterEventHotKey`, which needs no permission. It stays
/// registered until this object is released.
final class CarbonHotkey {
    private var hotKey: EventHotKeyRef?
    private var handler: EventHandlerRef?
    private let action: () -> Void

    /// Registers `accelerator` (`Alt+Space`). `nil` when it cannot be parsed or another app owns the key.
    init?(accelerator: String, action: @escaping () -> Void) {
        guard let chord = Chord.parse(accelerator) else { return nil }
        self.action = action
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        let installed = InstallEventHandler(
            GetApplicationEventTarget(),
            { _, _, userData in
                guard let userData else { return OSStatus(eventNotHandledErr) }
                Unmanaged<CarbonHotkey>.fromOpaque(userData).takeUnretainedValue().action()
                return noErr
            }, 1, &spec, Unmanaged.passUnretained(self).toOpaque(), &handler)
        guard installed == noErr else { return nil }
        let signature = "FLCK".utf8.reduce(OSType(0)) { $0 << 8 | OSType($1) }
        let id = EventHotKeyID(signature: signature, id: 1)
        let registered = RegisterEventHotKey(
            chord.keyCode, Self.carbonModifiers(chord.modifiers), id, GetApplicationEventTarget(), 0, &hotKey)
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
