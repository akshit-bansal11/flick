import Foundation
import Security

/// UUID v4 and v7 (RFC 9562) and ULID over the system random source (`devutils/ids.rs`).
enum DevIds {
    /// `count` bytes from `SecRandomCopyBytes`.
    static func randomBytes(_ count: Int) -> [UInt8] {
        var bytes = [UInt8](repeating: 0, count: count)
        let status = SecRandomCopyBytes(kSecRandomDefault, count, &bytes)
        precondition(status == errSecSuccess, "the system random source failed")
        return bytes
    }

    private static func format(_ bytes: [UInt8]) -> String {
        var out = ""
        for (index, byte) in bytes.enumerated() {
            if [4, 6, 8, 10].contains(index) {
                out += "-"
            }
            out += String(format: "%02x", byte)
        }
        return out
    }

    /// UUID v4 from 16 random bytes: version 4, variant 10.
    static func uuidV4(_ random: [UInt8]) -> String {
        var bytes = random
        bytes[6] = bytes[6] & 0x0f | 0x40
        bytes[8] = bytes[8] & 0x3f | 0x80
        return format(bytes)
    }

    /// UUID v7: the low 48 bits of `nowMs` big-endian, version 7, variant 10, then the random bytes.
    static func uuidV7(nowMs: UInt64, _ random: [UInt8]) -> String {
        var bytes = random
        for index in 0..<6 {
            bytes[index] = UInt8(truncatingIfNeeded: nowMs >> (8 * (5 - index)))
        }
        bytes[6] = bytes[6] & 0x0f | 0x70
        bytes[8] = bytes[8] & 0x3f | 0x80
        return format(bytes)
    }

    private static let crockford = Array("0123456789ABCDEFGHJKMNPQRSTVWXYZ")

    /// ULID: 48-bit Unix ms then 80 random bits, as 26 Crockford base32 characters.
    static func ulid(nowMs: UInt64, _ random: [UInt8]) -> String {
        // 128 bits as two halves: the top 2 bits are always zero (26 * 5 = 130).
        var bits = [UInt8](repeating: 0, count: 16)
        let time = nowMs & 0xffff_ffff_ffff
        for index in 0..<6 {
            bits[index] = UInt8(truncatingIfNeeded: time >> (8 * (5 - index)))
        }
        for (index, byte) in random.prefix(10).enumerated() {
            bits[6 + index] = byte
        }
        var out = ""
        for index in 0..<26 {
            // Bits 125 - 5i ... 129 - 5i of the 130-bit number whose top two bits are zero.
            let start = 5 * index - 2
            var value = 0
            for bit in start..<(start + 5) where bit >= 0 {
                value |= Int(bits[bit / 8] >> (7 - bit % 8) & 1) << (start + 4 - bit)
            }
            out.append(crockford[value])
        }
        return out
    }
}

/// Random passwords (`devutils/password.rs`).
enum DevPassword {
    static let minLength = 4
    static let maxLength = 128
    static let defaultLength = 20

    private static let sets = [
        "abcdefghijklmnopqrstuvwxyz", "ABCDEFGHIJKLMNOPQRSTUVWXYZ", "0123456789", "!@#$%^&*()-_=+[]{};:,.?",
    ].map { Array($0) }

    /// A uniform number below `n` from the system source, by rejection sampling over little-endian u64s.
    static func randomBelow(_ n: Int) -> Int {
        let bound = UInt64(max(n, 1))
        let zone = UInt64.max - UInt64.max % bound
        while true {
            let value = DevIds.randomBytes(8).reversed().reduce(UInt64(0)) { $0 << 8 | UInt64($1) }
            if value < zone {
                return Int(value % bound)
            }
        }
    }

    /// `length` characters (clamped to 4...128) with at least one lowercase, uppercase, digit and symbol; `below(k)`
    /// returns a uniform number in `0..<k`.
    static func make(_ length: Int, below: (Int) -> Int) -> String {
        let count = min(max(length, minLength), maxLength)
        let all = sets.flatMap { $0 }
        var out = sets.map { $0[below($0.count)] }
        while out.count < count {
            out.append(all[below(all.count)])
        }
        // Fisher-Yates, so the guaranteed classes are not always first.
        var index = out.count - 1
        while index >= 1 {
            out.swapAt(index, below(index + 1))
            index -= 1
        }
        return String(out)
    }
}
