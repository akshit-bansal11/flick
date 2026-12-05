import Foundation

/// Why an expression has no answer. The calculator shows nothing in every case, so the cases only help tests.
enum CalcFailure: Error, Equatable {
    /// Not something this evaluator reads.
    case syntax
    /// An identifier it does not know.
    case unknown(String)
    /// Division by zero.
    case divideByZero
    /// Outside a function's domain, or a negative number's even root.
    case domain
    /// Units that do not convert, or a unit where none is allowed.
    case units
    /// A result too large to show (fend would run out of time or exceed 50 characters).
    case tooLarge
    /// Valid, but this port does not do it; never a guess.
    case unsupported
}

/// A reduced fraction with a positive denominator.
struct CalcRat: Equatable, Sendable {
    let num: CalcBigInt
    let den: CalcBigInt

    static let zero = CalcRat(CalcBigInt.zero)
    static let one = CalcRat(CalcBigInt.one)

    init(_ integer: CalcBigInt) {
        num = integer
        den = .one
    }

    init(_ integer: Int) {
        self.init(CalcBigInt(integer))
    }

    /// `num / den` reduced; `den` is not zero.
    init(_ numerator: CalcBigInt, _ denominator: CalcBigInt) {
        let divisor = CalcBigInt.gcd(numerator, denominator)
        var top = numerator.quotientAndRemainder(dividingBy: divisor).quotient
        var bottom = denominator.quotientAndRemainder(dividingBy: divisor).quotient
        if bottom.negative {
            top = -top
            bottom = -bottom
        }
        num = top
        den = bottom
    }

    init(_ numerator: Int, _ denominator: Int) {
        self.init(CalcBigInt(numerator), CalcBigInt(denominator))
    }

    var isZero: Bool { num.isZero }
    var isNegative: Bool { num.negative }
    var isInteger: Bool { den == .one }

    static func + (a: CalcRat, b: CalcRat) -> CalcRat {
        if a.den == b.den {
            return CalcRat(a.num + b.num, a.den)
        }
        return CalcRat(a.num * b.den + b.num * a.den, a.den * b.den)
    }

    static prefix func - (a: CalcRat) -> CalcRat {
        CalcRat(-a.num, a.den)
    }

    static func - (a: CalcRat, b: CalcRat) -> CalcRat {
        a + -b
    }

    static func * (a: CalcRat, b: CalcRat) -> CalcRat {
        CalcRat(a.num * b.num, a.den * b.den)
    }

    /// `a / b`; `b` is not zero.
    static func / (a: CalcRat, b: CalcRat) -> CalcRat {
        CalcRat(a.num * b.den, a.den * b.num)
    }

    static func < (a: CalcRat, b: CalcRat) -> Bool {
        a.num * b.den < b.num * a.den
    }

    var magnitude: CalcRat { CalcRat(num.magnitude, den) }

    /// Rough size in bits, to refuse work fend would never finish.
    var bits: Int { num.bitWidth + den.bitWidth }

    /// fend's `into_f64`.
    var asDouble: Double {
        num.isZero ? 0 : num.asDouble / den.asDouble
    }

    /// fend's `from_f64`: `i = trunc(|f| * 2^64)` as a u128, then `(low + high * (2^64 - 1)) / (2^64 - 1)`.
    init(fendDouble value: Double) {
        let scaled = CalcBigInt(truncating: Swift.abs(value) * 18_446_744_073_709_551_616.0)
        let high = scaled.shiftedRight(64)
        let low = scaled - high.shiftedLeft(64)
        let maxWord = CalcBigInt(UInt64.max)
        let numerator = low + high * maxWord
        self.init(value < 0 ? -numerator : numerator, maxWord)
    }

    /// Integer power, `exponent >= 0`.
    func power(_ exponent: Int) -> CalcRat {
        CalcRat(num.power(exponent), den.power(exponent))
    }

    /// Integer power of a non-zero fraction, any sign.
    func signedPower(_ exponent: Int) -> CalcRat {
        exponent >= 0 ? power(exponent) : CalcRat(den.power(-exponent), num.power(-exponent))
    }
}

/// A real number as fend keeps it: an exact fraction, optionally times pi, and whether it is still exact.
struct CalcReal: Equatable, Sendable {
    /// The fraction (the factor of pi when `pi` is set).
    var rat: CalcRat
    /// True when the value is `rat * pi`.
    var pi = false
    /// False once anything approximate went in.
    var exact = true

    static let largestBits = 6000

    init(_ rat: CalcRat, pi: Bool = false, exact: Bool = true) {
        self.rat = rat
        self.pi = pi
        self.exact = exact
    }

    init(_ integer: Int) {
        self.init(CalcRat(integer))
    }

    /// Pi to 50 decimals, for approximating pi multiples.
    static let piRat = CalcRat(
        CalcBigInt(digits: "314159265358979323846264338327950288419716939937510", radix: 10) ?? .zero,
        CalcBigInt(10).power(50))
    /// fend's `e`: `approx. 2718281828459045235/1000000000000000000`.
    static let euler = CalcReal(
        CalcRat(CalcBigInt(digits: "2718281828459045235", radix: 10) ?? .zero, CalcBigInt(10).power(18)),
        exact: false)

    /// The plain fraction: pi multiples approximated.
    var approximated: CalcRat { pi ? rat * CalcReal.piRat : rat }

    var isZero: Bool { rat.isZero }
    var isNegative: Bool { rat.isNegative }

    /// True when exactly 1 (fend's `equals_int(1)`).
    var isOne: Bool { !pi && rat == .one }

    static func + (a: CalcReal, b: CalcReal) -> CalcReal {
        if a.pi == b.pi {
            return CalcReal(a.rat + b.rat, pi: a.pi, exact: a.exact && b.exact)
        }
        return CalcReal(a.approximated + b.approximated, exact: false)
    }

    static prefix func - (a: CalcReal) -> CalcReal {
        CalcReal(-a.rat, pi: a.pi, exact: a.exact)
    }

    static func - (a: CalcReal, b: CalcReal) -> CalcReal {
        a + -b
    }

    static func * (a: CalcReal, b: CalcReal) -> CalcReal {
        if a.pi && b.pi {
            return CalcReal(a.approximated * b.approximated, exact: false)
        }
        return CalcReal(a.rat * b.rat, pi: a.pi || b.pi, exact: a.exact && b.exact)
    }

    static func / (a: CalcReal, b: CalcReal) throws -> CalcReal {
        guard !b.isZero else { throw CalcFailure.divideByZero }
        if b.pi {
            return CalcReal(a.approximated / b.approximated, exact: false)
        }
        return CalcReal(a.rat / b.rat, pi: a.pi, exact: a.exact && b.exact)
    }

    /// fend's `Real::pow` and `BigRat::pow`.
    func power(_ exponent: CalcReal) throws -> CalcReal {
        if !exponent.pi && exponent.rat == .one {
            return self
        }
        if !pi && rat == .one {
            return CalcReal(.one, exact: exact)
        }
        let base = approximated
        let power = exponent.approximated
        let combinedExact = exact && exponent.exact && !pi && !exponent.pi
        let result = try CalcReal.ratPower(base, power)
        return CalcReal(result.value, exact: combinedExact && result.exact)
    }

    private static func ratPower(_ base: CalcRat, _ exponent: CalcRat) throws -> (value: CalcRat, exact: Bool) {
        if !base.isZero && base.isNegative && !exponent.isInteger {
            throw CalcFailure.domain
        }
        if exponent.isNegative {
            let inverse = try ratPower(base, -exponent)
            guard !inverse.value.isZero else { throw CalcFailure.divideByZero }
            return (CalcRat.one / inverse.value, inverse.exact)
        }
        if base.isZero && exponent.isZero {
            throw CalcFailure.domain
        }
        guard let n = exponent.num.intValue, n <= 100_000, base.bits * max(n, 1) <= largestBits else {
            throw CalcFailure.tooLarge
        }
        let raised = base.power(n)
        if exponent.isInteger {
            return (raised, true)
        }
        guard let root = exponent.den.intValue, root <= 64 else { throw CalcFailure.tooLarge }
        return rootN(raised, root)
    }

    /// fend's `BigRat::root_n` for a non-negative fraction.
    private static func rootN(_ value: CalcRat, _ n: Int) -> (value: CalcRat, exact: Bool) {
        if value.isZero || n == 1 {
            return (value, true)
        }
        let numRoot = floorRoot(value.num, n)
        let denRoot = floorRoot(value.den, n)
        let numExact = numRoot.power(n) == value.num
        let denExact = denRoot.power(n) == value.den
        if numExact && denExact {
            return (CalcRat(numRoot, denRoot), true)
        }
        let top = numExact ? CalcRat(numRoot) : iterRoot(CalcRat(numRoot), CalcRat(value.num), n)
        let bottom = denExact ? CalcRat(denRoot) : iterRoot(CalcRat(denRoot), CalcRat(value.den), n)
        return (top / bottom, false)
    }

    /// The largest integer whose `n`-th power is at most `value` (`value > 0`).
    private static func floorRoot(_ value: CalcBigInt, _ n: Int) -> CalcBigInt {
        var low = CalcBigInt.zero
        var high = CalcBigInt.one.shiftedLeft(value.bitWidth / n + 1)
        while low < high {
            let middle = (low + high + .one).shiftedRight(1)
            if middle.power(n) <= value {
                low = middle
            } else {
                high = middle - .one
            }
        }
        return low
    }

    /// fend's `iter_root_n`: 50 bisection steps between `low` and `low + 1`.
    private static func iterRoot(_ start: CalcRat, _ value: CalcRat, _ n: Int) -> CalcRat {
        var low = start
        var high = start + .one
        let two = CalcRat(2)
        for _ in 0..<50 {
            let guess = (low + high) / two
            if guess.power(n) < value {
                low = guess
            } else {
                high = guess
            }
        }
        return (low + high) / two
    }

    // MARK: functions (fend's `Real` and `BigRat`)

    private static func fromDouble(_ value: Double) throws -> CalcRat {
        guard value.isFinite else { throw CalcFailure.domain }
        return CalcRat(fendDouble: value)
    }

    func sin() throws -> CalcReal {
        if pi {
            if rat.isNegative {
                let mirrored = try CalcReal(-rat, pi: true, exact: exact).sin()
                return -mirrored
            }
            if let sixths = sixths {
                switch sixths % 12 {
                case 0, 6: return CalcReal(.zero, exact: exact)
                case 1, 5: return CalcReal(CalcRat(1, 2), exact: exact)
                case 3: return CalcReal(.one, exact: exact)
                case 7, 11: return CalcReal(CalcRat(-1, 2), exact: exact)
                case 9: return CalcReal(CalcRat(-1), exact: exact)
                default: break
                }
            }
        }
        let value = approximated
        if value.isZero {
            return CalcReal(.zero, exact: exact)
        }
        return CalcReal(try CalcReal.fromDouble(Foundation.sin(value.asDouble)), exact: false)
    }

    func cos() throws -> CalcReal {
        if pi {
            if rat.isNegative {
                return try CalcReal(-rat, pi: true, exact: exact).cos()
            }
            if let sixths = sixths {
                switch sixths % 12 {
                case 0: return CalcReal(.one, exact: exact)
                case 2, 10: return CalcReal(CalcRat(1, 2), exact: exact)
                case 3, 9: return CalcReal(.zero, exact: exact)
                case 4, 8: return CalcReal(CalcRat(-1, 2), exact: exact)
                case 6: return CalcReal(CalcRat(-1), exact: exact)
                default: break
                }
            }
        }
        let value = approximated
        if value.isZero {
            return CalcReal(.one, exact: exact)
        }
        return CalcReal(try CalcReal.fromDouble(Foundation.cos(value.asDouble)), exact: false)
    }

    func tan() throws -> CalcReal {
        try sin() / cos()
    }

    /// `6 * rat` when it is a whole number that fits, for the exact table of sin and cos at multiples of pi/6.
    private var sixths: Int? {
        let scaled = rat * CalcRat(6)
        guard scaled.isInteger else { return nil }
        return scaled.num.intValue
    }

    /// fend's `BigRat::log2`: `from_f64(log2(num) - log2(den))`.
    private static func log2Rat(_ value: CalcRat) throws -> CalcRat {
        guard !value.isNegative, !value.isZero else { throw CalcFailure.domain }
        return try fromDouble(log2Big(value.num) - log2Big(value.den))
    }

    /// fend's `BigUint::log2`.
    private static func log2Big(_ value: CalcBigInt) -> Double {
        let bits = value.bitWidth
        var fraction = value.shiftedLeft(1)
        var divisor = CalcBigInt.one.shiftedLeft(bits)
        while fraction.bitWidth > 1023 || divisor.bitWidth > 1023 {
            fraction = fraction.shiftedRight(1)
            divisor = divisor.shiftedRight(1)
        }
        return Double(bits - 1) + Foundation.log2(fraction.asDouble / divisor.asDouble)
    }

    func ln() throws -> CalcReal {
        let value = approximated
        if value == .one {
            return CalcReal(.zero, exact: exact)
        }
        let log2E = try CalcReal.fromDouble(1.4426950408889634)
        return CalcReal(try CalcReal.log2Rat(value) / log2E, exact: false)
    }

    func log2() throws -> CalcReal {
        CalcReal(try CalcReal.log2Rat(approximated), exact: false)
    }

    func log10() throws -> CalcReal {
        let log2Of10 = try CalcReal.fromDouble(3.321928094887362)
        return CalcReal(try CalcReal.log2Rat(approximated) / log2Of10, exact: false)
    }

    /// `e^self`, as fend defines `exp`.
    func exp() throws -> CalcReal {
        try CalcReal.euler.power(self)
    }

    /// floor, ceil and round through a double, as fend does.
    func rounded(_ rule: FloatingPointRoundingRule) throws -> CalcReal {
        CalcReal(try CalcReal.fromDouble(approximated.asDouble.rounded(rule)), exact: exact)
    }

    func abs() -> CalcReal {
        CalcReal(rat.magnitude, pi: pi, exact: exact)
    }

    /// `n!` for a whole `n >= 0`.
    func factorial() throws -> CalcReal {
        let value = approximated
        guard value.isInteger, !value.isNegative else { throw CalcFailure.domain }
        guard let n = value.num.intValue, n <= 60 else { throw CalcFailure.tooLarge }
        var result = CalcBigInt.one
        var factor = 2
        while factor <= n {
            result = result * CalcBigInt(factor)
            factor += 1
        }
        return CalcReal(CalcRat(result), exact: exact && !pi)
    }
}
