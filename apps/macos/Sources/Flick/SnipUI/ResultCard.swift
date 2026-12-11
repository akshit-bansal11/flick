import AppKit
import FlickCore

/// Card state that is only the view's: the button Tab focused, whether the pointer is on the card (a toast then
/// stays), the button showing "Copied", and the note line (an outcome such as "Saved to ...").
struct SnipCardUi {
    var focus: Int?
    var hovered = false
    var copied: String?
    var note = ""
}

/// What a card button does: Close, or the card action at an index of `SnipCard.actions`.
enum SnipCardTarget: Equatable {
    case close
    case action(Int)
}

/// One card button and where it is.
struct SnipCardButton {
    var rect: NSRect
    let target: SnipCardTarget
}

/// One drawn piece of a card, relative to the card's top-left.
enum SnipCardPiece {
    /// Wrapped text in a box.
    case text(NSAttributedString, NSRect)
    /// A filled, rounded box: a skeleton line, a pill, a colour swatch.
    case fill(NSColor, NSRect, radius: CGFloat)
    /// A button face.
    case button(NSAttributedString, NSRect, primary: Bool, focused: Bool)
}

/// The card the selection grows into (`ResultCard.tsx`), laid out once per state so drawing and hit testing agree: a
/// toast for Copy text and Copy image, else a dialog with a title, Close, the body and the actions.
struct SnipCardLayout {
    let size: NSSize
    /// The buttons in Tab order, relative to the card.
    let buttons: [SnipCardButton]
    private let pieces: [SnipCardPiece]

    init(state: SnipState, ui: SnipCardUi, actions: [SnipCardAction], palette: Palette) {
        var card = SnipCardBuilder(
            palette: palette, ui: ui, actions: actions,
            width: min(Tokens.Snip.cardWidth, CGFloat(state.screen.w)))
        if let toast = SnipCard.toast(state) {
            card.toast(toast)
        } else {
            card.dialog(state)
        }
        size = NSSize(width: card.widthOverride ?? card.width, height: card.y)
        buttons = card.buttons
        pieces = card.pieces
    }

    /// Draws the card with its top-left at `origin`.
    func draw(at origin: NSPoint, palette: Palette) {
        let frame = NSRect(origin: origin, size: size)
        let path = NSBezierPath(roundedRect: frame, xRadius: Tokens.Radius.card, yRadius: Tokens.Radius.card)
        palette.panel.setFill()
        path.fill()
        palette.line.setStroke()
        path.lineWidth = Tokens.Size.hairline
        path.stroke()
        for piece in pieces {
            switch piece {
            case .text(let text, let rect):
                let box = rect.offsetBy(dx: origin.x, dy: origin.y)
                text.draw(with: box, options: [.usesLineFragmentOrigin, .usesFontLeading])
            case .fill(let color, let rect, let radius):
                Draw.fill(color, rect.offsetBy(dx: origin.x, dy: origin.y), radius: radius)
            case .button(let label, let rect, let primary, let focused):
                SnipCardBuilder.drawButton(
                    label, rect.offsetBy(dx: origin.x, dy: origin.y), primary: primary, focused: focused,
                    palette: palette)
            }
        }
    }
}
