import Foundation

/// A colour picked from the snip, in the three notations designers paste (`apps/desktop/src/snip/colour.ts`).
public struct SnipColourPick: Equatable, Sendable {
    /// Red, 0 to 255.
    public let r: UInt8
    /// Green, 0 to 255.
    public let g: UInt8
    /// Blue, 0 to 255.
    public let b: UInt8

    /// The colour with these channels.
    public init(r: UInt8, g: UInt8, b: UInt8) {
        self.r = r
        self.g = g
        self.b = b
    }

    /// Upper-case `#RRGGBB`, as the Windows shell writes it.
    public var hex: String { String(format: "#%02X%02X%02X", r, g, b) }

    /// `rgb(r, g, b)`.
    public var rgbText: String { "rgb(\(r), \(g), \(b))" }

    /// A CSS `oklch(L C H)` string (Ottosson's OKLab, H in degrees), rounded as the Windows card rounds it.
    public var oklchText: String {
        let linear = { (c: UInt8) -> Double in
            let v = Double(c) / 255
            return v <= 0.04045 ? v / 12.92 : pow((v + 0.055) / 1.055, 2.4)
        }
        let (lr, lg, lb) = (linear(r), linear(g), linear(b))
        let l = cbrt(0.4122214708 * lr + 0.5363325363 * lg + 0.0514459929 * lb)
        let m = cbrt(0.2119034982 * lr + 0.6806995451 * lg + 0.1073969566 * lb)
        let s = cbrt(0.0883024619 * lr + 0.2817188376 * lg + 0.6299787005 * lb)
        let lightness = 0.2104542553 * l + 0.793617785 * m - 0.0040720468 * s
        let a = 1.9779984951 * l - 2.428592205 * m + 0.4505937099 * s
        let bAxis = 0.0259040371 * l + 0.7827717662 * m - 0.808675766 * s
        let chroma = hypot(a, bAxis)
        let degrees = atan2(bAxis, a) * 180 / Double.pi
        let hue = chroma < 0.0004 ? 0 : (degrees + 360).truncatingRemainder(dividingBy: 360)
        let parts = [Self.short(lightness, 3), Self.short(chroma, 3), Self.short(hue, 1)]
        return "oklch(\(parts.joined(separator: " ")))"
    }

    /// The colour as Copy colour writes it in `format` (`colourText` of `colour.ts`): `rgb`, `oklch`, else hex.
    public func text(_ format: String) -> String {
        switch format {
        case "rgb": return rgbText
        case "oklch": return oklchText
        default: return hex
        }
    }

    /// `v` rounded to `digits` places and printed without trailing zeros, as `Number(v.toFixed(digits))` prints.
    static func short(_ v: Double, _ digits: Int) -> String {
        let scale = pow(10, Double(digits))
        let rounded = (v * scale).rounded() / scale
        if rounded == 0 {
            return "0"
        }
        return rounded == rounded.rounded() ? String(Int(rounded)) : String(rounded)
    }
}

/// Pixel checks the snip flow needs, on RGBA bytes (`crates/snip/src/imaging.rs`).
public enum SnipPixels {
    /// Long edge the vision APIs accept without resizing on the server.
    public static let apiMaxEdge = 1568

    /// True when nearly every pixel is black, which is what protected (DRM) video looks like in a capture. `rgba`
    /// holds 4 bytes a pixel; the caller samples it down to about 100 by 100 first.
    // ponytail: a black terminal with a few words can trip it, so the card offers "Send anyway".
    public static func isMostlyBlack(_ rgba: [UInt8]) -> Bool {
        let total = rgba.count / 4
        var dark = 0
        for index in 0..<total {
            let at = index * 4
            if Int(rgba[at]) + Int(rgba[at + 1]) + Int(rgba[at + 2]) <= 24 {
                dark += 1
            }
        }
        return total > 0 && Double(dark) >= Double(total) * 0.99
    }

    /// The size an image of `width` by `height` is sent at: unchanged when its long edge fits `maxEdge`, else scaled
    /// so it does (`fit_long_edge`).
    public static func fitLongEdge(width: Int, height: Int, maxEdge: Int) -> (width: Int, height: Int) {
        let long = max(width, height)
        guard long > maxEdge else { return (width, height) }
        let scale = Double(maxEdge) / Double(long)
        return (max(1, Int((Double(width) * scale).rounded())), max(1, Int((Double(height) * scale).rounded())))
    }

    /// The colour of a pixel as `#RRGGBB`.
    public static func hex(_ rgba: [UInt8], at index: Int) -> String {
        SnipColourPick(r: rgba[index * 4], g: rgba[index * 4 + 1], b: rgba[index * 4 + 2]).hex
    }
}
