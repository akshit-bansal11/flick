import Foundation

/// Most ids `[home] pins` may hold.
public let maxPins = 24
/// Longest pin id, in characters.
public let maxPinLength = 1024

/// Why a pin change was refused. The description is shown to the user.
public enum PinError: Error, Equatable, CustomStringConvertible {
    /// Only apps and files can be pinned, and the id must fit `maxPinLength`.
    case invalid
    /// The item is not in the current results, so it cannot be pinned.
    case unavailable
    /// `maxPins` items are already pinned.
    case full

    /// The message shown to the user.
    public var description: String {
        switch self {
        case .invalid: return "only apps and files can be pinned"
        case .unavailable: return "that result is no longer available to pin"
        case .full: return "you can pin at most \(maxPins) items; unpin one first"
        }
    }
}

/// Pin rules, a port of `valid_pin`, `sanitize_pins` and `HomeConfig::toggle` in
/// `crates/launcher-core/src/config.rs`.
public enum Pins {
    /// Whether `id` may be pinned: an `app:` or `file:` key of at most `maxPinLength` characters.
    public static func isValid(_ id: String) -> Bool {
        (id.hasPrefix("app:") || id.hasPrefix("file:")) && id.unicodeScalars.count <= maxPinLength
    }

    /// Drops invalid and repeated ids and cuts the list to `maxPins`, keeping order. Used on load so an old or
    /// hand-edited config still opens.
    public static func sanitize(_ pins: [String]) -> [String] {
        var out: [String] = []
        for pin in pins where isValid(pin) && !out.contains(pin) && out.count < maxPins {
            out.append(pin)
        }
        return out
    }
}

extension HomeConfig {
    /// Unpins `id` when pinned, else pins it. `known` says whether `id` is in the current results; an unknown id
    /// can only be unpinned. Returns `true` when it is now pinned.
    public mutating func toggle(_ id: String, known: Bool) throws -> Bool {
        if let index = pins.firstIndex(of: id) {
            pins.remove(at: index)
            return false
        }
        if !Pins.isValid(id) {
            throw PinError.invalid
        }
        if !known {
            throw PinError.unavailable
        }
        if pins.count >= maxPins {
            throw PinError.full
        }
        pins.append(id)
        return true
    }
}
