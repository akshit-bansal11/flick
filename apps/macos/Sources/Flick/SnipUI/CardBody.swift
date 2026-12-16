import AppKit
import FlickCore

/// Lays a card out top to bottom (`CardBody.tsx`): a one-line toast (with a swatch for a colour), or the error dialog
/// with its title, Close, the error text and its fix. `y` ends as the card's height.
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
        let face = NSMutableAttributedString(attributedString: Draw.attributed(label, caption, palette.text))
        if let hint {
            face.append(Draw.attributed("  \(hint)", caption, palette.muted))
        }
        let size = NSSize(width: Draw.width(face) + 2 * Tokens.Space.sp6, height: Tokens.Size.group)
        let x = left ?? ((right ?? width - pad) - size.width)
        let rect = NSRect(origin: NSPoint(x: x, y: y), size: size)
        pieces.append(.button(face, rect, primary: primary, focused: ui.focus == buttons.count))
        buttons.append(SnipCardButton(rect: rect, target: target))
        return rect
    }

    /// A toast: one line, no buttons; a copied colour leads with its swatch (`#RRGGBB`).
    mutating func toast(_ line: String, swatch: String? = nil) {
        let text = Draw.attributed(line, body, palette.text)
        let lineHeight = Tokens.Typography.bodyLine
        var x = pad
        if let swatch {
            let box = NSRect(x: x, y: Tokens.Space.sp5, width: lineHeight, height: lineHeight)
            pieces.append(.fill(Palette.color(swatch), box, radius: Tokens.Radius.key))
            x += lineHeight + Tokens.Space.sp4
        }
        let size = NSSize(width: Draw.width(text), height: lineHeight)
        pieces.append(.text(text, NSRect(origin: NSPoint(x: x, y: Tokens.Space.sp5), size: size)))
        y = size.height + 2 * Tokens.Space.sp5
        widthOverride = x + size.width + pad
    }

    /// Adds wrapped text at `x`, `startY` inside `colWidth`, capped at `maxHeight`, and returns the bottom edge.
    private mutating func columnText(
        _ run: NSAttributedString, x: CGFloat, y startY: CGFloat, width colWidth: CGFloat, maxHeight: CGFloat
    ) -> CGFloat {
        let height = min(SnipCardBuilder.height(run, colWidth), maxHeight)
        pieces.append(.text(run, NSRect(x: x, y: startY, width: colWidth, height: height)))
        return startY + height
    }

    /// A column's heading label, returning the y below it.
    private mutating func columnHeading(_ title: String, x: CGFloat, y startY: CGFloat, width colWidth: CGFloat)
        -> CGFloat
    {
        let heading = Draw.attributed(title, Fonts.ui(Tokens.Typography.caption, .semibold), palette.muted)
        let height = SnipCardBuilder.height(heading, colWidth)
        pieces.append(.text(heading, NSRect(x: x, y: startY, width: colWidth, height: height)))
        return startY + height + Tokens.Space.sp3
    }

    /// Placeholder lines shown while an AI job runs, returning the bottom edge.
    private mutating func skeleton(label: String, x: CGFloat, y startY: CGFloat, width colWidth: CGFloat) -> CGFloat {
        var cursor = startY
        let status = Draw.attributed(label, caption, palette.muted)
        let statusHeight = SnipCardBuilder.height(status, colWidth)
        pieces.append(.text(status, NSRect(x: x, y: cursor, width: colWidth, height: statusHeight)))
        cursor += statusHeight + Tokens.Space.sp4
        let barHeight = (Tokens.Typography.bodyLine * 0.6).rounded()
        let barGap = Tokens.Space.sp3
        for index in 0..<Tokens.Snip.skeletonLines {
            let barWidth = index == Tokens.Snip.skeletonLines - 1 ? colWidth * 0.65 : colWidth
            let rect = NSRect(x: x, y: cursor, width: barWidth, height: barHeight)
            pieces.append(.fill(palette.surface, rect, radius: Tokens.Radius.key))
            cursor += barHeight + barGap
        }
        return cursor - barGap
    }

    /// Renders model output through `AnswerMarkdown` (inline bold, italic, code, safe http/https links).
    private func markdown(_ text: String) -> NSAttributedString {
        let out = NSMutableAttributedString()
        for run in AnswerMarkdown.runs(text) {
            var font =
                run.code
                ? Fonts.ui(Tokens.Typography.body)
                : Fonts.prose(Tokens.Typography.body, run.strong ? .semibold : .regular)
            if run.emphasis {
                font = NSFontManager.shared.convert(font, toHaveTrait: .italicFontMask)
            }
            var attributes: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: palette.text]
            if let link = run.link {
                attributes[.link] = link
                attributes[.foregroundColor] = palette.accentText
            }
            out.append(NSAttributedString(string: run.text, attributes: attributes))
        }
        return out
    }

    /// Draws the thumbnail scaled uniformly inside `colWidth` by `maxHeight`, returning the bottom edge.
    private mutating func thumbnail(
        _ image: NSImage, x: CGFloat, y startY: CGFloat, width colWidth: CGFloat, maxHeight: CGFloat
    ) -> CGFloat {
        let natural = image.size
        guard natural.width > 0, natural.height > 0 else { return startY }
        let ratio = min(colWidth / natural.width, maxHeight / natural.height, 1)
        let size = NSSize(width: (natural.width * ratio).rounded(), height: (natural.height * ratio).rounded())
        let rect = NSRect(origin: NSPoint(x: x, y: startY), size: size)
        let hairline = Tokens.Size.hairline
        pieces.append(.fill(palette.line, rect.insetBy(dx: -hairline, dy: -hairline), radius: Tokens.Radius.key))
        pieces.append(.image(image, rect))
        return rect.maxY
    }

    /// The card's header row: title on the left, Close (or Cancel while sending a recording) on the right.
    private mutating func header(_ state: SnipState) {
        y = pad
        let closeLabel = state.video != nil && state.phase == .working ? "Cancel" : "Close"
        button(closeLabel, .close, hint: "esc")
        let titleFont = Fonts.prose(Tokens.Typography.title, .semibold)
        let title = Draw.attributed(SnipCard.title(state), titleFont, palette.text)
        let rowMid = y + Tokens.Size.group / 2
        let titleWidth = min(Draw.width(title), inner - (buttons.first?.rect.width ?? 0) - gap)
        let titleLine = Tokens.Typography.titleLine
        let titleRect = NSRect(x: pad, y: rowMid - titleLine / 2, width: titleWidth, height: titleLine)
        pieces.append(.text(title, titleRect))
        y += Tokens.Size.group + gap
    }

    /// A dialog: header, body, footer.
    mutating func dialog(_ state: SnipState) {
        header(state)
        if let error = state.error {
            paragraph(error.message, body, palette.text)
            y += gap
        }
        footer()
        y += pad
    }

    /// Shows a saved recording's file name, size and length, and full path, returning the bottom edge.
    private mutating func videoFacts(
        _ file: RecordedFile, x: CGFloat, y startY: CGFloat, width colWidth: CGFloat, maxHeight: CGFloat
    ) -> CGFloat {
        var cursor = columnText(
            Draw.attributed(file.name, body, palette.text), x: x, y: startY, width: colWidth, maxHeight: maxHeight)
        cursor += Tokens.Space.sp3
        let facts = SnipAIRequest.videoFacts(file)
        let factsLimit = max(Tokens.Typography.captionLine, maxHeight - (cursor - startY))
        cursor = columnText(
            Draw.attributed(facts, caption, palette.muted), x: x, y: cursor, width: colWidth, maxHeight: factsLimit)
        cursor += Tokens.Space.sp3
        let pathLimit = max(Tokens.Typography.captionLine, maxHeight - (cursor - startY))
        return columnText(
            Draw.attributed(file.path, caption, palette.muted), x: x, y: cursor, width: colWidth, maxHeight: pathLimit)
    }

    /// An AI card: Original and Result side by side (stacked on narrow displays), skeleton while working, then
    /// markdown result, disclosure and Copy result.
    mutating func aiDialog(_ state: SnipState) {
        header(state)
        let stacked = width < Tokens.Snip.aiStackBelow
        let colGap = Tokens.Space.sp8
        let colWidth = stacked ? inner : (inner - colGap) / 2
        let maxColHeight = max(Tokens.Typography.bodyLine * 4, CGFloat(state.screen.h) * 0.5)
        let answer: SnipAiResult?
        if case .ai(let value) = state.result {
            answer = value
        } else {
            answer = nil
        }

        let top = y
        let leftX = pad
        var leftY = columnHeading("Original", x: leftX, y: top, width: colWidth)
        if let video = state.video {
            leftY = videoFacts(video, x: leftX, y: leftY, width: colWidth, maxHeight: maxColHeight)
        } else if let answer {
            if let image = ui.thumbnail {
                leftY = thumbnail(
                    image, x: leftX, y: leftY, width: colWidth, maxHeight: min(colWidth, Tokens.Snip.thumbMaxHeight))
            } else {
                leftY = columnText(
                    Draw.attributed(answer.original, body, palette.text), x: leftX, y: leftY, width: colWidth,
                    maxHeight: maxColHeight)
            }
        } else {
            leftY = skeleton(label: SnipCard.doing(state.fn), x: leftX, y: leftY, width: colWidth)
        }

        let rightX = stacked ? pad : pad + colWidth + colGap
        let rightTop = stacked ? leftY + gap : top
        var rightY = columnHeading("Result", x: rightX, y: rightTop, width: colWidth)
        if let answer {
            rightY = columnText(
                markdown(answer.result), x: rightX, y: rightY, width: colWidth, maxHeight: maxColHeight)
        } else {
            rightY = skeleton(
                label: SnipCard.waiting(model: state.aiModel, stage: state.videoStage), x: rightX, y: rightY,
                width: colWidth)
        }

        let bodyBottom = max(leftY, rightY)
        if !stacked {
            let dividerX = pad + colWidth + colGap / 2
            let rule = NSRect(x: dividerX, y: top, width: Tokens.Size.hairline, height: bodyBottom - top)
            pieces.append(.fill(palette.line, rule, radius: 0))
        }
        y = bodyBottom + gap
        if let answer {
            paragraph(answer.disclosure, caption, palette.muted)
            y += gap
            footer()
        } else {
            y -= gap
        }
        y += pad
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
            let action = actions[index]
            let isCopied = action == .copyResult && ui.copied
            let label = isCopied ? "Copied" : action.label
            let hint = primary && !isCopied ? "enter" : nil
            let rect = button(label, .action(index), primary: primary, hint: hint, left: left)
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
