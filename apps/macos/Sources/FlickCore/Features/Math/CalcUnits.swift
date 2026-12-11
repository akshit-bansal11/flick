import Foundation

/// A named unit as fend keeps it: the prefix and names it prints, and its size in base units.
struct CalcUnit: Equatable, Sendable {
    /// `k`, `kilo` or empty.
    var prefix: String
    /// Name printed for a value of exactly 1.
    var singular: String
    /// Name printed otherwise.
    var plural: String
    /// Size in base units, prefix included.
    var scale: CalcRat
    /// Exponent of each base unit (`second`, `meter`, `kilogram`, `kelvin`, `celsius`, `fahrenheit`, `bit`,
    /// `degree`).
    var dims: [String: Int]

    /// fend's `print_with_space`: a space before alphabetic names and `°C`, none before `°`.
    var printWithSpace: Bool {
        if singular == "\u{b0}" {
            return false
        }
        guard let first = singular.unicodeScalars.first else { return true }
        return first.properties.isAlphabetic || first == "\u{b0}"
    }
}

/// A unit raised to a whole power, one factor of a value's unit.
struct CalcUnitPower: Equatable, Sendable {
    var unit: CalcUnit
    var exponent: Int
}

/// The unit table: the part of fend's `units/builtin.rs` this port reads, with fend's lookup rules (whole name
/// first, then the first prefix split, then the same ignoring case).
enum CalcUnits {
    private enum Rule: Sendable {
        case none
        /// `l@`: takes long prefixes such as `kilo`.
        case long
        /// `s@`: takes short prefixes such as `k`.
        case short
        /// `lp@`: is a long prefix.
        case longPrefix
        /// `sp@`: is a short prefix.
        case shortPrefix
    }

    private enum Definition: Sendable {
        /// A base unit of its own.
        case base(String)
        /// `factor` times a product of other units.
        case scaled(CalcRat, [(String, Int)])
        /// `=name`: stands for that unit.
        case alias(String)
    }

    private struct Entry: Sendable {
        let singular: String
        let plural: String
        let rule: Rule
        let definition: Definition
    }

    private static func entry(_ singular: String, _ plural: String, _ rule: Rule, _ definition: Definition) -> Entry {
        Entry(singular: singular, plural: plural.isEmpty ? singular : plural, rule: rule, definition: definition)
    }

    private static func of(_ factor: CalcRat, _ name: String, _ power: Int = 1) -> Definition {
        .scaled(factor, [(name, power)])
    }

    private static func of(_ name: String) -> Definition {
        .scaled(.one, [(name, 1)])
    }

    private static func ten(_ power: Int) -> CalcRat {
        power >= 0 ? CalcRat(CalcBigInt(10).power(power)) : CalcRat(.one, CalcBigInt(10).power(-power))
    }

    private static func two(_ power: Int) -> CalcRat {
        CalcRat(CalcBigInt.one.shiftedLeft(power))
    }

    /// Entries in fend's order; the first whose singular or plural matches wins.
    private static let entries: [Entry] = [
        entry("second", "seconds", .long, .base("second")),
        entry("meter", "meters", .long, .base("meter")),
        entry("kilogram", "kilograms", .long, .base("kilogram")),
        entry("kelvin", "", .long, .base("kelvin")),
        entry("s", "", .short, of("second")),
        entry("metre", "metres", .long, of("meter")),
        entry("m", "", .short, of("meter")),
        entry("gram", "grams", .long, of(CalcRat(1, 1000), "kilogram")),
        entry("g", "", .short, of("gram")),
        entry("K", "", .short, of("kelvin")),
        entry("\u{b0}K", "", .none, .alias("K")),
        entry("celsius", "", .long, .base("celsius")),
        entry("\u{b0}C", "", .none, of("celsius")),
        entry("oC", "", .none, .alias("\u{b0}C")),
        entry("rankine", "", .long, of(CalcRat(5, 9), "K")),
        entry("\u{b0}R", "", .none, of("rankine")),
        entry("fahrenheit", "", .long, .base("fahrenheit")),
        entry("\u{b0}F", "", .none, of("fahrenheit")),
        entry("oF", "", .none, .alias("\u{b0}F")),
        entry("bit", "bits", .long, .base("bit")),
        entry("byte", "bytes", .long, of(CalcRat(8), "bits")),
        entry("b", "", .short, of("bit")),
        entry("B", "", .short, of("byte")),
        entry("octet", "octets", .long, of(CalcRat(8), "bits")),
        entry("yotta", "", .longPrefix, .scaled(ten(24), [])),
        entry("zetta", "", .longPrefix, .scaled(ten(21), [])),
        entry("exa", "", .longPrefix, .scaled(ten(18), [])),
        entry("peta", "", .longPrefix, .scaled(ten(15), [])),
        entry("tera", "", .longPrefix, .scaled(ten(12), [])),
        entry("giga", "", .longPrefix, .scaled(ten(9), [])),
        entry("mega", "", .longPrefix, .scaled(ten(6), [])),
        entry("kilo", "", .longPrefix, .scaled(ten(3), [])),
        entry("hecto", "", .longPrefix, .scaled(ten(2), [])),
        entry("deca", "", .longPrefix, .scaled(ten(1), [])),
        entry("deci", "", .longPrefix, .scaled(ten(-1), [])),
        entry("centi", "", .longPrefix, .scaled(ten(-2), [])),
        entry("milli", "", .longPrefix, .scaled(ten(-3), [])),
        entry("micro", "", .longPrefix, .scaled(ten(-6), [])),
        entry("nano", "", .longPrefix, .scaled(ten(-9), [])),
        entry("pico", "", .longPrefix, .scaled(ten(-12), [])),
        entry("kibi", "", .longPrefix, .scaled(two(10), [])),
        entry("mebi", "", .longPrefix, .scaled(two(20), [])),
        entry("gibi", "", .longPrefix, .scaled(two(30), [])),
        entry("tebi", "", .longPrefix, .scaled(two(40), [])),
        entry("degree", "degrees", .long, .base("degree")),
        entry("deg", "degs", .long, of("degree")),
        entry("\u{b0}", "", .none, of("degree")),
        entry("sec", "secs", .short, of("second")),
        entry("minute", "minutes", .long, of(CalcRat(60), "seconds")),
        entry("min", "mins", .short, of("minute")),
        entry("hour", "hours", .long, of(CalcRat(60), "minutes")),
        entry("hr", "hrs", .short, of("hour")),
        entry("h", "h", .short, of("hour")),
        entry("day", "days", .long, of(CalcRat(24), "hours")),
        entry("d", "", .short, of("day")),
        entry("week", "weeks", .long, of(CalcRat(7), "days")),
        entry("wk", "", .short, of("week")),
        entry("fortnight", "fortnights", .long, of(CalcRat(14), "day")),
        entry("cc", "", .none, of(.one, "cm", 3)),
        entry("liter", "liters", .long, of(CalcRat(1000), "cc")),
        entry("litre", "litres", .none, of("liter")),
        entry("l", "", .short, of("liter")),
        entry("L", "", .short, of("liter")),
        entry("inch", "inches", .none, of(CalcRat(254, 100), "cm")),
        entry("foot", "feet", .long, of(CalcRat(12), "inch")),
        entry("yard", "yards", .long, of(CalcRat(3), "ft")),
        entry("mile", "miles", .long, of(CalcRat(5280), "ft")),
        entry("gallon", "gallons", .none, of(CalcRat(231), "inch", 3)),
        entry("quart", "quarts", .none, of(CalcRat(1, 4), "gallon")),
        entry("pint", "pints", .none, of(CalcRat(1, 2), "quart")),
        entry("cup", "cups", .none, of(CalcRat(1, 2), "pint")),
        entry("fluid_ounce", "", .none, of(CalcRat(1, 16), "pint")),
        entry("tablespoon", "tablespoons", .none, of(CalcRat(1, 2), "floz")),
        entry("teaspoon", "teaspoons", .none, of(CalcRat(1, 3), "tablespoon")),
        entry("floz", "", .none, of("fluid_ounce")),
        entry("tbsp", "", .none, of("tablespoon")),
        entry("tsp", "", .none, of("teaspoon")),
        entry("pound", "pounds", .none, of(CalcRat(45_359_237, 100_000_000), "kg")),
        entry("lb", "lbs", .none, of("pound")),
        entry("ounce", "ounces", .none, of(CalcRat(1, 16), "pound")),
        entry("oz", "", .none, of("ounce")),
        entry("stone", "stones", .none, of(CalcRat(14), "pounds")),
        entry("st", "", .none, of("stone")),
        entry("tonne", "tonnes", .long, of(CalcRat(1000), "kg")),
        entry("t", "", .none, of("tonne")),
        entry("yd", "", .none, of("yard")),
        entry("ft", "", .none, of("foot")),
        entry("mph", "", .none, .scaled(.one, [("mile", 1), ("hr", -1)])),
        entry("kph", "", .none, .scaled(.one, [("km", 1), ("hr", -1)])),
        entry("kmh", "", .none, .scaled(.one, [("km", 1), ("hr", -1)])),
        entry("mi", "", .none, of("mile")),
        entry("nautical_mile", "nautical_miles", .none, of(CalcRat(1852), "m")),
        entry("knot", "knots", .none, .scaled(.one, [("nautical_mile", 1), ("hr", -1)])),
        entry("NM", "", .none, of("nautical_mile")),
    ]

    private static let shortPrefixes: [(String, CalcRat)] = [
        ("Ki", two(10)), ("Mi", two(20)), ("Gi", two(30)), ("Ti", two(40)), ("Y", ten(24)), ("Z", ten(21)),
        ("E", ten(18)), ("P", ten(15)), ("T", ten(12)), ("G", ten(9)), ("M", ten(6)), ("k", ten(3)), ("h", ten(2)),
        ("da", ten(1)), ("d", ten(-1)), ("c", ten(-2)), ("m", ten(-3)), ("u", ten(-6)), ("\u{b5}", ten(-6)),
        ("\u{3bc}", ten(-6)), ("n", ten(-9)), ("p", ten(-12)),
    ]

    /// The unit `name` stands for, or `nil` when fend would not know it (or this port lacks it).
    static func lookup(_ name: String) -> CalcUnit? {
        for caseSensitive in [true, false] {
            switch lookup(name, caseSensitive: caseSensitive) {
            case .found(let unit): return unit
            case .refused: return nil
            case .missing: continue
            }
        }
        return nil
    }

    private enum Lookup {
        case found(CalcUnit)
        case missing
        case refused
    }

    private static func matches(_ entry: String, _ name: String, _ caseSensitive: Bool) -> Bool {
        entry == name || (!caseSensitive && entry.lowercased() == name.lowercased())
    }

    private static func lookup(_ name: String, caseSensitive: Bool) -> Lookup {
        if name == "C" || name == "F" {
            return resolve(entries.first { $0.singular == "\u{b0}" + name }).map { .found($0) } ?? .missing
        }
        if let whole = find(name, caseSensitive) {
            return resolve(whole).map { .found($0) } ?? .refused
        }
        guard !name.isEmpty else { return .missing }
        var split = name.index(after: name.startIndex)
        while split < name.endIndex {
            let head = String(name[..<split])
            let tail = String(name[split...])
            split = name.index(after: split)
            let prefix: (name: String, value: CalcRat, rule: Rule)
            if let short = shortPrefixes.first(where: { matches($0.0, head, caseSensitive) }) {
                prefix = (short.0, short.1, .shortPrefix)
            } else if let entry = find(head, caseSensitive), let unit = resolve(entry) {
                prefix = (entry.singular, unit.scale, entry.rule)
            } else {
                continue
            }
            guard let rest = find(tail, caseSensitive) else { continue }
            let long = prefix.rule == .longPrefix && rest.rule == .long
            let short = prefix.rule == .shortPrefix && rest.rule == .short
            // fend stops at the first split where both parts are units; a wrong pairing is "not found".
            guard long || short, let unit = resolve(rest) else { return .missing }
            return .found(
                CalcUnit(
                    prefix: prefix.name, singular: rest.singular, plural: rest.plural,
                    scale: prefix.value * unit.scale, dims: unit.dims))
        }
        return .missing
    }

    private static func find(_ name: String, _ caseSensitive: Bool) -> Entry? {
        entries.first { matches($0.singular, name, caseSensitive) || matches($0.plural, name, caseSensitive) }
    }

    /// The unit an entry defines, named by the entry; an alias gives the unit it stands for.
    private static func resolve(_ entry: Entry?) -> CalcUnit? {
        guard let entry else { return nil }
        switch entry.definition {
        case .base(let name):
            return CalcUnit(prefix: "", singular: entry.singular, plural: entry.plural, scale: .one, dims: [name: 1])
        case .alias(let target):
            return lookup(target)
        case .scaled(let factor, let parts):
            var scale = factor
            var dims: [String: Int] = [:]
            for (name, power) in parts {
                guard let part = lookup(name) else { return nil }
                scale = scale * part.scale.signedPower(power)
                for (base, exponent) in part.dims {
                    dims[base, default: 0] += exponent * power
                }
            }
            return CalcUnit(
                prefix: "", singular: entry.singular, plural: entry.plural, scale: scale,
                dims: dims.filter { $0.value != 0 })
        }
    }

    // MARK: conversions

    /// Scale and base-unit exponents of a product of units.
    static func measure(_ units: [CalcUnitPower]) -> (scale: CalcRat, dims: [String: Int]) {
        var scale = CalcRat.one
        var dims: [String: Int] = [:]
        for factor in units {
            let power = factor.exponent
            scale = scale * factor.unit.scale.signedPower(power)
            for (base, exponent) in factor.unit.dims {
                dims[base, default: 0] += exponent * power
            }
        }
        return (scale, dims.filter { $0.value != 0 })
    }

    /// fend's `reduce_hashmap`: celsius and fahrenheit become kelvin, with an offset when one of them is the whole
    /// unit.
    static func reduce(_ dims: [String: Int]) -> (dims: [String: Int], adjust: CalcRat, offset: CalcRat) {
        if dims == ["celsius": 1] {
            return (["kelvin": 1], .one, CalcRat(27315, 100))
        }
        if dims == ["fahrenheit": 1] {
            return (["kelvin": 1], CalcRat(5, 9), CalcRat(45967, 180))
        }
        var adjust = CalcRat.one
        var result: [String: Int] = [:]
        for (base, exponent) in dims {
            switch base {
            case "celsius":
                result["kelvin"] = exponent
            case "fahrenheit":
                result["kelvin"] = exponent
                adjust = adjust * CalcRat(5, 9).signedPower(exponent)
            default:
                result[base] = exponent
            }
        }
        return (result, adjust, .zero)
    }

    /// `(scale_1, offset, scale_2)` of fend's `compute_scale_factor`, or `nil` when the units do not convert.
    static func factor(from: [CalcUnitPower], to: [CalcUnitPower]) -> (CalcRat, CalcRat, CalcRat)? {
        let (scaleA, dimsA) = measure(from)
        let (scaleB, dimsB) = measure(to)
        let a = reduce(dimsA)
        let b = reduce(dimsB)
        guard a.dims == b.dims else { return nil }
        return (scaleA * a.adjust, a.offset - b.offset, scaleB * b.adjust)
    }

    /// fend's `Unit::format`: plural on the last unit with a positive power unless the value is exactly 1, a single
    /// negative power written as `/ unit`.
    static func text(_ units: [CalcUnitPower], valueIsOne: Bool) -> String {
        let positive = units.filter { $0.exponent > 0 }
        let negative = units.filter { $0.exponent < 0 }
        let invert = !positive.isEmpty && negative.count == 1
        let merged = positive.map { ($0, false) } + negative.map { ($0, invert) }
        var out = ""
        for (index, (factor, inverted)) in merged.enumerated() {
            if index > 0 || factor.unit.printWithSpace {
                out += " "
            }
            if inverted {
                out += "/ "
            }
            let plural = !valueIsOne && index == positive.count - 1
            out += factor.unit.prefix + (plural ? factor.unit.plural : factor.unit.singular)
            let exponent = inverted ? -factor.exponent : factor.exponent
            if exponent != 1 {
                out += "^\(exponent)"
            }
        }
        return out
    }
}
