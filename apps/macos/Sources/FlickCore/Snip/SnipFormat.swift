import Foundation

/// An image format a screenshot can be saved in (`Format` of `crates/snip/src/encode.rs`). This Mac offers only the
/// ones ImageIO reports it can write.
public enum SnipFormat: String, CaseIterable, Equatable, Sendable {
    case png, jpg, webp, bmp

    /// The format named `text` (one of `SnipOptions.shotFormats`, exact and lower case).
    public static func parse(_ text: String) -> SnipFormat? {
        SnipFormat(rawValue: text)
    }

    /// The file extension.
    public var ext: String { rawValue }

    /// The MIME type.
    public var mime: String {
        switch self {
        case .png: return "image/png"
        case .jpg: return "image/jpeg"
        case .webp: return "image/webp"
        case .bmp: return "image/bmp"
        }
    }

    /// The uniform type identifier ImageIO writes it under.
    public var typeIdentifier: String {
        switch self {
        case .png: return "public.png"
        case .jpg: return "public.jpeg"
        case .webp: return "org.webmproject.webp"
        case .bmp: return "com.microsoft.bmp"
        }
    }

    /// The formats among png, jpg, webp and bmp whose type is in `types` (`CGImageDestinationCopyTypeIdentifiers`),
    /// in Settings order.
    public static func offered(types: [String]) -> [SnipFormat] {
        allCases.filter { types.contains($0.typeIdentifier) }
    }

    /// The format a screenshot is saved in: the stored one when this Mac offers it, else PNG (owner answer to open
    /// question 5). The stored text itself is left alone.
    public static func effective(_ stored: String, offered: [SnipFormat]) -> SnipFormat {
        parse(stored).flatMap { offered.contains($0) ? $0 : nil } ?? .png
    }

    /// JPEG quality as ImageIO takes it: `quality` clamped to 1...100, as a fraction.
    public static func compression(_ quality: Int) -> Double {
        Double(min(max(quality, 1), 100)) / 100
    }
}
