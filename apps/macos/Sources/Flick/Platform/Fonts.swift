import AppKit
import CoreText
import FlickCore

/// The bundled IBM Plex files (OFL 1.1), registered for this process at launch with CoreText.
enum Fonts {
    /// Registers every `.ttf` in the bundle's `fonts` folder. Returns how many were registered.
    @discardableResult
    static func register() -> Int {
        let urls = Bundle.module.urls(forResourcesWithExtension: "ttf", subdirectory: "fonts") ?? []
        return urls.filter { CTFontManagerRegisterFontsForURL($0 as CFURL, .process, nil) }.count
    }

    private static func font(_ family: String, _ size: CGFloat, _ weight: NSFont.Weight) -> NSFont {
        let traits: [NSFontDescriptor.TraitKey: Any] = [.weight: weight.rawValue]
        let attributes: [NSFontDescriptor.AttributeName: Any] = [.family: family, .traits: traits]
        return NSFont(descriptor: NSFontDescriptor(fontAttributes: attributes), size: size)
            ?? NSFont.monospacedSystemFont(ofSize: size, weight: weight)
    }

    /// The chrome face (`--l-ui`): IBM Plex Mono.
    static func ui(_ size: CGFloat, _ weight: NSFont.Weight = .regular) -> NSFont {
        font(Tokens.Family.ui, size, weight)
    }

    /// The prose face (`--l-prose`): IBM Plex Sans.
    static func prose(_ size: CGFloat, _ weight: NSFont.Weight = .regular) -> NSFont {
        font(Tokens.Family.prose, size, weight)
    }
}
