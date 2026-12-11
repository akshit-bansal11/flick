import AppKit
import FlickCore

/// The colours of one resolved theme, as `NSColor`s. Views paint with these and never with literals.
struct Palette {
    let bg: NSColor
    let panel: NSColor
    let surface: NSColor
    let line: NSColor
    let text: NSColor
    let muted: NSColor
    let accent: NSColor
    let accentText: NSColor
    let sel: NSColor
    let onAccent: NSColor
    let err: NSColor

    init(_ roles: Roles) {
        bg = Palette.color(roles.bg)
        panel = Palette.color(roles.panel)
        surface = Palette.color(roles.surface)
        line = Palette.color(roles.line)
        text = Palette.color(roles.text)
        muted = Palette.color(roles.muted)
        accent = Palette.color(roles.accent)
        accentText = Palette.color(roles.accentText)
        sel = Palette.color(roles.sel)
        onAccent = Palette.color(roles.onAccent)
        err = Palette.color(roles.err)
    }

    /// The colour of `#rrggbb` text, black when it does not parse.
    static func color(_ hex: String) -> NSColor {
        let c = Colour.parseHex(hex) ?? RGB.black
        return NSColor(srgbRed: CGFloat(c.r) / 255, green: CGFloat(c.g) / 255, blue: CGFloat(c.b) / 255, alpha: 1)
    }
}

/// A flipped (top-left origin, like CSS) view that repaints when its palette changes.
class ThemedView: NSView {
    var palette: Palette {
        didSet { needsDisplay = true }
    }

    init(palette: Palette) {
        self.palette = palette
        super.init(frame: .zero)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    override var isFlipped: Bool { true }
}

/// Small drawing helpers shared by the bar's views.
enum Draw {
    static func attributed(_ text: String, _ font: NSFont, _ color: NSColor) -> NSAttributedString {
        NSAttributedString(string: text, attributes: [.font: font, .foregroundColor: color])
    }

    /// Concatenates runs into one string.
    static func runs(_ parts: [NSAttributedString]) -> NSAttributedString {
        let out = NSMutableAttributedString()
        for part in parts {
            out.append(part)
        }
        return out
    }

    static func width(_ text: NSAttributedString) -> CGFloat {
        ceil(text.size().width)
    }

    /// Draws `text` at `x`, centred on `midY`. Truncates with an ellipsis past `maxWidth`.
    static func text(
        _ text: NSAttributedString, x: CGFloat, midY: CGFloat, maxWidth: CGFloat = .greatestFiniteMagnitude
    ) {
        let size = text.size()
        let width = min(ceil(size.width), maxWidth)
        let rect = NSRect(x: x, y: midY - size.height / 2, width: width, height: ceil(size.height))
        text.draw(with: rect, options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine])
    }

    /// Draws `text` so its right edge is at `right`.
    static func text(_ text: NSAttributedString, right: CGFloat, midY: CGFloat) {
        Draw.text(text, x: right - width(text), midY: midY)
    }

    static func fill(_ color: NSColor, _ rect: NSRect, radius: CGFloat = 0) {
        color.setFill()
        if radius > 0 {
            NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius).fill()
        } else {
            rect.fill()
        }
    }

    /// A one-point horizontal line along the bottom (`atTop` false) or top of `bounds`.
    static func rule(_ color: NSColor, in bounds: NSRect, atTop: Bool = false) {
        let h = Tokens.Size.hairline
        fill(color, NSRect(x: 0, y: atTop ? 0 : bounds.height - h, width: bounds.width, height: h))
    }
}
