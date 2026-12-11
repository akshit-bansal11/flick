import AppKit
import FlickCore

/// Lays a card out top to bottom (`CardBody.tsx`): text measured at the card's width, buttons sized so "Copied" never
/// resizes them, sections for a translation, the colour rows, the AI disclosure. `y` ends as the card's height.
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
        var translated: SnipTranslated?
        if case .translate(let t) = state.result {
            translated = t
        }
        if let target = translated?.target, !target.isEmpty {
            pill("Into \(target)", x: titleRect.maxX + Tokens.Space.sp4, midY: rowMid)
        }
        y += Tokens.Size.group + gap
        if state.phase == .working {
            paragraph(SnipCard.translating, caption, palette.muted)
            skeleton()
        }
        if let error = state.error {
            paragraph(error.message, body, palette.text)
            y += gap
        }
        if let translated {
            translation(translated)
        }
        if case .colour(let colour) = state.result {
            colourRows(colour)
        }
        if !ui.note.isEmpty {
            paragraph(ui.note, caption, palette.muted)
            y += gap
        }
        footer(translated)
        y += pad
    }

    private mutating func pill(_ text: String, x: CGFloat, midY: CGFloat) {
        let run = Draw.attributed(text, caption, palette.muted)
        let rect = NSRect(
            x: x, y: midY - Tokens.Typography.captionLine / 2, width: Draw.width(run) + 2 * Tokens.Space.sp4,
            height: Tokens.Typography.captionLine)
        pieces.append(.fill(palette.surface, rect, radius: rect.height / 2))
        pieces.append(.text(run, rect.insetBy(dx: Tokens.Space.sp4, dy: 0)))
    }

    /// Placeholder lines at the real line height, so the card does not jump when the text arrives.
    private mutating func skeleton() {
        y += Tokens.Space.sp3
        for index in 0..<Tokens.Snip.skeletonLines {
            let share: CGFloat = index == Tokens.Snip.skeletonLines - 1 ? 0.6 : 1
            let line = NSRect(x: pad, y: y, width: inner * share, height: Tokens.Space.sp4)
            pieces.append(.fill(palette.surface, line, radius: Tokens.Radius.key))
            y += Tokens.Space.sp4 + Tokens.Space.sp3
        }
        y += gap
    }

    /// What was read, then the natural and literal renderings, each with its own Copy.
    private mutating func translation(_ t: SnipTranslated) {
        paragraph(SnipCard.originalTitle(t), caption, palette.muted)
        y += Tokens.Space.sp2
        if t.source.isEmpty {
            paragraph(SnipCard.readFromImage, caption, palette.muted)
        } else {
            paragraph(t.source, caption, palette.text)
        }
        y += gap
        for (index, title, text) in [(0, "Natural", t.conversational), (1, "Literal", t.strict)] {
            let label = Draw.attributed(title, caption, palette.muted)
            let rowMid = y + Tokens.Size.group / 2
            let line = Tokens.Typography.captionLine
            pieces.append(.text(label, NSRect(x: pad, y: rowMid - line / 2, width: inner / 2, height: line)))
            if index < actions.count {
                button("Copy", .action(index), primary: index == 0, hint: index == 0 ? "enter" : nil)
            }
            y += Tokens.Size.group + Tokens.Space.sp2
            paragraph(text, body, palette.text)
            y += gap
        }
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

    /// The disclosure and text-only notice of a translation, then the footer actions: a translation keeps its two
    /// copies in the sections; elsewhere the first action is Enter's.
    private mutating func footer(_ translated: SnipTranslated?) {
        if let translated {
            paragraph(SnipCard.disclosure(translated), caption, palette.muted)
            if translated.textOnly {
                paragraph(SnipCard.sentAsText, caption, palette.muted)
            }
            y += gap
        }
        let first = translated == nil ? 0 : 2
        guard first < actions.count else {
            y -= gap
            return
        }
        var left = pad
        for index in first..<actions.count {
            let primary = translated == nil && index == 0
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
