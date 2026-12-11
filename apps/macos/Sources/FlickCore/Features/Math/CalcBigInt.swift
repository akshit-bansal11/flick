import Foundation

/// A signed integer of any size for the calculator's exact fractions (fend's `BigUint` plus a sign). The magnitude
/// is held in 32-bit limbs, least significant first, with no high zero limb; zero has no limbs and is never negative.
struct CalcBigInt: Equatable, Sendable {
    private(set) var negative: Bool
    private(set) var limbs: [UInt32]

    static let zero = CalcBigInt(negative: false, limbs: [])
    static let one = CalcBigInt(1)

    private init(negative: Bool, limbs: [UInt32]) {
        var trimmed = limbs
        while let last = trimmed.last, last == 0 {
            trimmed.removeLast()
        }
        self.limbs = trimmed
        self.negative = trimmed.isEmpty ? false : negative
    }

    init(_ value: Int) {
        let magnitude = UInt64(value.magnitude)
        self.init(negative: value < 0, limbs: CalcBigInt.limbs(of: magnitude))
    }

    init(_ value: UInt64) {
        self.init(negative: false, limbs: CalcBigInt.limbs(of: value))
    }

    private static func limbs(of value: UInt64) -> [UInt32] {
        [UInt32(truncatingIfNeeded: value), UInt32(truncatingIfNeeded: value >> 32)]
    }

    /// The integer written in `digits` in `radix` (2 to 36), or `nil` when a character is not a digit.
    init?(digits: Substring, radix: Int) {
        guard !digits.isEmpty else { return nil }
        var magnitude: [UInt32] = []
        for character in digits {
            guard let digit = character.hexDigitValue ?? CalcBigInt.letterValue(character), digit < radix else {
                return nil
            }
            magnitude = CalcBigInt.addSmall(CalcBigInt.mulSmall(magnitude, UInt32(radix)), UInt32(digit))
        }
        self.init(negative: false, limbs: magnitude)
    }

    private static func letterValue(_ character: Character) -> Int? {
        guard let ascii = character.asciiValue, character.isLetter else { return nil }
        return Int(ascii | 0x20) - 87
    }

    /// The integer part of a non-negative finite `value`, saturated at 2^128 - 1 (Rust's `as u128`).
    init(truncating value: Double) {
        guard value.isFinite, value >= 1 else {
            self = .zero
            return
        }
        if value < 18_446_744_073_709_551_616.0 {
            self.init(UInt64(value))
            return
        }
        if value >= 340_282_366_920_938_463_463_374_607_431_768_211_456.0 {
            self = CalcBigInt(1).shiftedLeft(128) - .one
            return
        }
        let significand = UInt64(value.significandBitPattern) | (1 << 52)
        self = CalcBigInt(significand).shiftedLeft(Int(value.exponent) - 52)
    }

    var isZero: Bool { limbs.isEmpty }
    var isEven: Bool { limbs.first.map { $0 & 1 == 0 } ?? true }
    var magnitude: CalcBigInt { CalcBigInt(negative: false, limbs: limbs) }

    /// Bits in the magnitude; 0 for zero.
    var bitWidth: Int {
        guard let last = limbs.last else { return 0 }
        return limbs.count * 32 - last.leadingZeroBitCount
    }

    /// The value as an `Int`, when it fits.
    var intValue: Int? {
        guard limbs.count <= 2 else { return nil }
        var value: UInt64 = 0
        for (index, limb) in limbs.enumerated() {
            value |= UInt64(limb) << (32 * index)
        }
        guard value <= UInt64(Int.max) else { return nil }
        return negative ? -Int(value) : Int(value)
    }

    /// fend's `as_f64`: 64-bit words folded from the top as `res * 2^64 + word`.
    var asDouble: Double {
        var words: [UInt64] = []
        var index = 0
        while index < limbs.count {
            let low = UInt64(limbs[index])
            let high = index + 1 < limbs.count ? UInt64(limbs[index + 1]) << 32 : 0
            words.append(low | high)
            index += 2
        }
        var result = 0.0
        if words.count <= 1 {
            result = Double(words.first ?? 0)
        } else {
            for word in words.reversed() {
                result *= 18_446_744_073_709_551_616.0
                result += Double(word)
            }
        }
        return negative ? -result : result
    }

    // MARK: magnitude arithmetic

    private static func compareMagnitude(_ a: [UInt32], _ b: [UInt32]) -> Int {
        if a.count != b.count {
            return a.count < b.count ? -1 : 1
        }
        var index = a.count - 1
        while index >= 0 {
            if a[index] != b[index] {
                return a[index] < b[index] ? -1 : 1
            }
            index -= 1
        }
        return 0
    }

    private static func addMagnitude(_ a: [UInt32], _ b: [UInt32]) -> [UInt32] {
        var result: [UInt32] = []
        result.reserveCapacity(max(a.count, b.count) + 1)
        var carry: UInt64 = 0
        for index in 0..<max(a.count, b.count) {
            let sum = UInt64(index < a.count ? a[index] : 0) + UInt64(index < b.count ? b[index] : 0) + carry
            result.append(UInt32(truncatingIfNeeded: sum))
            carry = sum >> 32
        }
        if carry > 0 {
            result.append(UInt32(carry))
        }
        return result
    }

    /// `a - b` for `a >= b`.
    private static func subMagnitude(_ a: [UInt32], _ b: [UInt32]) -> [UInt32] {
        var result: [UInt32] = []
        result.reserveCapacity(a.count)
        var borrow: Int64 = 0
        for index in 0..<a.count {
            var difference = Int64(a[index]) - Int64(index < b.count ? b[index] : 0) - borrow
            if difference < 0 {
                difference += 1 << 32
                borrow = 1
            } else {
                borrow = 0
            }
            result.append(UInt32(difference))
        }
        while let last = result.last, last == 0 {
            result.removeLast()
        }
        return result
    }

    private static func mulMagnitude(_ a: [UInt32], _ b: [UInt32]) -> [UInt32] {
        if a.isEmpty || b.isEmpty {
            return []
        }
        var result = [UInt32](repeating: 0, count: a.count + b.count)
        for i in 0..<a.count {
            var carry: UInt64 = 0
            let left = UInt64(a[i])
            for j in 0..<b.count {
                let product = left * UInt64(b[j]) + UInt64(result[i + j]) + carry
                result[i + j] = UInt32(truncatingIfNeeded: product)
                carry = product >> 32
            }
            result[i + b.count] = UInt32(carry)
        }
        while let last = result.last, last == 0 {
            result.removeLast()
        }
        return result
    }

    private static func mulSmall(_ a: [UInt32], _ factor: UInt32) -> [UInt32] {
        var result: [UInt32] = []
        result.reserveCapacity(a.count + 1)
        var carry: UInt64 = 0
        for limb in a {
            let product = UInt64(limb) * UInt64(factor) + carry
            result.append(UInt32(truncatingIfNeeded: product))
            carry = product >> 32
        }
        if carry > 0 {
            result.append(UInt32(carry))
        }
        while let last = result.last, last == 0 {
            result.removeLast()
        }
        return result
    }

    private static func addSmall(_ a: [UInt32], _ value: UInt32) -> [UInt32] {
        addMagnitude(a, value == 0 ? [] : [value])
    }

    /// Quotient and remainder of `a` by a one-limb divisor.
    private static func divModSmall(_ a: [UInt32], _ divisor: UInt32) -> ([UInt32], UInt32) {
        var quotient = [UInt32](repeating: 0, count: a.count)
        var remainder: UInt64 = 0
        var index = a.count - 1
        while index >= 0 {
            let current = (remainder << 32) | UInt64(a[index])
            quotient[index] = UInt32(current / UInt64(divisor))
            remainder = current % UInt64(divisor)
            index -= 1
        }
        while let last = quotient.last, last == 0 {
            quotient.removeLast()
        }
        return (quotient, UInt32(remainder))
    }

    /// Binary long division of magnitudes; `b` is not zero.
    private static func divModMagnitude(_ a: [UInt32], _ b: [UInt32]) -> ([UInt32], [UInt32]) {
        if compareMagnitude(a, b) < 0 {
            return ([], a)
        }
        if b.count == 1 {
            let (quotient, remainder) = divModSmall(a, b[0])
            return (quotient, remainder == 0 ? [] : [remainder])
        }
        var quotient = [UInt32](repeating: 0, count: a.count)
        var remainder: [UInt32] = []
        var bit = a.count * 32 - 1
        while bit >= 0 {
            remainder = shiftLeftMagnitude(remainder, 1)
            if (a[bit / 32] >> UInt32(bit % 32)) & 1 == 1 {
                if remainder.isEmpty {
                    remainder = [1]
                } else {
                    remainder[0] |= 1
                }
            }
            if compareMagnitude(remainder, b) >= 0 {
                remainder = subMagnitude(remainder, b)
                quotient[bit / 32] |= 1 << UInt32(bit % 32)
            }
            bit -= 1
        }
        while let last = quotient.last, last == 0 {
            quotient.removeLast()
        }
        return (quotient, remainder)
    }

    private static func shiftLeftMagnitude(_ a: [UInt32], _ count: Int) -> [UInt32] {
        if a.isEmpty || count == 0 {
            return a
        }
        let whole = count / 32
        let part = UInt32(count % 32)
        var result = [UInt32](repeating: 0, count: whole)
        var carry: UInt32 = 0
        for limb in a {
            if part == 0 {
                result.append(limb)
            } else {
                result.append((limb << part) | carry)
                carry = limb >> (32 - part)
            }
        }
        if carry > 0 {
            result.append(carry)
        }
        return result
    }

    private static func shiftRightMagnitude(_ a: [UInt32], _ count: Int) -> [UInt32] {
        let whole = count / 32
        if whole >= a.count {
            return []
        }
        let part = UInt32(count % 32)
        var result: [UInt32] = []
        for index in whole..<a.count {
            var limb = a[index] >> part
            if part > 0, index + 1 < a.count {
                limb |= a[index + 1] << (32 - part)
            }
            result.append(limb)
        }
        while let last = result.last, last == 0 {
            result.removeLast()
        }
        return result
    }

    // MARK: signed arithmetic

    static func + (a: CalcBigInt, b: CalcBigInt) -> CalcBigInt {
        if a.negative == b.negative {
            return CalcBigInt(negative: a.negative, limbs: addMagnitude(a.limbs, b.limbs))
        }
        if compareMagnitude(a.limbs, b.limbs) >= 0 {
            return CalcBigInt(negative: a.negative, limbs: subMagnitude(a.limbs, b.limbs))
        }
        return CalcBigInt(negative: b.negative, limbs: subMagnitude(b.limbs, a.limbs))
    }

    static prefix func - (a: CalcBigInt) -> CalcBigInt {
        CalcBigInt(negative: !a.negative, limbs: a.limbs)
    }

    static func - (a: CalcBigInt, b: CalcBigInt) -> CalcBigInt {
        a + -b
    }

    static func * (a: CalcBigInt, b: CalcBigInt) -> CalcBigInt {
        CalcBigInt(negative: a.negative != b.negative, limbs: mulMagnitude(a.limbs, b.limbs))
    }

    /// Truncating division: the quotient rounds toward zero, the remainder takes the sign of `self`. `divisor` is not
    /// zero.
    func quotientAndRemainder(dividingBy divisor: CalcBigInt) -> (quotient: CalcBigInt, remainder: CalcBigInt) {
        let (quotient, remainder) = CalcBigInt.divModMagnitude(limbs, divisor.limbs)
        return (
            CalcBigInt(negative: negative != divisor.negative, limbs: quotient),
            CalcBigInt(negative: negative, limbs: remainder)
        )
    }

    func shiftedLeft(_ count: Int) -> CalcBigInt {
        CalcBigInt(negative: negative, limbs: CalcBigInt.shiftLeftMagnitude(limbs, count))
    }

    func shiftedRight(_ count: Int) -> CalcBigInt {
        CalcBigInt(negative: negative, limbs: CalcBigInt.shiftRightMagnitude(limbs, count))
    }

    /// `self` to the power `exponent`.
    func power(_ exponent: Int) -> CalcBigInt {
        var result = CalcBigInt.one
        var base = self
        var remaining = exponent
        while remaining > 0 {
            if remaining & 1 == 1 {
                result = result * base
            }
            remaining >>= 1
            if remaining > 0 {
                base = base * base
            }
        }
        return result
    }

    /// Greatest common divisor of the magnitudes (binary GCD); `gcd(0, b) == |b|`.
    static func gcd(_ a: CalcBigInt, _ b: CalcBigInt) -> CalcBigInt {
        var u = a.limbs
        var v = b.limbs
        if u.isEmpty {
            return CalcBigInt(negative: false, limbs: v)
        }
        if v.isEmpty {
            return CalcBigInt(negative: false, limbs: u)
        }
        let shift = min(trailingZeros(u), trailingZeros(v))
        u = shiftRightMagnitude(u, trailingZeros(u))
        while !v.isEmpty {
            v = shiftRightMagnitude(v, trailingZeros(v))
            if compareMagnitude(u, v) > 0 {
                swap(&u, &v)
            }
            v = subMagnitude(v, u)
        }
        return CalcBigInt(negative: false, limbs: shiftLeftMagnitude(u, shift))
    }

    private static func trailingZeros(_ a: [UInt32]) -> Int {
        var count = 0
        for limb in a {
            if limb == 0 {
                count += 32
            } else {
                return count + limb.trailingZeroBitCount
            }
        }
        return count
    }

    /// The magnitude written in `radix`, lowercase, with a leading `-` when negative.
    func text(radix: Int = 10) -> String {
        if limbs.isEmpty {
            return "0"
        }
        let alphabet = Array("0123456789abcdefghijklmnopqrstuvwxyz")
        var digits: [Character] = []
        var rest = limbs
        while !rest.isEmpty {
            let (quotient, digit) = CalcBigInt.divModSmall(rest, UInt32(radix))
            digits.append(alphabet[Int(digit)])
            rest = quotient
        }
        return (negative ? "-" : "") + String(digits.reversed())
    }
}

extension CalcBigInt: Comparable {
    static func < (a: CalcBigInt, b: CalcBigInt) -> Bool {
        if a.negative != b.negative {
            return a.negative
        }
        let order = compareMagnitude(a.limbs, b.limbs)
        return a.negative ? order > 0 : order < 0
    }
}
