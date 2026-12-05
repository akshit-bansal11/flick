import AppKit
import FlickCore

/// The 56 pt input row: accent prompt, typed text or placeholder, block caret and the right-hand note
/// (`.inputbar` in `launcher.css`).
final class InputBar: ThemedView {
    var mode: Mode? {
        didSet { needsDisplay = true }
    }

    var text = "" {
        didSet { needsDisplay = true }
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
        let typed = Draw.attributed(text, inputFont, palette.text)
        let caretWidth = Draw.width(Draw.attributed("0", inputFont, palette.text))
        let caretX = x + min(Draw.width(typed), max(room - caretWidth, 0))
        let caretHeight = Tokens.Typography.inputLine
        Draw.fill(palette.accent, NSRect(x: caretX, y: midY - caretHeight / 2, width: caretWidth, height: caretHeight))
        if text.isEmpty {
            let hint = mode?.placeholder ?? Mode.plainPlaceholder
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
}
