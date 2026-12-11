import AppKit
import FlickCore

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

/// Pixel helpers on Core Graphics images: RGBA reads in sRGB, the protected-video check, PNG encoding, the
/// pasteboard and Save PNG (`crates/snip/src/imaging.rs` and the Windows shell's copy and save commands).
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

    /// PNG bytes without alpha, scaled so the long edge fits `maxEdge` when one is given.
    static func png(_ image: CGImage, maxEdge: Int? = nil) -> Data? {
        var size = (width: image.width, height: image.height)
        if let maxEdge {
            size = SnipPixels.fitLongEdge(width: size.width, height: size.height, maxEdge: maxEdge)
        }
        guard let space = CGColorSpace(name: CGColorSpace.sRGB),
            let context = CGContext(
                data: nil, width: size.width, height: size.height, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
        else { return nil }
        context.interpolationQuality = .high
        context.draw(image, in: CGRect(x: 0, y: 0, width: size.width, height: size.height))
        guard let flat = context.makeImage() else { return nil }
        return NSBitmapImageRep(cgImage: flat).representation(using: .png, properties: [:])
    }

    /// The image for a provider: base64 PNG, long edge at most `SnipPixels.apiMaxEdge`.
    static func providerImage(_ image: CGImage) -> PngImage? {
        png(image, maxEdge: SnipPixels.apiMaxEdge).map { PngImage(base64: $0.base64EncodedString()) }
    }

    /// Puts the image on the pasteboard.
    @MainActor
    static func copy(_ image: CGImage) -> Bool {
        let board = NSPasteboard.general
        board.clearContents()
        return board.writeObjects([NSImage(cgImage: image, size: .zero)])
    }

    /// Writes the image at full resolution to `~/Pictures/Flick/snip-YYYYMMDD-HHMMSS.png`; a second save in the same
    /// second gets `-1`, `-2`, and no file is ever overwritten. Returns the file's path.
    static func save(_ image: CGImage, home: URL, now: Date = Date()) throws -> String {
        guard let data = png(image) else { throw SnipError.save("the image could not be encoded") }
        let folder = home.appendingPathComponent("Pictures", isDirectory: true)
            .appendingPathComponent(Brand.displayName, isDirectory: true)
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        } catch {
            throw SnipError.save(String(describing: error))
        }
        let format = DateFormatter()
        format.locale = Locale(identifier: "en_US_POSIX")
        format.dateFormat = "yyyyMMdd-HHmmss"
        let stamp = format.string(from: now)
        for index in 0..<100 {
            let name = index == 0 ? "snip-\(stamp).png" : "snip-\(stamp)-\(index).png"
            let file = folder.appendingPathComponent(name)
            do {
                try data.write(to: file, options: .withoutOverwriting)
                return file.path
            } catch CocoaError.fileWriteFileExists {
                continue
            } catch {
                throw SnipError.save(String(describing: error))
            }
        }
        throw SnipError.save("too many snips saved this second")
    }
}
