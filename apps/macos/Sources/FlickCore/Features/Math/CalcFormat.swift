import Foundation

/// fend's decimal formatting (`BigRat::format_as_decimal` and `format_nonrecurring`), rounding quirks included:
/// an exact fraction that ends in `base` prints every digit; anything else prints at most 10 places, rounded half
/// up, trailing zeros dropped unless a carry wrote them.
enum CalcFormat {
    /// The digits of `value` in `base`, and whether they are the whole value (false when cut or approximate).
    static func number(_ value: CalcReal, base: Int = 10) -> (text: String, complete: Bool) {
        let rat = value.approximated
        let allDigits = value.exact && !value.pi && terminates(rat.den, base: base)
        let negative = rat.isNegative
        let (integerPart, remainder) = rat.num.magnitude.quotientAndRemainder(dividingBy: rat.den)
        let integerText = integerPart.text(radix: base)
        let alphabet = Array("0123456789abcdefghijklmnopqrstuvwxyz")
        let bigBase = CalcBigInt(base)
        var current = remainder
        var index = 0
        var pendingZeros = 0
        var started = false
        var out = ""
        while true {
            if current.isZero {
                break
            }
            if !allDigits && index == 10 {
                let roundUp = !(current + current < rat.den)
                return finish(
                    out: out, started: started, negative: negative, integerPart: integerPart, integerText: integerText,
                    roundUp: roundUp, base: base, complete: false)
            }
            let scaled = current * bigBase
            var digit = 0
            var rest = scaled
            while !(rest < rat.den) {
                rest = rest - rat.den
                digit += 1
            }
            current = rest
            if digit == 0 {
                pendingZeros += 1
            } else {
                if !started {
                    started = true
                    out = integerText + "."
                }
                out += String(repeating: "0", count: pendingZeros)
                pendingZeros = 0
                out.append(alphabet[digit])
            }
            index += 1
        }
        return finish(
            out: out, started: started, negative: negative, integerPart: integerPart, integerText: integerText,
            roundUp: false, base: base, complete: value.exact && !value.pi)
    }

    private static func finish(
        out: String, started: Bool, negative: Bool, integerPart: CalcBigInt, integerText: String, roundUp: Bool,
        base: Int, complete: Bool
    ) -> (text: String, complete: Bool) {
        var text = out
        var showMinus = negative
        if !started {
            // No non-zero digit printed: the minus goes only with a non-zero integer part.
            text = integerText
            showMinus = negative && !integerPart.isZero
        }
        if roundUp {
            text = carry(text, base: base)
        }
        return ((showMinus ? "-" : "") + text, complete)
    }

    /// Adds one in the last place, carrying through nines (or the base's top digit) and skipping the point.
    private static func carry(_ text: String, base: Int) -> String {
        let alphabet = Array("0123456789abcdefghijklmnopqrstuvwxyz")
        var characters = Array(text)
        var index = characters.count - 1
        while index >= 0 {
            let character = characters[index]
            if character == "." {
                index -= 1
                continue
            }
            guard let digit = alphabet.firstIndex(of: character) else {
                characters.insert("1", at: index + 1)
                return String(characters)
            }
            if digit + 1 < base {
                characters[index] = alphabet[digit + 1]
                return String(characters)
            }
            characters[index] = "0"
            index -= 1
        }
        characters.insert("1", at: 0)
        return String(characters)
    }

    /// True when `den` has no prime factor that `base` lacks, so the expansion ends.
    static func terminates(_ den: CalcBigInt, base: Int) -> Bool {
        var rest = den
        let bigBase = CalcBigInt(base)
        while true {
            if rest == .one {
                return true
            }
            let common = CalcBigInt.gcd(rest, bigBase)
            if common == .one {
                return false
            }
            rest = rest.quotientAndRemainder(dividingBy: common).quotient
        }
    }
}
