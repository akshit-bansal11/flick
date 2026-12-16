import AppKit
import FlickCore

/// Card state that is only the view's: the button Tab focused, whether the pointer is on the card (a toast then
/// stays), whether Copy result just copied, and the decoded AI thumbnail.
struct SnipCardUi {
    var focus: Int?
    var hovered = false
    var copied = false
    var thumbnail: NSImage?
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
    /// A filled, rounded box: a colour swatch, skeleton line or column divider.
    case fill(NSColor, NSRect, radius: CGFloat)
    /// An image drawn aspect-fit inside the box (the AI thumbnail).
    case image(NSImage, NSRect)
    /// A button face.
    case button(NSAttributedString, NSRect, primary: Bool, focused: Bool)
}

/// The card the selection grows into (`ResultCard.tsx`), laid out once per state so drawing and hit testing agree: a
/// toast for a finished snip, else the error dialog with a title, Close, the body and the actions.
struct SnipCardLayout {
    let size: NSSize
    /// The buttons in Tab order, relative to the card.
    let buttons: [SnipCardButton]
    private let pieces: [SnipCardPiece]

    init(state: SnipState, ui: SnipCardUi, actions: [SnipCardAction], palette: Palette) {
        let isAi = SnipCard.isAi(state)
        let width = min(isAi ? Tokens.Snip.aiCardWidth : Tokens.Snip.cardWidth, CGFloat(state.screen.w))
        var card = SnipCardBuilder(palette: palette, ui: ui, actions: actions, width: width)
        if let toast = SnipCard.toast(state) {
            var swatch: String?
            if case .colour(let colour, _) = state.result {
                swatch = colour.hex
            }
            card.toast(toast, swatch: swatch)
        } else if isAi {
            card.aiDialog(state)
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
                text.draw(with: box, options: [.usesLineFragmentOrigin, .usesFontLeading, .truncatesLastVisibleLine])
            case .fill(let color, let rect, let radius):
                Draw.fill(color, rect.offsetBy(dx: origin.x, dy: origin.y), radius: radius)
            case .image(let image, let rect):
                let box = rect.offsetBy(dx: origin.x, dy: origin.y)
                image.draw(in: box, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
            case .button(let label, let rect, let primary, let focused):
                SnipCardBuilder.drawButton(
                    label, rect.offsetBy(dx: origin.x, dy: origin.y), primary: primary, focused: focused,
                    palette: palette)
            }
        }
    }
}
