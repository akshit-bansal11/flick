import AppKit
import FlickCore

/// One 34 pt result row (`.row` in `launcher.css`): selection tint, accent mark, title with the match
/// highlighted, kind at the right.
struct ResultRow {
    let title: String
    let meta: String
    let query: String
    let selected: Bool

    /// Draws the row into `rect` (the list's width, minus nothing: the row insets itself).
    func draw(in rect: NSRect, palette: Palette) {
        let row = rect.insetBy(dx: Tokens.Space.sp3, dy: 0)
        if selected { Draw.fill(palette.sel, row, radius: Tokens.Radius.control) }
        let midY = row.midY
        let body = Tokens.Typography.body
        var x = row.minX + Tokens.Space.sp4
        if selected {
            Draw.text(Draw.attributed("›", Fonts.ui(body), palette.accentText), x: x, midY: midY)
        }
        x += Tokens.Space.sp6 + Tokens.Space.sp4

        let metaText = Draw.attributed(meta, Fonts.ui(Tokens.Typography.caption), palette.muted)
        let metaX = row.maxX - Tokens.Space.sp6 - Draw.width(metaText)
        Draw.text(metaText, x: metaX, midY: midY)
        Draw.text(titleText(palette: palette), x: x, midY: midY, maxWidth: metaX - Tokens.Space.sp4 - x)
    }

    private func titleText(palette: Palette) -> NSAttributedString {
        let font = Fonts.ui(Tokens.Typography.body, .medium)
        let text = NSMutableAttributedString(
            string: title, attributes: [.font: font, .foregroundColor: palette.text])
        if let hit = Highlight.range(of: query, in: title) {
            text.addAttributes(
                [.font: Fonts.ui(Tokens.Typography.body, .semibold), .foregroundColor: palette.accentText],
                range: NSRange(hit, in: title))
        }
        return text
    }
}

/// The body of the bar: the result list on the left and the detail pane of the selected row on the right
/// (`.split`, `.left`, `.right`, `.group` in `launcher.css`).
final class ResultsView: ThemedView {
    var query = "" {
        didSet { needsDisplay = true }
    }

    var selected = 0 {
        didSet { needsDisplay = true }
    }

    /// Height the sample list needs: list padding, group headers and rows.
    static var contentHeight: CGFloat {
        2 * Tokens.Space.sp3 + CGFloat(SampleData.groups.count) * Tokens.Size.group
            + CGFloat(SampleData.rows.count) * Tokens.Size.row
    }

    override func draw(_ dirtyRect: NSRect) {
        Draw.fill(palette.panel, bounds)
        let left = Tokens.Size.leftWidth
        let hairline = Tokens.Size.hairline
        Draw.fill(palette.line, NSRect(x: left - hairline, y: 0, width: hairline, height: bounds.height))

        var y = Tokens.Space.sp3
        var index = 0
        for group in SampleData.groups {
            let name = Draw.attributed(group.name, Fonts.ui(Tokens.Typography.caption, .medium), palette.muted)
            let top = y + Tokens.Space.sp4
            let labelHeight = Tokens.Size.group - Tokens.Space.sp4 - Tokens.Space.sp1
            Draw.text(name, x: Tokens.Space.sp8, midY: top + labelHeight / 2)
            y += Tokens.Size.group
            for row in group.rows {
                let item = ResultRow(title: row.title, meta: row.kind, query: query, selected: index == selected)
                let rowRect = NSRect(x: 0, y: y, width: left - hairline, height: Tokens.Size.row)
                item.draw(in: rowRect, palette: palette)
                y += Tokens.Size.row
                index += 1
            }
        }
        drawDetail(of: SampleData.rows[min(selected, SampleData.rows.count - 1)])
    }

    /// The right-hand pane: title, kind, two facts and the actions (`.right`, `.detail-*`, `.facts`).
    private func drawDetail(of row: SampleData.Row) {
        let x = Tokens.Size.leftWidth + Tokens.Space.sp10
        let caption = Fonts.ui(Tokens.Typography.caption)
        var y = Tokens.Space.sp9
        let title = Draw.attributed(row.title, Fonts.ui(Tokens.Typography.body, .semibold), palette.text)
        Draw.text(title, x: x, midY: y + Tokens.Typography.bodyLine / 2, maxWidth: bounds.width - x - Tokens.Space.sp10)
        let tagX = x + Draw.width(title) + Tokens.Space.sp5
        Draw.text(Draw.attributed(row.kind, caption, palette.muted), x: tagX, midY: y + Tokens.Typography.bodyLine / 2)
        y += Tokens.Typography.bodyLine + Tokens.Space.sp7

        let facts = [("kind", row.kind), ("name", row.title)]
        for (name, value) in facts {
            let midY = y + Tokens.Typography.captionLine / 2
            Draw.text(Draw.attributed(name, caption, palette.muted), x: x, midY: midY)
            Draw.text(Draw.attributed(value, caption, palette.text), x: x + Tokens.Size.factsColumn, midY: midY)
            y += Tokens.Typography.captionLine + Tokens.Space.sp3
        }

        y += Tokens.Space.sp9 - Tokens.Space.sp3
        let dash = NSBezierPath()
        dash.move(to: NSPoint(x: x, y: y + 0.5))
        dash.line(to: NSPoint(x: bounds.width - Tokens.Space.sp10, y: y + 0.5))
        dash.setLineDash([Tokens.Size.dash, Tokens.Size.dash], count: 2, phase: 0)
        dash.lineWidth = Tokens.Size.hairline
        palette.line.setStroke()
        dash.stroke()
        y += Tokens.Space.sp5

        let actions = [("Open", "enter"), ("Reveal in Finder", "cmd+enter")]
        for (index, action) in actions.enumerated() {
            let bleed = Tokens.Space.sp4
            let rowRect = NSRect(
                x: x - bleed, y: y, width: bounds.width - x - Tokens.Space.sp10 + 2 * bleed,
                height: Tokens.Size.detailAction)
            if index == 0 { Draw.fill(palette.surface, rowRect) }
            Draw.text(Draw.attributed(action.0, caption, palette.text), x: x, midY: rowRect.midY)
            let keys = Draw.attributed(action.1, caption, palette.muted)
            Draw.text(keys, right: rowRect.maxX - bleed, midY: rowRect.midY)
            y += rowRect.height
        }
    }
}
