import Foundation

/// An opaque sRGB colour.
public struct RGB: Equatable {
    public let r: UInt8
    public let g: UInt8
    public let b: UInt8

    public init(_ r: UInt8, _ g: UInt8, _ b: UInt8) {
        self.r = r
        self.g = g
        self.b = b
    }

    /// White, a lift pole.
    public static let white = RGB(255, 255, 255)
    /// Black, a lift pole.
    public static let black = RGB(0, 0, 0)
}

/// sRGB colour math, a port of `crates/launcher-core/src/theme/color.rs`: parsing, WCAG contrast, mixing and
/// contrast lift. Rounding and clamping match the Rust code so the hex roles come out identical.
public enum Colour {
    /// Parses `#rgb` (doubled nibbles) or `#rrggbb`, case-insensitive. Anything else is `nil`.
    public static func parseHex(_ s: String) -> RGB? {
        guard s.hasPrefix("#") else { return nil }
        let digits = s.dropFirst().unicodeScalars.map { Int(String($0), radix: 16) }
        guard !digits.contains(where: { $0 == nil }) else { return nil }
        let nibbles = digits.compactMap { $0 }
        switch nibbles.count {
        case 3:
            return RGB(UInt8(nibbles[0] * 17), UInt8(nibbles[1] * 17), UInt8(nibbles[2] * 17))
        case 6:
            let byte = { (i: Int) in UInt8(nibbles[i] * 16 + nibbles[i + 1]) }
            return RGB(byte(0), byte(2), byte(4))
        default:
            return nil
        }
    }

    /// Parses `oklch(L C H)`: L is 0..1 or a percentage, C is >= 0, H is degrees. Out-of-gamut colours are
    /// clamped per channel to sRGB. Anything else is `nil`.
    public static func parseOklch(_ s: String) -> RGB? {
        let trimmed = s.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.hasPrefix("oklch("), trimmed.hasSuffix(")") else { return nil }
        let inner = trimmed.dropFirst("oklch(".count).dropLast()
        let parts = inner.split(whereSeparator: \.isWhitespace).map(String.init)
        guard parts.count == 3 else { return nil }
        let number = { (t: String) -> Double? in Double(t).flatMap { $0.isFinite ? $0 : nil } }
        let lightness: Double
        if parts[0].hasSuffix("%") {
            guard let p = number(String(parts[0].dropLast())) else { return nil }
            lightness = p / 100
        } else {
            guard let l = number(parts[0]) else { return nil }
            lightness = l
        }
        guard let chroma = number(parts[1]), let hue = number(parts[2]) else { return nil }
        guard (0.0...1.0).contains(lightness), chroma >= 0 else { return nil }
        let radians = hue * Double.pi / 180
        let a = chroma * cos(radians)
        let b = chroma * sin(radians)
        let cube = { (v: Double) in v * v * v }
        let x = cube(lightness + 0.3963377774 * a + 0.2158037573 * b)
        let y = cube(lightness - 0.1055613458 * a - 0.0638541728 * b)
        let z = cube(lightness - 0.0894841775 * a - 1.2914855480 * b)
        let channel = { (linear: Double) -> UInt8 in
            let v = min(max(linear, 0), 1)
            let g = v <= 0.0031308 ? v * 12.92 : 1.055 * pow(v, 1 / 2.4) - 0.055
            return UInt8((g * 255).rounded())
        }
        return RGB(
            channel(4.0767416621 * x - 3.3077115913 * y + 0.2309699292 * z),
            channel(-1.2684380046 * x + 2.6097574011 * y - 0.3413193965 * z),
            channel(-0.0041960863 * x - 0.7034186147 * y + 1.7076147010 * z))
    }

    /// Parses a seed colour: `#rgb`, `#rrggbb` or `oklch(L C H)`.
    public static func parse(_ s: String) -> RGB? {
        parseHex(s) ?? parseOklch(s)
    }

    /// Formats as lowercase `#rrggbb`.
    public static func toHex(_ c: RGB) -> String {
        let pair = { (v: UInt8) in (v < 16 ? "0" : "") + String(v, radix: 16) }
        return "#" + pair(c.r) + pair(c.g) + pair(c.b)
    }

    /// WCAG relative luminance (sRGB, 0.04045 break).
    public static func luminance(_ c: RGB) -> Double {
        let linear = { (v: UInt8) -> Double in
            let x = Double(v) / 255
            return x <= 0.04045 ? x / 12.92 : pow((x + 0.055) / 1.055, 2.4)
        }
        return 0.2126 * linear(c.r) + 0.7152 * linear(c.g) + 0.0722 * linear(c.b)
    }

    /// WCAG contrast ratio, 1.0 to 21.0, symmetric.
    public static func ratio(_ a: RGB, _ b: RGB) -> Double {
        let (x, y) = (luminance(a), luminance(b))
        return (max(x, y) + 0.05) / (min(x, y) + 0.05)
    }

    private static func lerp(_ a: UInt8, _ b: UInt8, _ t: Double) -> UInt8 {
        let v = Double(a) + (Double(b) - Double(a)) * t
        return UInt8(min(max(v.rounded(), 0), 255))
    }

    /// Linear mix in sRGB space: `t` 0 gives `a`, 1 gives `b`.
    public static func mix(_ a: RGB, _ b: RGB, _ t: Double) -> RGB {
        RGB(lerp(a.r, b.r, t), lerp(a.g, b.g, t), lerp(a.b, b.b, t))
    }

    /// Lowest contrast ratio of `c` over all `bgs`.
    public static func minRatio(_ c: RGB, _ bgs: [RGB]) -> Double {
        bgs.map { ratio(c, $0) }.reduce(Double.infinity, min)
    }

    /// Raises `fg` to `target` contrast on every background in `bgs`, in 4% steps toward the pole (white or
    /// black) that contrasts better with them. Returns the pole when `target` is unreachable.
    public static func liftAll(_ fg: RGB, _ bgs: [RGB], _ target: Double) -> RGB {
        if minRatio(fg, bgs) >= target { return fg }
        let pole = minRatio(.white, bgs) >= minRatio(.black, bgs) ? RGB.white : RGB.black
        return (1...25).map { mix(fg, pole, Double($0) * 0.04) }.first { minRatio($0, bgs) >= target } ?? pole
    }
}
