import AppKit
import FlickCore

/// One button that records a key combination (`HotkeyField.tsx`): click Change, press the keys, Esc cancels.
/// While it records, the keys go to it and nowhere else. Checking the combo is the caller's job.
final class HotkeyField: NSButton {
    private let name: String
    private let palette: Palette
    private let recorded: (String) -> Void
    private let encode: (NSEvent) -> String?
    private var recording = false {
        didSet { relabel() }
    }

    /// True while the next key press is being recorded.
    var isRecording: Bool { recording }

    /// `encode` turns a key press into the text `recorded` gets, or `nil` to ignore the key; the default spells a
    /// global hotkey.
    init(
        label: String, palette: Palette, encode: @escaping (NSEvent) -> String? = HotkeyField.hotkey,
        _ recorded: @escaping (String) -> Void
    ) {
        name = label
        self.palette = palette
        self.encode = encode
        self.recorded = recorded
        super.init(frame: .zero)
        bezelStyle = .rounded
        target = self
        action = #selector(start)
        relabel()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    /// A global hotkey's accelerator: Control, Option, Shift and Command, then a key of the hotkey table.
    static func hotkey(_ event: NSEvent) -> String? {
        let flags = event.modifierFlags
        return HotkeyRules.combo(
            keyCode: UInt32(event.keyCode), control: flags.contains(.control), option: flags.contains(.option),
            shift: flags.contains(.shift), command: flags.contains(.command))
    }

    /// An Ask key: the chord in the shortcut table's words, with or without a modifier.
    static func askKey(_ event: NSEvent) -> String? {
        let flags = event.modifierFlags
        return AskKeyRules.recorded(
            keyCode: event.keyCode, characters: event.charactersIgnoringModifiers, command: flags.contains(.command),
            control: flags.contains(.control), option: flags.contains(.option), shift: flags.contains(.shift))
    }

    override var acceptsFirstResponder: Bool { true }

    override func resignFirstResponder() -> Bool {
        recording = false
        return super.resignFirstResponder()
    }

    @objc private func start() {
        recording = true
        window?.makeFirstResponder(self)
    }

    override func keyDown(with event: NSEvent) {
        guard recording else {
            super.keyDown(with: event)
            return
        }
        if event.keyCode == 53 && event.modifierFlags.intersection([.command, .control, .option, .shift]).isEmpty {
            recording = false
            return
        }
        guard let combo = encode(event) else { return }
        recording = false
        recorded(combo)
    }

    /// While recording, chords such as Cmd+W and Ctrl+Tab are recorded instead of acting on the window.
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        guard recording, window?.firstResponder === self else { return super.performKeyEquivalent(with: event) }
        keyDown(with: event)
        return true
    }

    private func relabel() {
        let title = recording ? "Press keys\u{2026} (Esc cancels)" : "Change"
        attributedTitle = Draw.attributed(title, Fonts.prose(Tokens.Typography.body, .medium), palette.text)
        setAccessibilityLabel(recording ? title : "Change \(name)")
    }
}
