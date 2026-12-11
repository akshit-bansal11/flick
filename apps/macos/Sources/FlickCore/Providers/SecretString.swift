import Foundation

/// A secret in memory (ADR-011 rule 5): UTF-8 bytes that `zero()` (and deinit) overwrite, printed and mirrored as
/// `[REDACTED]`, so a secret never reaches a log, a dump or an error message by accident. Zero it as soon as the
/// request is built. The `String` that `reveal()` makes for a header cannot be zeroed; ADR-011 accepts that copy, as
/// it does reqwest's `HeaderValue` on Windows.
public final class SecretString: CustomStringConvertible, CustomReflectable, @unchecked Sendable {
    private let bytes: Locked<[UInt8]>

    /// A copy of `text`.
    public init(_ text: String) {
        bytes = Locked(Array(text.utf8))
    }

    /// A copy of the UTF-8 `data`; the caller zeroes its own buffer.
    public init(utf8 data: Data) {
        bytes = Locked([UInt8](data))
    }

    deinit {
        zero()
    }

    /// Whether nothing is held (also after `zero()`).
    public var isEmpty: Bool {
        bytes.withLock { $0.isEmpty }
    }

    /// The value as a string, only to build a request header or URL. Never log it, store it or hand it to the UI.
    public func reveal() -> String {
        bytes.withLock { String(decoding: $0, as: UTF8.self) }
    }

    /// The value as UTF-8 data, for the Keychain call. The caller zeroes it right after (`resetBytes`).
    public func utf8Data() -> Data {
        bytes.withLock { Data($0) }
    }

    /// Overwrites the bytes and empties the value. Safe to call twice.
    public func zero() {
        bytes.withLock { buffer in
            buffer.withUnsafeMutableBytes { raw in
                if let base = raw.baseAddress {
                    _ = memset_s(base, raw.count, 0, raw.count)
                }
            }
            buffer.removeAll()
        }
    }

    /// Always `[REDACTED]`.
    public var description: String { Redactor.mask }

    /// No children, so `dump` and reflection show nothing of the value.
    public var customMirror: Mirror { Mirror(self, unlabeledChildren: [Int]()) }
}
