import CryptoKit
import Foundation

/// Base64, percent-encoding and SHA hashes (`devutils/encode.rs`, `hash.rs`).
enum DevEncode {
    private static let alphabet = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/".utf8)

    /// Standard base64 with padding.
    static func base64Encode(_ text: String) -> String {
        Data(text.utf8).base64EncodedString()
    }

    /// Standard base64 to UTF-8 text, as strictly as the Rust `base64` crate: padding required, no stray bits.
    static func base64Decode(_ text: String) throws -> String {
        let symbols = Array(text.trimmingCharacters(in: .whitespacesAndNewlines).utf8)
        guard symbols.count % 4 == 0 else { throw DevError.base64 }
        let padding = symbols.reversed().prefix { $0 == UInt8(ascii: "=") }.count
        guard padding <= 2 else { throw DevError.base64 }
        var values: [UInt8] = []
        for symbol in symbols.dropLast(padding) {
            guard let value = alphabet.firstIndex(of: symbol) else { throw DevError.base64 }
            values.append(UInt8(value))
        }
        var bytes: [UInt8] = []
        var index = 0
        while index + 4 <= values.count {
            let chunk = values[index..<(index + 4)].reduce(UInt32(0)) { $0 << 6 | UInt32($1) }
            bytes += [UInt8(chunk >> 16), UInt8(chunk >> 8 & 0xff), UInt8(chunk & 0xff)]
            index += 4
        }
        let tail = values[index...]
        switch tail.count {
        case 0:
            break
        case 2:
            let (a, b) = (UInt32(tail[index]), UInt32(tail[index + 1]))
            guard b & 0x0f == 0 else { throw DevError.base64 }
            bytes.append(UInt8(a << 2 | b >> 4))
        case 3:
            let (a, b, c) = (UInt32(tail[index]), UInt32(tail[index + 1]), UInt32(tail[index + 2]))
            guard c & 0x03 == 0 else { throw DevError.base64 }
            bytes += [UInt8(a << 2 | b >> 4), UInt8((b & 0x0f) << 4 | c >> 2)]
        default:
            throw DevError.base64
        }
        guard let decoded = String(bytes: bytes, encoding: .utf8) else { throw DevError.notText }
        return decoded
    }

    /// Percent-encodes every byte but the RFC 3986 unreserved characters, uppercase hex.
    static func urlEncode(_ text: String) -> String {
        var out = ""
        for byte in text.utf8 {
            let letter = (0x61...0x7a).contains(byte | 0x20)
            if letter || (0x30...0x39).contains(byte) || "-_.~".utf8.contains(byte) {
                out.unicodeScalars.append(Unicode.Scalar(byte))
            } else {
                out += String(format: "%%%02X", byte)
            }
        }
        return out
    }

    /// Decodes `%XX` escapes (others stay as typed, `+` included) to UTF-8 text.
    static func urlDecode(_ text: String) throws -> String {
        let source = Array(text.utf8)
        var bytes: [UInt8] = []
        var index = 0
        while index < source.count {
            if source[index] == UInt8(ascii: "%"), index + 2 < source.count, let high = hexValue(source[index + 1]),
                let low = hexValue(source[index + 2])
            {
                bytes.append(high << 4 | low)
                index += 3
            } else {
                bytes.append(source[index])
                index += 1
            }
        }
        guard let decoded = String(bytes: bytes, encoding: .utf8) else { throw DevError.notText }
        return decoded
    }

    private static func hexValue(_ byte: UInt8) -> UInt8? {
        Character(Unicode.Scalar(byte)).hexDigitValue.map(UInt8.init)
    }

    /// Lowercase hex of `bytes`.
    static func hex<Bytes: Sequence>(_ bytes: Bytes) -> String where Bytes.Element == UInt8 {
        bytes.map { String(format: "%02x", $0) }.joined()
    }

    /// SHA-256 of the UTF-8 bytes, lowercase hex.
    static func sha256(_ text: String) -> String {
        hex(SHA256.hash(data: Data(text.utf8)))
    }

    /// SHA-512 of the UTF-8 bytes, lowercase hex.
    static func sha512(_ text: String) -> String {
        hex(SHA512.hash(data: Data(text.utf8)))
    }
}
