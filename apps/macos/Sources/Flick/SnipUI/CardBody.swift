import AppKit
import FlickCore

/// Lays a card out top to bottom (`CardBody.tsx`): text measured at the card's width, buttons sized so "Copied" never
/// resizes them, the error text, the colour rows and the actions. `y` ends as the card's height.
struct SnipCardBuilder {
    let palette: Palette
    let ui: SnipCardUi
    let actions: [SnipCardAction]
    let width: CGFloat
    private(set) var y: CGFloat = 0
    private(set) var pieces: [SnipCardPiece] = []
    private(set) var buttons: [SnipCardButton] = []
    /// The toast's own width; a dialog uses `width`.
    private(set) var widthOverride: CGFloat?

    private let pad = Tokens.Space.sp8
    private let gap = Tokens.Space.sp6
    private var inner: CGFloat { width - 2 * pad }
    private var body: NSFont { Fonts.prose(Tokens.Typography.body) }
    private var caption: NSFont { Fonts.ui(Tokens.Typography.caption) }

    init(palette: Palette, ui: SnipCardUi, actions: [SnipCardAction], width: CGFloat) {
        self.palette = palette
        self.ui = ui
        self.actions = actions
        self.width = width
    }

    /// The face of a "Copied" button: a check and the word.
    private static let copiedFace = "\u{2713} Copied"

    /// Height of `text` wrapped at `width`.
    private static func height(_ text: NSAttributedString, _ width: CGFloat) -> CGFloat {
        let bounds = NSSize(width: width, height: .greatestFiniteMagnitude)
        return ceil(text.boundingRect(with: bounds, options: [.usesLineFragmentOrigin, .usesFontLeading]).height)
    }

    /// Adds wrapped text at the cursor and moves the cursor below it.
    private mutating func paragraph(_ text: String, _ font: NSFont, _ color: NSColor) {
        let run = Draw.attributed(text, font, color)
        let height = SnipCardBuilder.height(run, inner)
        pieces.append(.text(run, NSRect(x: pad, y: y, width: inner, height: height)))
        y += height
    }

    /// Adds a button whose right edge is at `right` (or left edge at `left`) on the row starting at the cursor.
    @discardableResult
    private mutating func button(
        _ label: String, _ target: SnipCardTarget, primary: Bool = false, hint: String? = nil, left: CGFloat? = nil,
        right: CGFloat? = nil
    ) -> NSRect {
        let copied = target != .close && ui.copied == actionLabel(target)
        let face = NSMutableAttributedString(
            attributedString: Draw.attributed(copied ? Self.copiedFace : label, caption, palette.text))
        if let hint, !copied {
            face.append(Draw.attributed("  \(hint)", caption, palette.muted))
        }
        let widest = max(Draw.width(face), Draw.width(Draw.attributed(Self.copiedFace, caption, palette.text)))
        let size = NSSize(width: widest + 2 * Tokens.Space.sp6, height: Tokens.Size.group)
        let x = left ?? ((right ?? width - pad) - size.width)
        let rect = NSRect(origin: NSPoint(x: x, y: y), size: size)
        pieces.append(.button(face, rect, primary: primary, focused: ui.focus == buttons.count))
        buttons.append(SnipCardButton(rect: rect, target: target))
        return rect
    }

    private func actionLabel(_ target: SnipCardTarget) -> String? {
        guard case .action(let index) = target, index < actions.count else { return nil }
        return actions[index].label
    }

    /// A toast: one line, no buttons.
    mutating func toast(_ line: String) {
        let text = Draw.attributed(line, body, palette.text)
        let size = NSSize(width: Draw.width(text), height: Tokens.Typography.bodyLine)
        pieces.append(.text(text, NSRect(origin: NSPoint(x: pad, y: Tokens.Space.sp5), size: size)))
        y = size.height + 2 * Tokens.Space.sp5
        widthOverride = size.width + 2 * pad
    }

    /// A dialog: header, body, footer.
    mutating func dialog(_ state: SnipState) {
        y = pad
        button("Close", .close, hint: "esc")
        let titleFont = Fonts.prose(Tokens.Typography.title, .semibold)
        let title = Draw.attributed(SnipCard.title(state), titleFont, palette.text)
        let rowMid = y + Tokens.Size.group / 2
        let titleWidth = min(Draw.width(title), inner - (buttons.first?.rect.width ?? 0) - gap)
        let titleLine = Tokens.Typography.titleLine
        let titleRect = NSRect(x: pad, y: rowMid - titleLine / 2, width: titleWidth, height: titleLine)
        pieces.append(.text(title, titleRect))
        y += Tokens.Size.group + gap
        if let error = state.error {
            paragraph(error.message, body, palette.text)
            y += gap
        }
        if case .colour(let colour) = state.result {
            colourRows(colour)
        }
        if !ui.note.isEmpty {
            paragraph(ui.note, caption, palette.muted)
            y += gap
        }
        footer()
        y += pad
    }

    /// The picked colour in the three notations designers paste.
    private mutating func colourRows(_ colour: SnipColourPick) {
        let swatch = Tokens.Space.sp12
        let box = NSRect(x: pad, y: y, width: swatch, height: swatch)
        pieces.append(.fill(Palette.color(colour.hex), box, radius: Tokens.Radius.control))
        var rowY = y
        for (name, value) in [("Hex", colour.hex), ("RGB", colour.rgbText), ("OKLCH", colour.oklchText)] {
            let left = pad + swatch + gap
            let label = Draw.attributed(name, caption, palette.muted)
            let text = Draw.attributed(value, caption, palette.text)
            let line = Tokens.Typography.captionLine
            pieces.append(.text(label, NSRect(x: left, y: rowY, width: Tokens.Size.factsColumn, height: line)))
            let valueRect = NSRect(x: left + Tokens.Size.factsColumn, y: rowY, width: inner - left, height: line)
            pieces.append(.text(text, valueRect))
            rowY += line
        }
        y = max(y + swatch, rowY) + gap
    }

    /// The footer actions; the first is Enter's.
    private mutating func footer() {
        guard !actions.isEmpty else {
            y -= gap
            return
        }
        var left = pad
        for index in 0..<actions.count {
            let primary = index == 0
            let hint = primary ? "enter" : nil
            let rect = button(actions[index].label, .action(index), primary: primary, hint: hint, left: left)
            left = rect.maxX + Tokens.Space.sp4
        }
        y += Tokens.Size.group
    }

    /// Draws a button face: a rounded box, accent-edged when it is Enter's, highlighted when Tab focused it.
    static func drawButton(
        _ label: NSAttributedString, _ rect: NSRect, primary: Bool, focused: Bool, palette: Palette
    ) {
        let path = NSBezierPath(roundedRect: rect, xRadius: Tokens.Radius.control, yRadius: Tokens.Radius.control)
        (focused ? palette.sel : palette.surface).setFill()
        path.fill()
        (primary ? palette.accent : palette.line).setStroke()
        path.lineWidth = Tokens.Size.hairline
        path.stroke()
        let inset = Tokens.Space.sp6
        Draw.text(label, x: rect.minX + inset, midY: rect.midY, maxWidth: rect.width - 2 * inset)
    }
}
