import Foundation

/// A point in overlay points (logical pixels), from the captured display's top-left.
public struct SnipPoint: Equatable, Sendable {
    /// Left offset.
    public var x: Double
    /// Top offset.
    public var y: Double

    /// A point at `x`, `y`.
    public init(x: Double, y: Double) {
        self.x = x
        self.y = y
    }
}

/// A size in overlay points.
public struct SnipSize: Equatable, Sendable {
    /// Width.
    public var w: Double
    /// Height.
    public var h: Double

    /// A size of `w` by `h`.
    public init(w: Double, h: Double) {
        self.w = w
        self.h = h
    }
}

/// A rectangle in overlay points.
public struct SnipRect: Equatable, Sendable {
    /// Left edge.
    public var x: Double
    /// Top edge.
    public var y: Double
    /// Width; negative when dragged backwards.
    public var w: Double
    /// Height; negative when dragged backwards.
    public var h: Double

    /// A rectangle with these edges.
    public init(x: Double, y: Double, w: Double, h: Double) {
        self.x = x
        self.y = y
        self.w = w
        self.h = h
    }
}

/// A rectangle in physical image pixels.
public struct SnipPixelRect: Equatable, Sendable {
    /// Left edge.
    public var x: Int
    /// Top edge.
    public var y: Int
    /// Width.
    public var w: Int
    /// Height.
    public var h: Int

    /// A rectangle with these edges.
    public init(x: Int, y: Int, w: Int, h: Int) {
        self.x = x
        self.y = y
        self.w = w
        self.h = h
    }
}

/// Selection geometry with no UI types (`crates/snip/src/geometry.rs` and `apps/desktop/src/snip/geometry.ts`). The
/// overlay works in points; the capture is in pixels, `scale` pixels per point (2 on a Retina display).
public enum SnipGeometry {
    /// Smallest selection side that counts as a selection, in points and in pixels.
    public static let minSide = 4.0
    /// Arrow step, and the fine step with Option (Ctrl on Windows).
    public static let step = 8.0
    public static let stepFine = 1.0
    /// Gap between the selection and its card.
    public static let cardGap = Double(Tokens.Snip.cardGap)

    private static func clamp(_ v: Double, _ lo: Double, _ hi: Double) -> Double {
        min(max(v, lo), hi)
    }

    /// Maps `sel` (points, from the captured display's top-left) to a pixel rectangle of an image of `width` by
    /// `height` pixels, clamped to the image. `nil` when `scale` is invalid or either side is under 4 pixels.
    public static func selectionToPixels(_ sel: SnipRect, scale: Double, width: Int, height: Int) -> SnipPixelRect? {
        guard scale.isFinite, scale > 0 else { return nil }
        let (iw, ih) = (Double(width), Double(height))
        let edge = { (v: Double, most: Double) in clamp((v * scale).rounded(), 0, most) }
        let (xa, xb) = (edge(sel.x, iw), edge(sel.x + sel.w, iw))
        let (ya, yb) = (edge(sel.y, ih), edge(sel.y + sel.h, ih))
        let (x0, x1) = (min(xa, xb), max(xa, xb))
        let (y0, y1) = (min(ya, yb), max(ya, yb))
        guard x1 - x0 >= minSide, y1 - y0 >= minSide else { return nil }
        return SnipPixelRect(x: Int(x0), y: Int(y0), w: Int(x1 - x0), h: Int(y1 - y0))
    }

    /// The image pixel under a point; `nil` off the image's top or left edge.
    public static func pixelAt(_ point: SnipPoint, scale: Double) -> (x: Int, y: Int)? {
        let (px, py) = ((point.x * scale).rounded(.down), (point.y * scale).rounded(.down))
        guard px >= 0, py >= 0, px.isFinite, py.isFinite else { return nil }
        return (Int(px), Int(py))
    }

    /// True when both sides reach `minSide`.
    public static func isUsable(_ r: SnipRect) -> Bool {
        r.w >= minSide && r.h >= minSide
    }

    /// `p` kept on the screen.
    public static func clampPoint(_ p: SnipPoint, _ screen: SnipSize) -> SnipPoint {
        SnipPoint(x: clamp(p.x, 0, screen.w - 1), y: clamp(p.y, 0, screen.h - 1))
    }

    /// The rectangle between a drag's anchor and its current point, both kept on the screen.
    public static func rectBetween(_ a: SnipPoint, _ b: SnipPoint, _ screen: SnipSize) -> SnipRect {
        let p = clampPoint(a, screen)
        let q = clampPoint(b, screen)
        return SnipRect(x: min(p.x, q.x), y: min(p.y, q.y), w: abs(p.x - q.x), h: abs(p.y - q.y))
    }

    /// A rectangle of `share` of each side, centred: what Enter snips with no drag.
    public static func centred(_ screen: SnipSize, share: Double = 0.5) -> SnipRect {
        let w = (screen.w * share).rounded()
        let h = (screen.h * share).rounded()
        return SnipRect(x: ((screen.w - w) / 2).rounded(), y: ((screen.h - h) / 2).rounded(), w: w, h: h)
    }

    /// Moves the rectangle by (`dx`, `dy`), keeping it whole on the screen.
    public static func moved(_ r: SnipRect, _ dx: Double, _ dy: Double, _ screen: SnipSize) -> SnipRect {
        SnipRect(x: clamp(r.x + dx, 0, screen.w - r.w), y: clamp(r.y + dy, 0, screen.h - r.h), w: r.w, h: r.h)
    }

    /// Grows or shrinks the right and bottom edges, between `minSide` and the screen edge.
    public static func resized(_ r: SnipRect, _ dw: Double, _ dh: Double, _ screen: SnipSize) -> SnipRect {
        let w = clamp(r.w + dw, minSide, screen.w - r.x)
        return SnipRect(x: r.x, y: r.y, w: w, h: clamp(r.h + dh, minSide, screen.h - r.y))
    }

    /// Where a card of `card` size goes: below the selection when it fits, else above, left edge aligned and clamped
    /// to the screen (`result_position` of geometry.rs with the display at the origin).
    public static func cardPosition(_ sel: SnipRect, _ card: SnipSize, _ screen: SnipSize) -> SnipPoint {
        let x = max(min(sel.x, screen.w - card.w), 0)
        let below = sel.y + sel.h + cardGap
        let y = below + card.h <= screen.h ? below : max(sel.y - card.h - cardGap, 0)
        return SnipPoint(x: x, y: y)
    }

    /// The loupe's box: nine cells, padding and the hex line.
    public static let loupeBox = SnipSize(w: Double(Tokens.Snip.loupeWidth), h: Double(Tokens.Snip.loupeHeight))

    private static func beside(_ v: Double, _ size: Double, _ most: Double) -> Double {
        let gap = Double(Tokens.Snip.loupeGap)
        return max(v + gap + size > most ? v - gap - size : v + gap, 0)
    }

    /// The loupe's top-left: beside the pointer, flipped to the other side near the right and bottom edges.
    public static func loupePosition(_ p: SnipPoint, _ screen: SnipSize) -> SnipPoint {
        SnipPoint(x: beside(p.x, loupeBox.w, screen.w), y: beside(p.y, loupeBox.h, screen.h))
    }
}
