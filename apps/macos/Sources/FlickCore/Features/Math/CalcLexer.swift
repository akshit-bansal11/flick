import Foundation

/// One token of a calculator expression.
enum CalcToken: Equatable {
    /// A number literal and the base it was written in (2, 8, 10 or 16).
    case number(CalcRat, radix: Int)
    /// A name: unit, constant, function or keyword.
    case word(String)
    /// One of `+ - * / ^ ( ) ! %`.
    case symbol(Character)
}

/// Splits an expression into tokens. Anything it does not read (a second decimal point, an unknown symbol) is a
/// syntax error, so the calculator shows nothing rather than a guess.
enum CalcLexer {
    private static let symbols: Set<Character> = ["+", "-", "*", "/", "^", "(", ")", "!", "%"]

    static func tokens(_ text: String) throws -> [CalcToken] {
        let characters = Array(text)
        var tokens: [CalcToken] = []
        var index = 0
        while index < characters.count {
            let character = characters[index]
            if character.isWhitespace {
                index += 1
            } else if character.isASCII && character.isNumber || character == "." {
                let (token, end) = try number(characters, from: index)
                tokens.append(token)
                index = end
                if index < characters.count, characters[index].isASCII && characters[index].isNumber
                    || characters[index] == "."
                {
                    throw CalcFailure.syntax
                }
            } else if isWordStart(character) {
                var end = index + 1
                while end < characters.count, isWordStart(characters[end]) || characters[end].isNumber {
                    end += 1
                }
                tokens.append(.word(String(characters[index..<end])))
                index = end
            } else if symbols.contains(character) {
                tokens.append(.symbol(character))
                index += 1
            } else {
                throw CalcFailure.syntax
            }
        }
        return tokens
    }

    private static func isWordStart(_ character: Character) -> Bool {
        character.isLetter || character == "_" || character == "\u{b0}"
    }

    private static func isDigit(_ character: Character, radix: Int) -> Bool {
        guard let value = character.hexDigitValue, character.isASCII else { return false }
        return value < radix
    }

    /// A number starting at `start`: `0x`, `0o` and `0b` integers, or decimals with an optional `e` exponent.
    private static func number(_ characters: [Character], from start: Int) throws -> (CalcToken, Int) {
        if characters[start] == "0", start + 1 < characters.count {
            let radix: Int? = ["x": 16, "o": 8, "b": 2][characters[start + 1]]
            if let radix, start + 2 < characters.count, isDigit(characters[start + 2], radix: radix) {
                var end = start + 2
                while end < characters.count, isDigit(characters[end], radix: radix) {
                    end += 1
                }
                guard let value = CalcBigInt(digits: Substring(String(characters[(start + 2)..<end])), radix: radix)
                else {
                    throw CalcFailure.syntax
                }
                return (.number(CalcRat(value), radix: radix), end)
            }
        }
        var end = start
        var whole = ""
        while end < characters.count, isDigit(characters[end], radix: 10) {
            whole.append(characters[end])
            end += 1
        }
        var fraction = ""
        if end < characters.count, characters[end] == "." {
            end += 1
            while end < characters.count, isDigit(characters[end], radix: 10) {
                fraction.append(characters[end])
                end += 1
            }
            if fraction.isEmpty {
                throw CalcFailure.syntax
            }
        }
        var exponent = 0
        if end < characters.count, characters[end] == "e" || characters[end] == "E" {
            var probe = end + 1
            var negative = false
            if probe < characters.count, characters[probe] == "+" || characters[probe] == "-" {
                negative = characters[probe] == "-"
                probe += 1
            }
            if probe < characters.count, isDigit(characters[probe], radix: 10) {
                var digits = ""
                while probe < characters.count, isDigit(characters[probe], radix: 10) {
                    digits.append(characters[probe])
                    probe += 1
                }
                guard let value = Int(digits), value <= 1000 else { throw CalcFailure.tooLarge }
                exponent = negative ? -value : value
                end = probe
            }
        }
        guard let mantissa = CalcBigInt(digits: Substring(whole + fraction), radix: 10) else {
            throw CalcFailure.syntax
        }
        let shift = exponent - fraction.count
        let ten = CalcBigInt(10).power(Swift.abs(shift))
        let value = shift >= 0 ? CalcRat(mantissa * ten) : CalcRat(mantissa, ten)
        return (.number(value, radix: 10), end)
    }
}
