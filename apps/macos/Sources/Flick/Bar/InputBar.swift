import AppKit
import FlickCore

/// The 56 pt input row: accent prompt, typed text or placeholder, block caret and the right-hand note
/// (`.inputbar` in `launcher.css`). It is the bar's text input client: typed keys reach it through
/// `interpretKeyEvents`, so dead keys and input methods compose here (drawn underlined) and only committed text
/// goes to `onInsert`.
final class InputBar: ThemedView, NSTextInputClient {
    var mode: Mode? {
        didSet { needsDisplay = true }
    }

    var text = "" {
        didSet { needsDisplay = true }
    }

    /// The prefixes the plain bar offers, listed in its placeholder.
    var offered = Mode.allCases {
        didSet { needsDisplay = true }
    }

    /// Receives committed text: a typed character, a dead key's result or an input method's conversion.
    var onInsert: ((String) -> Void)?

    /// Text a dead key or an input method is composing; not part of the query yet.
    private var marked = ""
    /// The caret in view coordinates, where an input method puts its candidate window.
    private var caret = NSRect.zero

    override var acceptsFirstResponder: Bool { true }

    /// Drops a composition in progress, without committing it (the bar hid).
    func discardComposition() {
        guard !marked.isEmpty else { return }
        marked = ""
        inputContext?.discardMarkedText()
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        Draw.fill(palette.panel, bounds)
        Draw.rule(palette.line, in: bounds)
        let midY = (bounds.height - Tokens.Size.hairline) / 2
        let inputFont = Fonts.ui(Tokens.Typography.input)
        var x = Tokens.Space.sp8

        let promptFont = Fonts.ui(Tokens.Typography.input, .semibold)
        let prompt = Draw.attributed(mode?.prefix ?? "›", promptFont, palette.accentText)
        Draw.text(prompt, x: x, midY: midY)
        x += Draw.width(prompt) + Tokens.Space.sp5

        let note = noteText()
        let noteX = bounds.width - Tokens.Space.sp8 - Draw.width(note)
        Draw.text(note, x: noteX, midY: midY)

        let room = noteX - Tokens.Space.sp5 - x
        let underlined: [NSAttributedString.Key: Any] = [
            .font: inputFont, .foregroundColor: palette.text, .underlineStyle: NSUnderlineStyle.single.rawValue,
        ]
        let composing = NSAttributedString(string: marked, attributes: underlined)
        let typed = Draw.runs([Draw.attributed(text, inputFont, palette.text), composing])
        let caretWidth = Draw.width(Draw.attributed("0", inputFont, palette.text))
        let caretX = x + min(Draw.width(typed), max(room - caretWidth, 0))
        let caretHeight = Tokens.Typography.inputLine
        caret = NSRect(x: caretX, y: midY - caretHeight / 2, width: caretWidth, height: caretHeight)
        Draw.fill(palette.accent, caret)
        if text.isEmpty && marked.isEmpty {
            let hint = mode?.placeholder ?? Mode.plainPlaceholder(among: offered)
            Draw.text(Draw.attributed(hint, inputFont, palette.muted), x: x, midY: midY, maxWidth: room)
        } else {
            Draw.text(typed, x: x, midY: midY, maxWidth: room)
        }
    }

    /// `cmd+, settings` on the plain bar, `esc clear` once something is typed.
    private func noteText() -> NSAttributedString {
        let font = Fonts.ui(Tokens.Typography.caption)
        let plain = mode == nil
        let keys = Draw.attributed(plain ? "cmd+," : "backspace", font, palette.text)
        let label = Draw.attributed(plain ? " settings" : " clear", font, palette.muted)
        return Draw.runs([keys, label])
    }

    // MARK: NSTextInputClient. The document is `text` followed by `marked`, with the caret at its end.

    private static func plain(_ string: Any) -> String {
        (string as? NSAttributedString)?.string ?? string as? String ?? ""
    }

    func insertText(_ string: Any, replacementRange: NSRange) {
        marked = ""
        needsDisplay = true
        onInsert?(Self.plain(string))
    }

    /// Commands (`insertNewline:`, `moveLeft:`) are the reducer's, which saw the key first; nothing to do here.
    override func doCommand(by selector: Selector) {}

    func setMarkedText(_ string: Any, selectedRange: NSRange, replacementRange: NSRange) {
        marked = Self.plain(string)
        needsDisplay = true
    }

    /// Accepts the composition as it stands.
    func unmarkText() {
        let accepted = marked
        marked = ""
        needsDisplay = true
        if !accepted.isEmpty {
            onInsert?(accepted)
        }
    }

    func selectedRange() -> NSRange {
        NSRange(location: text.utf16.count + marked.utf16.count, length: 0)
    }

    func markedRange() -> NSRange {
        guard !marked.isEmpty else { return NSRange(location: NSNotFound, length: 0) }
        return NSRange(location: text.utf16.count, length: marked.utf16.count)
    }

    func hasMarkedText() -> Bool {
        !marked.isEmpty
    }

    func attributedSubstring(forProposedRange range: NSRange, actualRange: NSRangePointer?) -> NSAttributedString? {
        nil
    }

    func validAttributesForMarkedText() -> [NSAttributedString.Key] {
        []
    }

    func firstRect(forCharacterRange range: NSRange, actualRange: NSRangePointer?) -> NSRect {
        window?.convertToScreen(convert(caret, to: nil)) ?? .zero
    }

    func characterIndex(for point: NSPoint) -> Int {
        NSNotFound
    }
}
