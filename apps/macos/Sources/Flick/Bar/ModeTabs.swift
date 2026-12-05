import AppKit
import FlickCore

/// The mode tab strip: `all` plus one tab per prefix (`.tabs` in `launcher.css`). Past six tabs the
/// unselected ones show their prefix only.
final class ModeTabs: ThemedView {
    var modes = Mode.allCases {
        didSet { needsDisplay = true }
    }

    /// The selected mode; `nil` selects `all`.
    var selected: Mode? {
        didSet { needsDisplay = true }
    }

    /// Height of the strip: the tab plus its bottom hairline.
    static let height = Tokens.Size.tab + Tokens.Size.hairline

    override func draw(_ dirtyRect: NSRect) {
        Draw.fill(palette.bg, bounds)
        Draw.rule(palette.line, in: bounds)
        let compact = Tokens.tabsCompact(count: modes.count)
        let pad = compact ? Tokens.Space.sp4 : Tokens.Space.sp5
        let font = Fonts.ui(Tokens.Typography.caption)
        let midY = Tokens.Size.tab / 2
        var x = Tokens.Space.sp5
        let tabs: [Mode?] = [nil] + modes.map { Optional($0) }
        for tab in tabs {
            let isSelected = tab == selected
            let color = isSelected ? palette.text : palette.muted
            var parts = [Draw.attributed(tab == nil ? "all" : "", font, color)]
            if let mode = tab {
                let prefixFont = Fonts.ui(Tokens.Typography.caption, .medium)
                let prefix = Draw.attributed(mode.prefix, prefixFont, palette.accentText)
                let name = compact && !isSelected ? "" : mode.label.lowercased()
                parts = [prefix, Draw.attributed(name, font, color)]
            }
            let label = Draw.runs(parts)
            let width = Draw.width(label) + 2 * pad
            if isSelected {
                Draw.fill(palette.panel, NSRect(x: x, y: 0, width: width, height: Tokens.Size.tab))
                let underline = Tokens.Size.tabUnderline
                Draw.fill(palette.accent, NSRect(x: x, y: bounds.height - underline, width: width, height: underline))
            }
            Draw.text(label, x: x + pad, midY: midY)
            x += width + Tokens.Space.sp1
        }
        let keys = Draw.attributed("cmd+1", font, palette.text)
        let rest = Draw.attributed("…9", font, palette.muted)
        Draw.text(Draw.runs([keys, rest]), right: bounds.width - Tokens.Space.sp5 - Tokens.Space.sp4, midY: midY)
    }
}
