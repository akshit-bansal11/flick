import AppKit
import FlickCore

/// The 32 pt foot: brand, result count and the key hints (`.foot` in `launcher.css`).
final class FootBar: ThemedView {
    /// The line shown after the brand: the result count, or a notice.
    var status = "" {
        didSet { needsDisplay = true }
    }

    /// Key hints as (keys, label), drawn right to left.
    var hints: [(keys: String, label: String)] = [] {
        didSet { needsDisplay = true }
    }

    override func draw(_ dirtyRect: NSRect) {
        Draw.fill(palette.bg, bounds)
        Draw.rule(palette.line, in: bounds, atTop: true)
        let font = Fonts.ui(Tokens.Typography.caption)
        let midY = bounds.height / 2
        let brand = Draw.attributed(Brand.displayName, Fonts.ui(Tokens.Typography.caption, .semibold), palette.text)
        var x = Tokens.Space.sp8
        Draw.text(brand, x: x, midY: midY)
        x += Draw.width(brand) + Tokens.Space.sp8
        Draw.text(Draw.attributed(status, font, palette.muted), x: x, midY: midY)

        var right = bounds.width - Tokens.Space.sp8
        for hint in hints.reversed() {
            let keys = Draw.attributed(hint.keys, font, palette.text)
            let label = Draw.attributed(" " + hint.label, font, palette.muted)
            let act = Draw.runs([keys, label])
            Draw.text(act, right: right, midY: midY)
            right -= Draw.width(act) + Tokens.Space.sp8
        }
    }
}
