using System.Globalization;
using System.Numerics;
using System.Text;

namespace Flick;

/// <summary>A named unit as fend keeps it: the prefix and names it prints, and its size in base units.</summary>
/// <param name="Prefix"><c>k</c>, <c>kilo</c> or empty.</param>
/// <param name="Singular">Name printed for a value of exactly 1.</param>
/// <param name="Plural">Name printed otherwise.</param>
/// <param name="Scale">Size in base units, prefix included.</param>
/// <param name="Dims">Exponent of each base unit (<c>second</c>, <c>meter</c>, <c>kilogram</c>, <c>kelvin</c>, <c>celsius</c>, <c>fahrenheit</c>, <c>bit</c>, <c>degree</c>); never edited.</param>
internal sealed record CalcUnit(string Prefix, string Singular, string Plural, CalcRat Scale, Dictionary<string, int> Dims)
{
    /// <summary>fend's <c>print_with_space</c>: a space before alphabetic names and <c>°C</c>, none before <c>°</c>.</summary>
    public bool PrintWithSpace => Singular != "°" && (Singular.Length == 0 || char.IsLetter(Singular[0]) || Singular[0] == '°');

    /// <summary>Equal when every field is, the dimensions compared by content.</summary>
    public bool Equals(CalcUnit? other) =>
        other is not null && Prefix == other.Prefix && Singular == other.Singular && Plural == other.Plural && Scale == other.Scale && CalcUnits.SameDims(Dims, other.Dims);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Prefix, Singular, Plural, Scale);
}

/// <summary>A unit raised to a whole power, one factor of a value's unit.</summary>
internal sealed record CalcUnitPower(CalcUnit Unit, int Exponent);

/// <summary>
/// The unit table: the part of fend's <c>units/builtin.rs</c> this port reads, with fend's lookup rules (whole name first, then the first
/// prefix split, then the same ignoring case).
/// </summary>
internal static class CalcUnits
{
    private const string Degree = "°";

    /// <summary>Entries in fend's order; the first whose singular or plural matches wins.</summary>
    private static readonly Entry[] Entries =
    [
        Make("second", "seconds", Rule.Long, Base("second")),
        Make("meter", "meters", Rule.Long, Base("meter")),
        Make("kilogram", "kilograms", Rule.Long, Base("kilogram")),
        Make("kelvin", string.Empty, Rule.Long, Base("kelvin")),
        Make("s", string.Empty, Rule.Short, Of("second")),
        Make("metre", "metres", Rule.Long, Of("meter")),
        Make("m", string.Empty, Rule.Short, Of("meter")),
        Make("gram", "grams", Rule.Long, Of(new(1, 1000), "kilogram")),
        Make("g", string.Empty, Rule.Short, Of("gram")),
        Make("K", string.Empty, Rule.Short, Of("kelvin")),
        Make(Degree + "K", string.Empty, Rule.None, Alias("K")),
        Make("celsius", string.Empty, Rule.Long, Base("celsius")),
        Make(Degree + "C", string.Empty, Rule.None, Of("celsius")),
        Make("oC", string.Empty, Rule.None, Alias(Degree + "C")),
        Make("rankine", string.Empty, Rule.Long, Of(new(5, 9), "K")),
        Make(Degree + "R", string.Empty, Rule.None, Of("rankine")),
        Make("fahrenheit", string.Empty, Rule.Long, Base("fahrenheit")),
        Make(Degree + "F", string.Empty, Rule.None, Of("fahrenheit")),
        Make("oF", string.Empty, Rule.None, Alias(Degree + "F")),
        Make("bit", "bits", Rule.Long, Base("bit")),
        Make("byte", "bytes", Rule.Long, Of(new(8), "bits")),
        Make("b", string.Empty, Rule.Short, Of("bit")),
        Make("B", string.Empty, Rule.Short, Of("byte")),
        Make("octet", "octets", Rule.Long, Of(new(8), "bits")),
        Make("yotta", string.Empty, Rule.LongPrefix, Factor(Ten(24))),
        Make("zetta", string.Empty, Rule.LongPrefix, Factor(Ten(21))),
        Make("exa", string.Empty, Rule.LongPrefix, Factor(Ten(18))),
        Make("peta", string.Empty, Rule.LongPrefix, Factor(Ten(15))),
        Make("tera", string.Empty, Rule.LongPrefix, Factor(Ten(12))),
        Make("giga", string.Empty, Rule.LongPrefix, Factor(Ten(9))),
        Make("mega", string.Empty, Rule.LongPrefix, Factor(Ten(6))),
        Make("kilo", string.Empty, Rule.LongPrefix, Factor(Ten(3))),
        Make("hecto", string.Empty, Rule.LongPrefix, Factor(Ten(2))),
        Make("deca", string.Empty, Rule.LongPrefix, Factor(Ten(1))),
        Make("deci", string.Empty, Rule.LongPrefix, Factor(Ten(-1))),
        Make("centi", string.Empty, Rule.LongPrefix, Factor(Ten(-2))),
        Make("milli", string.Empty, Rule.LongPrefix, Factor(Ten(-3))),
        Make("micro", string.Empty, Rule.LongPrefix, Factor(Ten(-6))),
        Make("nano", string.Empty, Rule.LongPrefix, Factor(Ten(-9))),
        Make("pico", string.Empty, Rule.LongPrefix, Factor(Ten(-12))),
        Make("kibi", string.Empty, Rule.LongPrefix, Factor(Two(10))),
        Make("mebi", string.Empty, Rule.LongPrefix, Factor(Two(20))),
        Make("gibi", string.Empty, Rule.LongPrefix, Factor(Two(30))),
        Make("tebi", string.Empty, Rule.LongPrefix, Factor(Two(40))),
        Make("degree", "degrees", Rule.Long, Base("degree")),
        Make("deg", "degs", Rule.Long, Of("degree")),
        Make(Degree, string.Empty, Rule.None, Of("degree")),
        Make("sec", "secs", Rule.Short, Of("second")),
        Make("minute", "minutes", Rule.Long, Of(new(60), "seconds")),
        Make("min", "mins", Rule.Short, Of("minute")),
        Make("hour", "hours", Rule.Long, Of(new(60), "minutes")),
        Make("hr", "hrs", Rule.Short, Of("hour")),
        Make("h", "h", Rule.Short, Of("hour")),
        Make("day", "days", Rule.Long, Of(new(24), "hours")),
        Make("d", string.Empty, Rule.Short, Of("day")),
        Make("week", "weeks", Rule.Long, Of(new(7), "days")),
        Make("wk", string.Empty, Rule.Short, Of("week")),
        Make("fortnight", "fortnights", Rule.Long, Of(new(14), "day")),
        Make("cc", string.Empty, Rule.None, Of(CalcRat.One, "cm", 3)),
        Make("liter", "liters", Rule.Long, Of(new(1000), "cc")),
        Make("litre", "litres", Rule.None, Of("liter")),
        Make("l", string.Empty, Rule.Short, Of("liter")),
        Make("L", string.Empty, Rule.Short, Of("liter")),
        Make("inch", "inches", Rule.None, Of(new(254, 100), "cm")),
        Make("foot", "feet", Rule.Long, Of(new(12), "inch")),
        Make("yard", "yards", Rule.Long, Of(new(3), "ft")),
        Make("mile", "miles", Rule.Long, Of(new(5280), "ft")),
        Make("gallon", "gallons", Rule.None, Of(new(231), "inch", 3)),
        Make("quart", "quarts", Rule.None, Of(new(1, 4), "gallon")),
        Make("pint", "pints", Rule.None, Of(new(1, 2), "quart")),
        Make("cup", "cups", Rule.None, Of(new(1, 2), "pint")),
        Make("fluid_ounce", string.Empty, Rule.None, Of(new(1, 16), "pint")),
        Make("tablespoon", "tablespoons", Rule.None, Of(new(1, 2), "floz")),
        Make("teaspoon", "teaspoons", Rule.None, Of(new(1, 3), "tablespoon")),
        Make("floz", string.Empty, Rule.None, Of("fluid_ounce")),
        Make("tbsp", string.Empty, Rule.None, Of("tablespoon")),
        Make("tsp", string.Empty, Rule.None, Of("teaspoon")),
        Make("pound", "pounds", Rule.None, Of(new(45_359_237, 100_000_000), "kg")),
        Make("lb", "lbs", Rule.None, Of("pound")),
        Make("ounce", "ounces", Rule.None, Of(new(1, 16), "pound")),
        Make("oz", string.Empty, Rule.None, Of("ounce")),
        Make("stone", "stones", Rule.None, Of(new(14), "pounds")),
        Make("st", string.Empty, Rule.None, Of("stone")),
        Make("tonne", "tonnes", Rule.Long, Of(new(1000), "kg")),
        Make("t", string.Empty, Rule.None, Of("tonne")),
        Make("yd", string.Empty, Rule.None, Of("yard")),
        Make("ft", string.Empty, Rule.None, Of("foot")),
        Make("mph", string.Empty, Rule.None, new Definition(null, null, CalcRat.One, [("mile", 1), ("hr", -1)])),
        Make("kph", string.Empty, Rule.None, new Definition(null, null, CalcRat.One, [("km", 1), ("hr", -1)])),
        Make("kmh", string.Empty, Rule.None, new Definition(null, null, CalcRat.One, [("km", 1), ("hr", -1)])),
        Make("mi", string.Empty, Rule.None, Of("mile")),
        Make("nautical_mile", "nautical_miles", Rule.None, Of(new(1852), "m")),
        Make("knot", "knots", Rule.None, new Definition(null, null, CalcRat.One, [("nautical_mile", 1), ("hr", -1)])),
        Make("NM", string.Empty, Rule.None, Of("nautical_mile")),
    ];

    private static readonly (string Name, CalcRat Value)[] ShortPrefixes =
    [
        ("Ki", Two(10)), ("Mi", Two(20)), ("Gi", Two(30)), ("Ti", Two(40)), ("Y", Ten(24)), ("Z", Ten(21)), ("E", Ten(18)), ("P", Ten(15)),
        ("T", Ten(12)), ("G", Ten(9)), ("M", Ten(6)), ("k", Ten(3)), ("h", Ten(2)), ("da", Ten(1)), ("d", Ten(-1)), ("c", Ten(-2)),
        ("m", Ten(-3)), ("u", Ten(-6)), ("µ", Ten(-6)), ("μ", Ten(-6)), ("n", Ten(-9)), ("p", Ten(-12)),
    ];

    private enum Rule
    {
        /// <summary>Takes no prefix.</summary>
        None,

        /// <summary><c>l@</c>: takes long prefixes such as <c>kilo</c>.</summary>
        Long,

        /// <summary><c>s@</c>: takes short prefixes such as <c>k</c>.</summary>
        Short,

        /// <summary><c>lp@</c>: is a long prefix.</summary>
        LongPrefix,

        /// <summary><c>sp@</c>: is a short prefix.</summary>
        ShortPrefix,
    }

    private enum Found
    {
        Yes,
        Missing,
        Refused,
    }

    /// <summary>The unit <paramref name="name"/> stands for, or null when fend would not know it (or this port lacks it).</summary>
    public static CalcUnit? Lookup(string name)
    {
        for (var pass = 0; pass < 2; pass++)
        {
            var (found, unit) = Lookup(name, caseSensitive: pass == 0);
            if (found != Found.Missing)
            {
                return unit;
            }
        }

        return null;
    }

    /// <summary>True when both hold the same exponents.</summary>
    public static bool SameDims(Dictionary<string, int> a, Dictionary<string, int> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var exponent) && exponent == pair.Value);

    /// <summary>Scale and base-unit exponents of a product of units.</summary>
    public static (CalcRat Scale, Dictionary<string, int> Dims) Measure(IReadOnlyList<CalcUnitPower> units)
    {
        var scale = CalcRat.One;
        var dims = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var factor in units)
        {
            scale *= factor.Unit.Scale.SignedPower(factor.Exponent);
            foreach (var (name, exponent) in factor.Unit.Dims)
            {
                dims[name] = dims.GetValueOrDefault(name) + (exponent * factor.Exponent);
            }
        }

        return (scale, NonZero(dims));
    }

    /// <summary>fend's <c>reduce_hashmap</c>: celsius and fahrenheit become kelvin, with an offset when one of them is the whole unit.</summary>
    public static (Dictionary<string, int> Dims, CalcRat Adjust, CalcRat Offset) Reduce(Dictionary<string, int> dims)
    {
        if (dims.Count == 1 && dims.GetValueOrDefault("celsius") == 1)
        {
            return (Kelvin(), CalcRat.One, new CalcRat(27315, 100));
        }

        if (dims.Count == 1 && dims.GetValueOrDefault("fahrenheit") == 1)
        {
            return (Kelvin(), new CalcRat(5, 9), new CalcRat(45967, 180));
        }

        var adjust = CalcRat.One;
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, exponent) in dims)
        {
            switch (name)
            {
                case "celsius":
                    result["kelvin"] = exponent;
                    break;
                case "fahrenheit":
                    result["kelvin"] = exponent;
                    adjust *= new CalcRat(5, 9).SignedPower(exponent);
                    break;
                default:
                    result[name] = exponent;
                    break;
            }
        }

        return (result, adjust, CalcRat.Zero);
    }

    /// <summary><c>(scale_1, offset, scale_2)</c> of fend's <c>compute_scale_factor</c>, or null when the units do not convert.</summary>
    public static (CalcRat Scale, CalcRat Offset, CalcRat Divisor)? Factor(IReadOnlyList<CalcUnitPower> from, IReadOnlyList<CalcUnitPower> to)
    {
        var (scaleA, dimsA) = Measure(from);
        var (scaleB, dimsB) = Measure(to);
        var a = Reduce(dimsA);
        var b = Reduce(dimsB);
        return SameDims(a.Dims, b.Dims) ? (scaleA * a.Adjust, a.Offset - b.Offset, scaleB * b.Adjust) : null;
    }

    /// <summary>fend's <c>Unit::format</c>: plural on the last unit with a positive power unless the value is exactly 1, a single negative power written as <c>/ unit</c>.</summary>
    public static string Text(IReadOnlyList<CalcUnitPower> units, bool valueIsOne)
    {
        var positive = units.Where(factor => factor.Exponent > 0).ToList();
        var negative = units.Where(factor => factor.Exponent < 0).ToList();
        var invert = positive.Count > 0 && negative.Count == 1;
        var output = new StringBuilder();
        var index = 0;
        foreach (var (factor, inverted) in positive.Select(factor => (factor, false)).Concat(negative.Select(factor => (factor, invert))))
        {
            if (index > 0 || factor.Unit.PrintWithSpace)
            {
                output.Append(' ');
            }

            if (inverted)
            {
                output.Append("/ ");
            }

            var plural = !valueIsOne && index == positive.Count - 1;
            output.Append(factor.Unit.Prefix).Append(plural ? factor.Unit.Plural : factor.Unit.Singular);
            var exponent = inverted ? -factor.Exponent : factor.Exponent;
            if (exponent != 1)
            {
                output.Append('^').Append(exponent.ToString(CultureInfo.InvariantCulture));
            }

            index++;
        }

        return output.ToString();
    }

    private static Dictionary<string, int> Kelvin() => new(StringComparer.Ordinal) { ["kelvin"] = 1 };

    private static Dictionary<string, int> NonZero(Dictionary<string, int> dims) =>
        dims.Where(pair => pair.Value != 0).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    private static Entry Make(string singular, string plural, Rule rule, Definition definition) =>
        new(singular, plural.Length == 0 ? singular : plural, rule, definition);

    private static Definition Base(string name) => new(name, null, CalcRat.One, []);

    private static Definition Alias(string name) => new(null, name, CalcRat.One, []);

    private static Definition Factor(CalcRat factor) => new(null, null, factor, []);

    private static Definition Of(string name) => new(null, null, CalcRat.One, [(name, 1)]);

    private static Definition Of(CalcRat factor, string name, int power = 1) => new(null, null, factor, [(name, power)]);

    private static CalcRat Ten(int power) =>
        power >= 0 ? new(BigInteger.Pow(10, power)) : new(BigInteger.One, BigInteger.Pow(10, -power));

    private static CalcRat Two(int power) => new(BigInteger.One << power);

    private static bool Matches(string entry, string name, bool caseSensitive) =>
        string.Equals(entry, name, caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    private static (Found Found, CalcUnit? Unit) Lookup(string name, bool caseSensitive)
    {
        if (name is "C" or "F")
        {
            var degrees = Resolve(Array.Find(Entries, entry => entry.Singular == Degree + name));
            return degrees is null ? (Found.Missing, null) : (Found.Yes, degrees);
        }

        if (Find(name, caseSensitive) is { } whole)
        {
            var unit = Resolve(whole);
            return unit is null ? (Found.Refused, null) : (Found.Yes, unit);
        }

        for (var split = 1; split < name.Length; split++)
        {
            var head = name[..split];
            var tail = name[split..];
            string prefixName;
            CalcRat prefixValue;
            Rule prefixRule;
            var shortIndex = Array.FindIndex(ShortPrefixes, prefix => Matches(prefix.Name, head, caseSensitive));
            if (shortIndex >= 0)
            {
                (prefixName, prefixValue) = ShortPrefixes[shortIndex];
                prefixRule = Rule.ShortPrefix;
            }
            else if (Find(head, caseSensitive) is { } entry && Resolve(entry) is { } scaled)
            {
                (prefixName, prefixValue, prefixRule) = (entry.Singular, scaled.Scale, entry.Rule);
            }
            else
            {
                continue;
            }

            if (Find(tail, caseSensitive) is not { } rest)
            {
                continue;
            }

            var paired = (prefixRule == Rule.LongPrefix && rest.Rule == Rule.Long) || (prefixRule == Rule.ShortPrefix && rest.Rule == Rule.Short);

            // fend stops at the first split where both parts are units; a wrong pairing is "not found".
            if (!paired || Resolve(rest) is not { } unit)
            {
                return (Found.Missing, null);
            }

            return (Found.Yes, unit with { Prefix = prefixName, Singular = rest.Singular, Plural = rest.Plural, Scale = prefixValue * unit.Scale });
        }

        return (Found.Missing, null);
    }

    private static Entry? Find(string name, bool caseSensitive) =>
        Array.Find(Entries, entry => Matches(entry.Singular, name, caseSensitive) || Matches(entry.Plural, name, caseSensitive));

    /// <summary>The unit an entry defines, named by the entry; an alias gives the unit it stands for.</summary>
    private static CalcUnit? Resolve(Entry? entry)
    {
        if (entry is null)
        {
            return null;
        }

        var definition = entry.Definition;
        if (definition.BaseName is { } baseName)
        {
            return new(string.Empty, entry.Singular, entry.Plural, CalcRat.One, new(StringComparer.Ordinal) { [baseName] = 1 });
        }

        if (definition.AliasOf is { } target)
        {
            return Lookup(target);
        }

        var scale = definition.Factor;
        var dims = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, power) in definition.Parts)
        {
            if (Lookup(name) is not { } part)
            {
                return null;
            }

            scale *= part.Scale.SignedPower(power);
            foreach (var (dimension, exponent) in part.Dims)
            {
                dims[dimension] = dims.GetValueOrDefault(dimension) + (exponent * power);
            }
        }

        return new(string.Empty, entry.Singular, entry.Plural, scale, NonZero(dims));
    }

    /// <summary>
    /// How an entry is defined: a base unit of its own (<paramref name="BaseName"/>), a stand-in for another unit (<paramref name="AliasOf"/>),
    /// or <paramref name="Factor"/> times a product of other units.
    /// </summary>
    private sealed record Definition(string? BaseName, string? AliasOf, CalcRat Factor, (string Name, int Power)[] Parts);

    private sealed record Entry(string Singular, string Plural, Rule Rule, Definition Definition);
}
