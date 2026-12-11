import AppKit
import FlickCore

/// Colour mode's loupe (`Loupe.tsx`): a 9 by 9 magnified grid of the pixels around the pointer, read from the frozen
/// capture, with the middle pixel outlined and its hex below.
enum SnipLoupe {
    /// Draws `cells` (81 `#RRGGBB` strings, row by row; empty off the image) in a box at `origin`.
    static func draw(_ cells: [String], at origin: NSPoint, palette: Palette) {
        let box = NSRect(origin: origin, size: NSSize(width: Tokens.Snip.loupeWidth, height: Tokens.Snip.loupeHeight))
        let path = NSBezierPath(roundedRect: box, xRadius: Tokens.Radius.card, yRadius: Tokens.Radius.card)
        palette.panel.setFill()
        path.fill()
        palette.line.setStroke()
        path.lineWidth = Tokens.Size.hairline
        path.stroke()
        let count = Tokens.Snip.loupeCells
        let cell = Tokens.Snip.loupeCell
        let pad = Tokens.Space.sp3
        for (index, hex) in cells.enumerated() where !hex.isEmpty && index < count * count {
            let rect = NSRect(
                x: box.minX + pad + CGFloat(index % count) * cell, y: box.minY + pad + CGFloat(index / count) * cell,
                width: cell, height: cell)
            Draw.fill(Palette.color(hex), rect)
        }
        let middle = count / 2
        let mid = NSRect(
            x: box.minX + pad + CGFloat(middle) * cell, y: box.minY + pad + CGFloat(middle) * cell, width: cell,
            height: cell)
        palette.text.setStroke()
        let outline = NSBezierPath(rect: mid.insetBy(dx: Tokens.Snip.midOutline / 2, dy: Tokens.Snip.midOutline / 2))
        outline.lineWidth = Tokens.Snip.midOutline
        outline.stroke()
        let hex = cells.count > middle * count + middle ? cells[middle * count + middle] : ""
        let text = Draw.attributed(hex, Fonts.ui(Tokens.Typography.caption), palette.text)
        let lineTop = box.minY + pad + CGFloat(count) * cell + pad
        Draw.text(text, x: box.minX + pad, midY: lineTop + Tokens.Typography.captionLine / 2)
    }
}
