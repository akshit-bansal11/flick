import Foundation

/// A function name waiting for its argument (`sqrt 16`, `sin(pi/2)`).
enum CalcFunction: String {
    case sqrt, abs, floor, ceil, round, sin, cos, tan, ln, log, log10, log2, exp
}

/// A value while evaluating: a number, its units, the base it was written in, and whether it is a percentage.
struct CalcValue {
    var number: CalcReal
    var units: [CalcUnitPower] = []
    /// Base of the left-most literal; fend prints in it.
    var radix = 10
    /// `5%`: only `5% of x` reads it.
    var percent = false
    /// Set for a bare function name.
    var function: CalcFunction?
}

/// The calculator: fend's grammar for the part it supports, with fend's numbers and formatting. Anything outside
/// that part is declined (no row), never answered differently from Windows.
enum CalcEval {
    /// Inputs longer than this are never math (`MAX_LEN` of calc.rs).
    private static let maxLength = 200
    /// fend's preview limit on the result, "approx. " included.
    private static let maxResult = 50
    private static let currencyWords: Set<String> = [
        "usd", "eur", "inr", "gbp", "jpy", "cad", "aud", "chf", "cny", "dollar", "dollars", "euro", "euros",
        "rupee", "rupees",
    ]

    /// The row text for `text`, or `nil` when it is not math, fails, echoes the input or is too long (calc.rs
    /// `evaluate`).
    static func evaluate(_ text: String) -> String? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard plausible(trimmed), !isCurrency(trimmed) else { return nil }
        guard let out = try? result(trimmed), !out.isEmpty, out != trimmed, !out.contains("\n") else { return nil }
        return out
    }

    private static func plausible(_ text: String) -> Bool {
        text.utf8.count <= maxLength && text.utf8.contains { (48...57).contains($0) }
            && text.contains { $0.isLetter || "+-*/^%()!".contains($0) }
    }

    private static func isCurrency(_ text: String) -> Bool {
        if text.contains(where: { "$\u{20ac}\u{20b9}\u{a3}\u{a5}".contains($0) }) {
            return true
        }
        return text.lowercased().split { !$0.isLetter }.contains { currencyWords.contains(String($0)) }
    }

    /// The display text without "approx. ".
    static func result(_ text: String) throws -> String {
        var parser = CalcParser(tokens: try CalcLexer.tokens(text))
        let (value, target) = try parser.parseInput()
        var shown = value
        var radix = value.radix
        var explicitBase = false
        switch target {
        case .none:
            break
        case .base(let base):
            guard value.units.isEmpty else { throw CalcFailure.unsupported }
            radix = base
            explicitBase = true
        case .units(let units):
            shown = try convert(value, to: units)
            radix = 10
        }
        guard radix == 10 || explicitBase else { throw CalcFailure.unsupported }
        guard !shown.percent, shown.function == nil else { throw CalcFailure.unsupported }
        let (digits, complete) = CalcFormat.number(shown.number, base: radix)
        let out = digits + CalcUnits.text(shown.units, valueIsOne: shown.number.isOne)
        guard out.utf8.count + (complete ? 0 : 8) <= maxResult else { throw CalcFailure.tooLarge }
        return out
    }

    // MARK: operations

    private static let sizeLimit = 20_000

    private static func checked(_ value: CalcValue) throws -> CalcValue {
        guard value.number.rat.bits <= sizeLimit else { throw CalcFailure.tooLarge }
        return value
    }

    private static func plain(_ value: CalcValue) throws -> CalcValue {
        guard !value.percent, value.function == nil else { throw CalcFailure.unsupported }
        return value
    }

    static func multiply(_ a: CalcValue, _ b: CalcValue) throws -> CalcValue {
        let left = try plain(a)
        let right = try plain(b)
        let units = try merge(left.units, right.units, sign: 1)
        return try checked(CalcValue(number: left.number * right.number, units: units, radix: left.radix))
    }

    static func divide(_ a: CalcValue, _ b: CalcValue) throws -> CalcValue {
        let left = try plain(a)
        let right = try plain(b)
        let units = try merge(left.units, right.units, sign: -1)
        return try checked(CalcValue(number: try left.number / right.number, units: units, radix: left.radix))
    }

    static func add(_ a: CalcValue, _ b: CalcValue, negate: Bool) throws -> CalcValue {
        let left = try plain(a)
        var right = try plain(b)
        if negate {
            right.number = -right.number
        }
        if left.units.isEmpty && right.units.isEmpty {
            return try checked(CalcValue(number: left.number + right.number, radix: left.radix))
        }
        guard !left.units.isEmpty, !right.units.isEmpty, !hasTemperature(left.units), !hasTemperature(right.units),
            let factor = CalcUnits.factor(from: right.units, to: left.units)
        else {
            throw CalcFailure.units
        }
        let moved = try right.number * CalcReal(factor.0) / CalcReal(factor.2)
        return try checked(CalcValue(number: left.number + moved, units: left.units, radix: left.radix))
    }

    static func power(_ a: CalcValue, _ b: CalcValue) throws -> CalcValue {
        let base = try plain(a)
        let exponent = try plain(b)
        guard exponent.units.isEmpty else { throw CalcFailure.units }
        var units: [CalcUnitPower] = []
        if !base.units.isEmpty {
            let rat = exponent.number.rat
            guard !exponent.number.pi, rat.isInteger, let n = rat.num.intValue, Swift.abs(n) <= 64 else {
                throw CalcFailure.unsupported
            }
            units = base.units.map { CalcUnitPower(unit: $0.unit, exponent: $0.exponent * n) }.filter {
                $0.exponent != 0
            }
        }
        return try checked(
            CalcValue(number: try base.number.power(exponent.number), units: units, radix: base.radix))
    }

    static func negate(_ a: CalcValue) throws -> CalcValue {
        var value = try plain(a)
        value.number = -value.number
        return value
    }

    /// `p% of x`.
    static func percentOf(_ a: CalcValue, _ b: CalcValue) throws -> CalcValue {
        guard a.percent, a.units.isEmpty else { throw CalcFailure.unsupported }
        var share = a
        share.percent = false
        return try multiply(share, b)
    }

    static func percent(_ a: CalcValue) throws -> CalcValue {
        var value = try plain(a)
        guard value.units.isEmpty else { throw CalcFailure.unsupported }
        value.number = try value.number / CalcReal(100)
        value.percent = true
        return value
    }

    static func factorial(_ a: CalcValue) throws -> CalcValue {
        var value = try plain(a)
        guard value.units.isEmpty else { throw CalcFailure.units }
        value.number = try value.number.factorial()
        return value
    }

    static func apply(_ function: CalcFunction, _ argument: CalcValue) throws -> CalcValue {
        let value = try plain(argument)
        var number = value.number
        if [.sin, .cos, .tan].contains(function), value.units.count == 1, value.units[0].exponent == 1,
            value.units[0].unit.dims == ["degree": 1]
        {
            // Degrees inside trig become a multiple of pi, so sin(30°) uses the exact table.
            let turns = number.approximated * value.units[0].unit.scale / CalcRat(180)
            number = CalcReal(turns, pi: true, exact: number.exact)
        } else if !value.units.isEmpty {
            throw CalcFailure.units
        }
        let result: CalcReal
        switch function {
        case .sqrt: result = try number.power(CalcReal(CalcRat(1, 2)))
        case .abs: result = number.abs()
        case .floor: result = try number.rounded(.down)
        case .ceil: result = try number.rounded(.up)
        case .round: result = try number.rounded(.toNearestOrAwayFromZero)
        case .sin: result = try number.sin()
        case .cos: result = try number.cos()
        case .tan: result = try number.tan()
        case .ln: result = try number.ln()
        case .log, .log10: result = try number.log10()
        case .log2: result = try number.log2()
        case .exp: result = try number.exp()
        }
        return try checked(CalcValue(number: result, radix: value.radix))
    }

    private static func hasTemperature(_ units: [CalcUnitPower]) -> Bool {
        units.contains { $0.unit.dims["celsius"] != nil || $0.unit.dims["fahrenheit"] != nil }
    }

    /// Multiplies unit lists: equal units add exponents. Two different units of one dimension (m and cm) are
    /// declined, since fend's simplification of those is not ported.
    private static func merge(_ a: [CalcUnitPower], _ b: [CalcUnitPower], sign: Int) throws -> [CalcUnitPower] {
        var out = a
        for factor in b {
            let exponent = factor.exponent * sign
            if let index = out.firstIndex(where: { $0.unit == factor.unit }) {
                out[index].exponent += exponent
            } else {
                out.append(CalcUnitPower(unit: factor.unit, exponent: exponent))
            }
        }
        out = out.filter { $0.exponent != 0 }
        for (index, first) in out.enumerated() {
            let dims = Set(first.unit.dims.keys)
            if out[(index + 1)...].contains(where: { !dims.isDisjoint(with: $0.unit.dims.keys) }) {
                throw CalcFailure.unsupported
            }
        }
        return out
    }

    /// fend's conversion: `(v * scale1 + offset) / scale2`.
    private static func convert(_ value: CalcValue, to target: CalcValue) throws -> CalcValue {
        guard !value.percent, !value.units.isEmpty, !target.units.isEmpty, target.number.isOne,
            let factor = CalcUnits.factor(from: value.units, to: target.units)
        else {
            throw CalcFailure.units
        }
        let number = try (value.number * CalcReal(factor.0) + CalcReal(factor.1)) / CalcReal(factor.2)
        return CalcValue(number: number, units: target.units)
    }
}

/// What follows `to`, `in` or `as`.
enum CalcTarget {
    case none
    case base(Int)
    case units(CalcValue)
}

/// Recursive descent over fend's precedence, loosest first: conversion, `+ -`, `of`, `* /`, unary minus,
/// juxtaposition (`2 kg`, `sqrt 16`), `^`, postfix `!` and `%`.
struct CalcParser {
    let tokens: [CalcToken]
    var index = 0

    private static let keywords: Set<String> = ["to", "in", "as", "of"]
    private static let bases: [String: Int] = [
        "hex": 16, "hexadecimal": 16, "binary": 2, "octal": 8, "decimal": 10,
    ]

    init(tokens: [CalcToken]) {
        self.tokens = tokens
    }

    private var next: CalcToken? { index < tokens.count ? tokens[index] : nil }

    private mutating func take(_ symbol: Character) -> Bool {
        guard next == .symbol(symbol) else { return false }
        index += 1
        return true
    }

    private mutating func takeWord(_ words: Set<String>) -> Bool {
        guard case .word(let word) = next, words.contains(word) else { return false }
        index += 1
        return true
    }

    mutating func parseInput() throws -> (CalcValue, CalcTarget) {
        let value = try parseAdditive()
        var target = CalcTarget.none
        if takeWord(["to", "in", "as"]) {
            target = try parseTarget()
        }
        guard next == nil else { throw CalcFailure.syntax }
        return (value, target)
    }

    private mutating func parseTarget() throws -> CalcTarget {
        if case .word(let word) = next, let base = CalcParser.bases[word] {
            index += 1
            return .base(base)
        }
        if takeWord(["base"]) {
            guard case .number(let rat, _) = next, rat.isInteger, let base = rat.num.intValue, (2...36).contains(base)
            else {
                throw CalcFailure.syntax
            }
            index += 1
            return .base(base)
        }
        return .units(try parseAdditive())
    }

    private mutating func parseAdditive() throws -> CalcValue {
        var value = try parseOf()
        while true {
            if take("+") {
                value = try CalcEval.add(value, try parseOf(), negate: false)
            } else if take("-") {
                value = try CalcEval.add(value, try parseOf(), negate: true)
            } else {
                return value
            }
        }
    }

    private mutating func parseOf() throws -> CalcValue {
        let value = try parseMultiplicative()
        if takeWord(["of"]) {
            return try CalcEval.percentOf(value, try parseMultiplicative())
        }
        return value
    }

    private mutating func parseMultiplicative() throws -> CalcValue {
        var value = try parseUnary()
        while true {
            if take("*") {
                value = try CalcEval.multiply(value, try parseUnary())
            } else if take("/") {
                value = try CalcEval.divide(value, try parseUnary())
            } else {
                return value
            }
        }
    }

    private mutating func parseUnary() throws -> CalcValue {
        if take("-") {
            return try CalcEval.negate(try parseUnary())
        }
        if take("+") {
            return try parseUnary()
        }
        return try parseJuxtaposition()
    }

    private var startsOperand: Bool {
        switch next {
        case .number: return true
        case .symbol(let symbol): return symbol == "("
        case .word(let word): return !CalcParser.keywords.contains(word)
        case nil: return false
        }
    }

    private mutating func parseJuxtaposition() throws -> CalcValue {
        var value = try parseApplied()
        while startsOperand {
            value = try CalcEval.multiply(value, try parseApplied())
        }
        return value
    }

    /// A power, or a function name applied to the operand after it.
    private mutating func parseApplied() throws -> CalcValue {
        let value = try parsePower()
        guard let function = value.function else { return value }
        guard startsOperand else { throw CalcFailure.syntax }
        return try CalcEval.apply(function, try parseApplied())
    }

    private mutating func parsePower() throws -> CalcValue {
        let base = try parsePostfix()
        guard take("^") else { return base }
        return try CalcEval.power(base, try parseExponent())
    }

    private mutating func parseExponent() throws -> CalcValue {
        if take("-") {
            return try CalcEval.negate(try parseExponent())
        }
        if take("+") {
            return try parseExponent()
        }
        return try parsePower()
    }

    private mutating func parsePostfix() throws -> CalcValue {
        var value = try parsePrimary()
        while true {
            if take("!") {
                value = try CalcEval.factorial(value)
            } else if take("%") {
                value = try CalcEval.percent(value)
            } else {
                return value
            }
        }
    }

    private mutating func parsePrimary() throws -> CalcValue {
        guard let token = next else { throw CalcFailure.syntax }
        index += 1
        switch token {
        case .number(let rat, let radix):
            return CalcValue(number: CalcReal(rat), radix: radix)
        case .symbol("("):
            let value = try parseAdditive()
            guard take(")") else { throw CalcFailure.syntax }
            return value
        case .symbol:
            throw CalcFailure.syntax
        case .word(let word):
            return try CalcParser.named(word)
        }
    }

    private static func named(_ word: String) throws -> CalcValue {
        if keywords.contains(word) {
            throw CalcFailure.syntax
        }
        if word == "pi" {
            return CalcValue(number: CalcReal(.one, pi: true))
        }
        if word == "e" {
            return CalcValue(number: CalcReal.euler)
        }
        if let function = CalcFunction(rawValue: word) {
            return CalcValue(number: CalcReal(1), function: function)
        }
        guard let unit = CalcUnits.lookup(word) else { throw CalcFailure.unknown(word) }
        return CalcValue(number: CalcReal(1), units: [CalcUnitPower(unit: unit, exponent: 1)])
    }
}
