import AppKit
import FlickCore

/// The overlay's one view (`SnipApp.tsx` and `Selection.tsx`): the tint around the selection, the selection frame
/// with its size, the hint, the loupe and the card, all drawn from a `SnipState`. It draws over the live desktop and
/// never shows the captured pixels, only the loupe's 81 cells.
final class SnipCanvas: ThemedView {
    /// Every mouse press, drag, release and move, in points from the top-left.
    var onMouse: ((NSEvent.EventType, SnipPoint) -> Void)?
    /// The card's buttons in view coordinates, in Tab order.
    private(set) var buttons: [SnipCardButton] = []
    /// Where the card is; empty when none shows.
    private(set) var cardFrame = NSRect.zero
    private var state = SnipState()
    private var loupe: [String] = []
    private var layout: SnipCardLayout?

    /// Draws `state`, with the card's UI state, its actions and the loupe's cells.
    func render(_ state: SnipState, card: SnipCardUi, actions: [SnipCardAction], loupe: [String]) {
        self.state = state
        self.loupe = loupe
        layout = state.showsCard ? SnipCardLayout(state: state, ui: card, actions: actions, palette: palette) : nil
        if let layout {
            let selection = state.rect ?? SnipGeometry.centred(state.screen)
            let size = SnipSize(w: Double(layout.size.width), h: Double(layout.size.height))
            let at = SnipGeometry.cardPosition(selection, size, state.screen)
            cardFrame = NSRect(origin: NSPoint(x: at.x, y: at.y), size: layout.size)
            buttons = layout.buttons.map { button in
                SnipCardButton(rect: button.rect.offsetBy(dx: at.x, dy: at.y), target: button.target)
            }
        } else {
            cardFrame = .zero
            buttons = []
        }
        needsDisplay = true
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        for area in trackingAreas {
            removeTrackingArea(area)
        }
        let options: NSTrackingArea.Options = [.mouseMoved, .activeAlways, .inVisibleRect]
        addTrackingArea(NSTrackingArea(rect: .zero, options: options, owner: self, userInfo: nil))
    }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func mouseDown(with event: NSEvent) { send(event) }
    override func mouseDragged(with event: NSEvent) { send(event) }
    override func mouseUp(with event: NSEvent) { send(event) }
    override func mouseMoved(with event: NSEvent) { send(event) }

    private func send(_ event: NSEvent) {
        let point = convert(event.locationInWindow, from: nil)
        onMouse?(event.type, SnipPoint(x: Double(point.x), y: Double(point.y)))
    }

    override func draw(_ dirtyRect: NSRect) {
        guard state.phase != .waiting else { return }
        drawTint()
        if let rect = shown, !state.showsCard {
            drawFrame(NSRect(x: rect.x, y: rect.y, width: rect.w, height: rect.h))
        }
        if state.picking {
            drawHint(SnipCard.hint(state.fn, state.area))
        }
        if state.picking && state.fn == .colour, let point = state.point {
            let at = SnipGeometry.loupePosition(point, state.screen)
            SnipLoupe.draw(loupe, at: NSPoint(x: at.x, y: at.y), palette: palette)
        }
        layout?.draw(at: cardFrame.origin, palette: palette)
    }

    /// The selection, or in the window area the window under the pointer.
    private var shown: SnipRect? {
        if let rect = state.rect {
            return rect
        }
        guard state.picking, state.area == .window, let index = state.hover, index < state.windows.count else {
            return nil
        }
        return state.windows[index]
    }

    /// The screen tinted around the selection: four rectangles, so the selection itself stays clear.
    private func drawTint() {
        let alpha = state.showsCard ? Tokens.Snip.scrimCard : Tokens.Snip.scrim
        let tint = palette.bg.withAlphaComponent(alpha)
        guard let rect = shown else {
            Draw.fill(tint, bounds)
            return
        }
        let (x, y, w, h) = (rect.x, rect.y, rect.w, rect.h)
        for part in [
            NSRect(x: 0, y: 0, width: bounds.width, height: y), NSRect(x: 0, y: y, width: x, height: h),
            NSRect(x: x + w, y: y, width: bounds.width - x - w, height: h),
            NSRect(x: 0, y: y + h, width: bounds.width, height: bounds.height - y - h),
        ] {
            Draw.fill(tint, part)
        }
    }

    /// The selection: an accent outline, eight handles for the eye, and its size.
    private func drawFrame(_ rect: NSRect) {
        palette.accent.setStroke()
        let outline = NSBezierPath(rect: rect)
        outline.lineWidth = Tokens.Snip.outline
        outline.stroke()
        let side = Tokens.Space.sp4
        for x in [rect.minX, rect.midX, rect.maxX] {
            for y in [rect.minY, rect.midY, rect.maxY] where !(x == rect.midX && y == rect.midY) {
                let handle = NSRect(x: x - side / 2, y: y - side / 2, width: side, height: side)
                Draw.fill(palette.bg, handle.insetBy(dx: -Tokens.Size.hairline, dy: -Tokens.Size.hairline))
                Draw.fill(palette.accent, handle)
            }
        }
        let dimensions = "\(Int(rect.width.rounded())) \u{00D7} \(Int(rect.height.rounded()))"
        let label = Draw.attributed(dimensions, Fonts.ui(Tokens.Typography.caption), palette.text)
        let size = NSSize(width: Draw.width(label) + 2 * Tokens.Space.sp3, height: Tokens.Typography.captionLine)
        let inside = rect.minY < Tokens.Snip.labelRoom
        let y = inside ? rect.minY + Tokens.Space.sp2 : rect.minY - Tokens.Space.sp3 - size.height
        let x = inside ? rect.minX + Tokens.Space.sp2 : rect.minX
        let box = NSRect(origin: NSPoint(x: x, y: y), size: size)
        Draw.fill(palette.panel, box, radius: Tokens.Radius.key)
        Draw.text(label, x: box.minX + Tokens.Space.sp3, midY: box.midY)
    }

    /// The keys line at the top, in a pill.
    private func drawHint(_ hint: String) {
        let text = Draw.attributed(hint, Fonts.ui(Tokens.Typography.caption), palette.muted)
        let width = min(Draw.width(text) + 2 * Tokens.Space.sp8, bounds.width - Tokens.Space.sp11)
        let height = Tokens.Typography.captionLine + 2 * Tokens.Space.sp3
        let pill = NSRect(x: (bounds.width - width) / 2, y: Tokens.Space.sp8, width: width, height: height)
        let path = NSBezierPath(roundedRect: pill, xRadius: height / 2, yRadius: height / 2)
        palette.panel.setFill()
        path.fill()
        palette.line.setStroke()
        path.lineWidth = Tokens.Size.hairline
        path.stroke()
        Draw.text(text, x: pill.minX + Tokens.Space.sp8, midY: pill.midY, maxWidth: width - 2 * Tokens.Space.sp8)
    }
}
