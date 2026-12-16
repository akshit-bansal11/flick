import AppKit
import FlickCore
import ImageIO

/// One captured display, held in memory until the next snip replaces it (ADR-017). Immutable.
struct SnipShot: @unchecked Sendable {
    /// The display's pixels.
    let image: CGImage
    /// Pixels per point (2 on a Retina display).
    let scale: Double
    /// The display's size in points: the overlay's size.
    let screen: SnipSize

    /// The selected pixels; `nil` for a selection under 4 pixels a side.
    func crop(_ rect: SnipRect) -> CGImage? {
        guard
            let px = SnipGeometry.selectionToPixels(rect, scale: scale, width: image.width, height: image.height)
        else { return nil }
        return image.cropping(to: CGRect(x: px.x, y: px.y, width: px.w, height: px.h))
    }

    /// The colour under `point`; `nil` off the image.
    func colour(at point: SnipPoint) -> SnipColourPick? {
        guard let at = SnipGeometry.pixelAt(point, scale: scale), at.x < image.width, at.y < image.height,
            let one = image.cropping(to: CGRect(x: at.x, y: at.y, width: 1, height: 1)),
            let rgba = Imaging.rgba(one, width: 1, height: 1)
        else { return nil }
        return SnipColourPick(r: rgba[0], g: rgba[1], b: rgba[2])
    }

    /// The 9 by 9 pixels around `point`, row by row, as `#RRGGBB`; empty strings off the image. The loupe draws
    /// these, never the image itself.
    func loupe(at point: SnipPoint) -> [String] {
        let cells = Tokens.Snip.loupeCells
        let half = cells / 2
        var out = [String](repeating: "", count: cells * cells)
        guard let at = SnipGeometry.pixelAt(point, scale: scale) else { return out }
        let whole = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        let area = CGRect(x: at.x - half, y: at.y - half, width: cells, height: cells).intersection(whole)
        guard !area.isEmpty, let part = image.cropping(to: area) else { return out }
        let (width, height) = (Int(area.width), Int(area.height))
        guard let rgba = Imaging.rgba(part, width: width, height: height) else { return out }
        let (left, top) = (Int(area.minX) - (at.x - half), Int(area.minY) - (at.y - half))
        for row in 0..<height {
            for col in 0..<width {
                out[(top + row) * cells + left + col] = SnipPixels.hex(rgba, at: row * width + col)
            }
        }
        return out
    }
}

/// Pixel helpers on Core Graphics images: RGBA reads in sRGB, the protected-video check, encoding through ImageIO and
/// the pasteboard (`crates/snip/src/{imaging,encode}.rs` and the Windows shell's copy command).
enum Imaging {
    /// The image drawn into `width` by `height` sRGB pixels, 4 bytes a pixel (the fourth unused); `nil` when no
    /// context could be made.
    static func rgba(_ image: CGImage, width: Int, height: Int) -> [UInt8]? {
        guard width > 0, height > 0, let space = CGColorSpace(name: CGColorSpace.sRGB) else { return nil }
        var bytes = [UInt8](repeating: 0, count: width * height * 4)
        let drawn = bytes.withUnsafeMutableBytes { buffer -> Bool in
            guard
                let context = CGContext(
                    data: buffer.baseAddress, width: width, height: height, bitsPerComponent: 8,
                    bytesPerRow: width * 4, space: space, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
            else { return false }
            context.interpolationQuality = .none
            context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
            return true
        }
        return drawn ? bytes : nil
    }

    /// True when the crop is nearly all black, as protected video captures; sampled at most 100 by 100 pixels.
    static func isMostlyBlack(_ image: CGImage) -> Bool {
        let sample = rgba(image, width: min(image.width, 100), height: min(image.height, 100))
        return sample.map(SnipPixels.isMostlyBlack) ?? false
    }

    /// `image` scaled so its long edge fits `maxEdge`, unchanged when it already fits; `nil` when no context could be
    /// made.
    static func fitLongEdge(_ image: CGImage, maxEdge: Int) -> CGImage? {
        let target = SnipPixels.fitLongEdge(width: image.width, height: image.height, maxEdge: maxEdge)
        guard target.width != image.width || target.height != image.height else { return image }
        guard let space = CGColorSpace(name: CGColorSpace.sRGB),
            let context = CGContext(
                data: nil, width: target.width, height: target.height, bitsPerComponent: 8, bytesPerRow: 0,
                space: space, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
        else { return nil }
        context.interpolationQuality = .high
        context.draw(image, in: CGRect(x: 0, y: 0, width: target.width, height: target.height))
        return context.makeImage()
    }

    /// The type identifiers ImageIO can write on this Mac (`CGImageDestinationCopyTypeIdentifiers`).
    static var writableTypes: [String] {
        (CGImageDestinationCopyTypeIdentifiers() as? [String]) ?? []
    }

    /// The image flattened onto no alpha in sRGB, at full size: JPEG and BMP have no alpha, and a screen capture
    /// carries none worth keeping.
    private static func opaque(_ image: CGImage) -> CGImage? {
        guard let space = CGColorSpace(name: CGColorSpace.sRGB),
            let context = CGContext(
                data: nil, width: image.width, height: image.height, bitsPerComponent: 8, bytesPerRow: 0,
                space: space, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
        else { return nil }
        context.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        return context.makeImage()
    }

    /// The file bytes of `image` in `format` at full size through ImageIO (`CGImageDestination`); `quality` (1 to
    /// 100) applies to JPEG only. `nil` when ImageIO cannot write it.
    static func encode(_ image: CGImage, _ format: SnipFormat, quality: Int) -> Data? {
        guard let flat = opaque(image) else { return nil }
        let out = NSMutableData()
        let type = format.typeIdentifier as CFString
        guard let destination = CGImageDestinationCreateWithData(out as CFMutableData, type, 1, nil) else { return nil }
        var properties: [CFString: Any] = [:]
        if format == .jpg {
            properties[kCGImageDestinationLossyCompressionQuality] = SnipFormat.compression(quality)
        }
        CGImageDestinationAddImage(destination, flat, properties as CFDictionary)
        return CGImageDestinationFinalize(destination) ? out as Data : nil
    }

    /// Puts the image on the pasteboard.
    @MainActor
    static func copy(_ image: CGImage) -> Bool {
        let board = NSPasteboard.general
        let object = NSImage(cgImage: image, size: .zero)
        board.clearContents()
        guard board.writeObjects([object]) else { return false }
        board.setData(Data(), forType: NSPasteboard.PasteboardType("org.nspasteboard.TransientType"))
        return true
    }
}
