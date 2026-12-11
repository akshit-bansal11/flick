using System.Numerics;
using System.Text;

namespace Flick;

/// <summary>One token of a calculator expression.</summary>
internal abstract record CalcToken
{
    /// <summary>A number literal and the base it was written in (2, 8, 10 or 16).</summary>
    public sealed record Number(CalcRat Value, int Radix) : CalcToken;

    /// <summary>A name: unit, constant, function or keyword.</summary>
    public sealed record Word(string Text) : CalcToken;

    /// <summary>One of <c>+ - * / ^ ( ) ! %</c>.</summary>
    public sealed record Symbol(char Char) : CalcToken;
}

/// <summary>A function name waiting for its argument (<c>sqrt 16</c>, <c>sin(pi/2)</c>).</summary>
internal enum CalcFunction
{
    /// <summary>Square root.</summary>
    Sqrt,

    /// <summary>Absolute value.</summary>
    Abs,

    /// <summary>Round down.</summary>
    Floor,

    /// <summary>Round up.</summary>
    Ceil,

    /// <summary>Round half away from zero.</summary>
    Round,

    /// <summary>Sine.</summary>
    Sin,

    /// <summary>Cosine.</summary>
    Cos,

    /// <summary>Tangent.</summary>
    Tan,

    /// <summary>Natural logarithm.</summary>
    Ln,

    /// <summary>Base-10 logarithm.</summary>
    Log,

    /// <summary>Base-10 logarithm.</summary>
    Log10,

    /// <summary>Base-2 logarithm.</summary>
    Log2,

    /// <summary>e to the power.</summary>
    Exp,
}

/// <summary>A value while evaluating: a number, its units, the base it was written in, and whether it is a percentage.</summary>
/// <param name="Number">The number.</param>
internal sealed record CalcValue(CalcReal Number)
{
    /// <summary>Its units, empty for a plain number.</summary>
    public IReadOnlyList<CalcUnitPower> Units { get; init; } = [];

    /// <summary>Base of the left-most literal; fend prints in it.</summary>
    public int Radix { get; init; } = 10;

    /// <summary><c>5%</c>: only <c>5% of x</c> reads it.</summary>
    public bool Percent { get; init; }

    /// <summary>Set for a bare function name.</summary>
    public CalcFunction? Function { get; init; }
}

/// <summary>What follows <c>to</c>, <c>in</c> or <c>as</c>: a base, or units.</summary>
internal sealed record CalcTarget(int? Base, CalcValue? Units);

/// <summary>Splits an expression into tokens. Anything it does not read (a second decimal point, an unknown symbol) is a syntax error, so the calculator shows nothing rather than a guess.</summary>
internal static class CalcLexer
{
    private const string Symbols = "+-*/^()!%";

    /// <summary>The tokens of <paramref name="text"/>; throws <see cref="CalcException"/> on anything it does not read.</summary>
    public static List<CalcToken> Tokens(string text)
    {
        List<CalcToken> tokens = [];
        var index = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (char.IsWhiteSpace(character))
            {
                index++;
            }
            else if (char.IsAsciiDigit(character) || character == '.')
            {
                tokens.Add(Number(text, index, out index));
                if (index < text.Length && (char.IsAsciiDigit(text[index]) || text[index] == '.'))
                {
                    throw CalcException.Syntax();
                }
            }
            else if (IsWordStart(character))
            {
                var end = index + 1;
                while (end < text.Length && (IsWordStart(text[end]) || char.IsNumber(text[end])))
                {
                    end++;
                }

                tokens.Add(new CalcToken.Word(text[index..end]));
                index = end;
            }
            else if (Symbols.Contains(character, StringComparison.Ordinal))
            {
                tokens.Add(new CalcToken.Symbol(character));
                index++;
            }
            else
            {
                throw CalcException.Syntax();
            }
        }

        return tokens;
    }

    private static bool IsWordStart(char character) => char.IsLetter(character) || character == '_' || character == '°';

    private static bool IsDigit(char character, int radix) =>
        (character switch
        {
            >= '0' and <= '9' => character - '0',
            >= 'a' and <= 'f' => character - 'a' + 10,
            >= 'A' and <= 'F' => character - 'A' + 10,
            _ => radix,
        }) < radix;

    private static int Digits(string text, int start, int radix)
    {
        var end = start;
        while (end < text.Length && IsDigit(text[end], radix))
        {
            end++;
        }

        return end;
    }

    /// <summary>A number starting at <paramref name="start"/>: <c>0x</c>, <c>0o</c> and <c>0b</c> integers, or decimals with an optional <c>e</c> exponent.</summary>
    private static CalcToken.Number Number(string text, int start, out int end)
    {
        if (text[start] == '0' && start + 2 < text.Length)
        {
            int? radix = text[start + 1] switch
            {
                'x' => 16,
                'o' => 8,
                'b' => 2,
                _ => null,
            };
            if (radix is { } prefixed && IsDigit(text[start + 2], prefixed))
            {
                end = Digits(text, start + 2, prefixed);
                var value = CalcInt.Parse(text[(start + 2)..end], prefixed) ?? throw CalcException.Syntax();
                return new(new CalcRat(value), prefixed);
            }
        }

        end = Digits(text, start, 10);
        var whole = text[start..end];
        var fraction = string.Empty;
        if (end < text.Length && text[end] == '.')
        {
            var fractionEnd = Digits(text, end + 1, 10);
            fraction = text[(end + 1)..fractionEnd];
            end = fractionEnd;
            if (fraction.Length == 0)
            {
                throw CalcException.Syntax();
            }
        }

        var exponent = 0;
        if (end < text.Length && text[end] is 'e' or 'E')
        {
            var probe = end + 1;
            var negative = false;
            if (probe < text.Length && text[probe] is '+' or '-')
            {
                negative = text[probe] == '-';
                probe++;
            }

            if (probe < text.Length && char.IsAsciiDigit(text[probe]))
            {
                var digitsEnd = Digits(text, probe, 10);
                if (CalcInt.Parse(text[probe..digitsEnd], 10) is not { } parsed || parsed > 1000)
                {
                    throw CalcException.TooLarge();
                }

                exponent = negative ? -(int)parsed : (int)parsed;
                end = digitsEnd;
            }
        }

        var mantissa = CalcInt.Parse(whole + fraction, 10) ?? throw CalcException.Syntax();
        var shift = exponent - fraction.Length;
        var ten = BigInteger.Pow(10, Math.Abs(shift));
        return new(shift >= 0 ? new CalcRat(mantissa * ten) : new CalcRat(mantissa, ten), 10);
    }
}

/// <summary>
/// The calculator: fend's grammar for the part it supports, with fend's numbers and formatting (<c>math/calc.rs</c>). Anything outside that
/// part is declined (no row), never answered differently from Windows.
/// </summary>
internal static class CalcEval
{
    /// <summary>Inputs longer than this, in UTF-8 bytes, are never math (<c>MAX_LEN</c> of calc.rs).</summary>
    private const int MaxLength = 200;

    /// <summary>fend's preview limit on the result, "approx. " included.</summary>
    private const int MaxResult = 50;

    private const int SizeLimit = 20_000;

    private static readonly HashSet<string> CurrencyWords = new(StringComparer.Ordinal)
    {
        "usd", "eur", "inr", "gbp", "jpy", "cad", "aud", "chf", "cny", "dollar", "dollars", "euro", "euros", "rupee", "rupees",
    };

    /// <summary>The row text for <paramref name="text"/>, or null when it is not math, fails, echoes the input or is too long (calc.rs <c>evaluate</c>).</summary>
    public static string? Evaluate(string text)
    {
        var trimmed = text.Trim();
        if (!Plausible(trimmed) || IsCurrency(trimmed))
        {
            return null;
        }

        try
        {
            var output = Result(trimmed);
            return output.Length == 0 || output == trimmed || output.Contains('\n', StringComparison.Ordinal) ? null : output;
        }
        catch (Exception e) when (e is CalcException or ArithmeticException)
        {
            return null;
        }
    }

    /// <summary>The display text without "approx. "; throws <see cref="CalcException"/> when there is none.</summary>
    public static string Result(string text)
    {
        var parser = new CalcParser(CalcLexer.Tokens(text));
        var (value, target) = parser.ParseInput();
        var shown = value;
        var radix = value.Radix;
        var explicitBase = false;
        if (target?.Base is { } targetBase)
        {
            if (value.Units.Count > 0)
            {
                throw CalcException.Unsupported();
            }

            radix = targetBase;
            explicitBase = true;
        }
        else if (target?.Units is { } units)
        {
            shown = Convert(value, units);
            radix = 10;
        }

        if ((radix != 10 && !explicitBase) || shown.Percent || shown.Function is not null)
        {
            throw CalcException.Unsupported();
        }

        var (digits, complete) = CalcFormat.Number(shown.Number, radix);
        var output = digits + CalcUnits.Text(shown.Units, shown.Number.IsOne);
        return Encoding.UTF8.GetByteCount(output) + (complete ? 0 : 8) <= MaxResult ? output : throw CalcException.TooLarge();
    }

    /// <summary>Product.</summary>
    public static CalcValue Multiply(CalcValue a, CalcValue b)
    {
        var left = Plain(a);
        var right = Plain(b);
        var units = Merge(left.Units, right.Units, 1);
        return Checked(new CalcValue(left.Number * right.Number) { Units = units, Radix = left.Radix });
    }

    /// <summary>Quotient.</summary>
    public static CalcValue Divide(CalcValue a, CalcValue b)
    {
        var left = Plain(a);
        var right = Plain(b);
        var units = Merge(left.Units, right.Units, -1);
        return Checked(new CalcValue(left.Number / right.Number) { Units = units, Radix = left.Radix });
    }

    /// <summary>Sum, or difference when <paramref name="negate"/> is set; units must convert.</summary>
    public static CalcValue Add(CalcValue a, CalcValue b, bool negate)
    {
        var left = Plain(a);
        var right = Plain(b);
        var number = negate ? -right.Number : right.Number;
        if (left.Units.Count == 0 && right.Units.Count == 0)
        {
            return Checked(new CalcValue(left.Number + number) { Radix = left.Radix });
        }

        if (left.Units.Count == 0 || right.Units.Count == 0 || HasTemperature(left.Units) || HasTemperature(right.Units)
            || CalcUnits.Factor(right.Units, left.Units) is not { } factor)
        {
            throw CalcException.Units();
        }

        var moved = number * new CalcReal(factor.Scale) / new CalcReal(factor.Divisor);
        return Checked(new CalcValue(left.Number + moved) { Units = left.Units, Radix = left.Radix });
    }

    /// <summary>Power; a value with units takes only a small whole exponent.</summary>
    public static CalcValue Power(CalcValue a, CalcValue b)
    {
        var value = Plain(a);
        var exponent = Plain(b);
        if (exponent.Units.Count > 0)
        {
            throw CalcException.Units();
        }

        List<CalcUnitPower> units = [];
        if (value.Units.Count > 0)
        {
            var rat = exponent.Number.Rat;
            if (exponent.Number.Pi || !rat.IsInteger || CalcInt.AsLong(rat.Num) is not { } n || n is < -64 or > 64)
            {
                throw CalcException.Unsupported();
            }

            units = [.. value.Units.Select(factor => factor with { Exponent = factor.Exponent * (int)n }).Where(factor => factor.Exponent != 0)];
        }

        return Checked(new CalcValue(value.Number.Power(exponent.Number)) { Units = units, Radix = value.Radix });
    }

    /// <summary>Negation.</summary>
    public static CalcValue Negate(CalcValue a)
    {
        var value = Plain(a);
        return value with { Number = -value.Number };
    }

    /// <summary><c>p% of x</c>.</summary>
    public static CalcValue PercentOf(CalcValue a, CalcValue b) =>
        a.Percent && a.Units.Count == 0 ? Multiply(a with { Percent = false }, b) : throw CalcException.Unsupported();

    /// <summary><c>x%</c>.</summary>
    public static CalcValue Percent(CalcValue a)
    {
        var value = Plain(a);
        return value.Units.Count > 0 ? throw CalcException.Unsupported() : value with { Number = value.Number / CalcReal.Of(100), Percent = true };
    }

    /// <summary><c>n!</c>.</summary>
    public static CalcValue Factorial(CalcValue a)
    {
        var value = Plain(a);
        return value.Units.Count > 0 ? throw CalcException.Units() : value with { Number = value.Number.Factorial() };
    }

    /// <summary><paramref name="function"/> applied to <paramref name="argument"/>.</summary>
    public static CalcValue Apply(CalcFunction function, CalcValue argument)
    {
        var value = Plain(argument);
        var number = value.Number;
        if (function is CalcFunction.Sin or CalcFunction.Cos or CalcFunction.Tan && value.Units.Count == 1 && value.Units[0].Exponent == 1
            && value.Units[0].Unit.Dims.Count == 1 && value.Units[0].Unit.Dims.GetValueOrDefault("degree") == 1)
        {
            // Degrees inside trig become a multiple of pi, so sin(30°) uses the exact table.
            var turns = number.Approximated * value.Units[0].Unit.Scale / new CalcRat(180);
            number = new CalcReal(turns, true, number.Exact);
        }
        else if (value.Units.Count > 0)
        {
            throw CalcException.Units();
        }

        var result = function switch
        {
            CalcFunction.Sqrt => number.Power(new CalcReal(new CalcRat(1, 2))),
            CalcFunction.Abs => number.Abs(),
            CalcFunction.Floor => number.Rounded(Math.Floor),
            CalcFunction.Ceil => number.Rounded(Math.Ceiling),
            CalcFunction.Round => number.Rounded(x => Math.Round(x, MidpointRounding.AwayFromZero)),
            CalcFunction.Sin => number.Sin(),
            CalcFunction.Cos => number.Cos(),
            CalcFunction.Tan => number.Tan(),
            CalcFunction.Ln => number.Ln(),
            CalcFunction.Log or CalcFunction.Log10 => number.Log10(),
            CalcFunction.Log2 => number.Log2(),
            _ => number.Exp(),
        };
        return Checked(new CalcValue(result) { Radix = value.Radix });
    }

    private static CalcValue Checked(CalcValue value) => value.Number.Rat.Bits <= SizeLimit ? value : throw CalcException.TooLarge();

    private static CalcValue Plain(CalcValue value) => value.Percent || value.Function is not null ? throw CalcException.Unsupported() : value;

    private static bool Plausible(string text) =>
        Encoding.UTF8.GetByteCount(text) <= MaxLength && text.Any(char.IsAsciiDigit) && text.Any(character => char.IsLetter(character) || IsSymbol(character));

    private static bool IsSymbol(char character) => "+-*/^%()!".Contains(character, StringComparison.Ordinal);

    private static bool IsCurrency(string text)
    {
        if (text.AsSpan().IndexOfAny("$€₹£¥") >= 0)
        {
            return true;
        }

        var lower = text.ToLowerInvariant();
        var start = -1;
        for (var index = 0; index <= lower.Length; index++)
        {
            var letter = index < lower.Length && char.IsLetter(lower[index]);
            if (letter && start < 0)
            {
                start = index;
            }
            else if (!letter && start >= 0)
            {
                if (CurrencyWords.Contains(lower[start..index]))
                {
                    return true;
                }

                start = -1;
            }
        }

        return false;
    }

    private static bool HasTemperature(IReadOnlyList<CalcUnitPower> units) =>
        units.Any(factor => factor.Unit.Dims.ContainsKey("celsius") || factor.Unit.Dims.ContainsKey("fahrenheit"));

    /// <summary>Multiplies unit lists: equal units add exponents. Two different units of one dimension (m and cm) are declined, since fend's simplification of those is not ported.</summary>
    private static List<CalcUnitPower> Merge(IReadOnlyList<CalcUnitPower> a, IReadOnlyList<CalcUnitPower> b, int sign)
    {
        List<CalcUnitPower> merged = [.. a];
        foreach (var factor in b)
        {
            var exponent = factor.Exponent * sign;
            var index = merged.FindIndex(existing => existing.Unit == factor.Unit);
            if (index >= 0)
            {
                merged[index] = merged[index] with { Exponent = merged[index].Exponent + exponent };
            }
            else
            {
                merged.Add(factor with { Exponent = exponent });
            }
        }

        merged.RemoveAll(factor => factor.Exponent == 0);
        for (var index = 0; index < merged.Count; index++)
        {
            for (var other = index + 1; other < merged.Count; other++)
            {
                if (merged[index].Unit.Dims.Keys.Any(merged[other].Unit.Dims.ContainsKey))
                {
                    throw CalcException.Unsupported();
                }
            }
        }

        return merged;
    }

    /// <summary>fend's conversion: <c>(v * scale1 + offset) / scale2</c>.</summary>
    private static CalcValue Convert(CalcValue value, CalcValue target)
    {
        if (value.Percent || value.Units.Count == 0 || target.Units.Count == 0 || !target.Number.IsOne
            || CalcUnits.Factor(value.Units, target.Units) is not { } factor)
        {
            throw CalcException.Units();
        }

        var number = ((value.Number * new CalcReal(factor.Scale)) + new CalcReal(factor.Offset)) / new CalcReal(factor.Divisor);
        return new CalcValue(number) { Units = target.Units };
    }
}

/// <summary>
/// Recursive descent over fend's precedence, loosest first: conversion, <c>+ -</c>, <c>of</c>, <c>* /</c> and juxtaposition (<c>2 kg</c>,
/// left to right), unary minus, function application (<c>sqrt 16</c>), <c>^</c>, postfix <c>!</c> and <c>%</c>.
/// </summary>
internal sealed class CalcParser(List<CalcToken> tokens)
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal) { "to", "in", "as", "of" };

    private static readonly HashSet<string> Conversions = new(StringComparer.Ordinal) { "to", "in", "as" };

    private static readonly Dictionary<string, int> Bases = new(StringComparer.Ordinal)
    {
        ["hex"] = 16,
        ["hexadecimal"] = 16,
        ["binary"] = 2,
        ["octal"] = 8,
        ["decimal"] = 10,
    };

    private static readonly Dictionary<string, CalcFunction> Functions = new(StringComparer.Ordinal)
    {
        ["sqrt"] = CalcFunction.Sqrt,
        ["abs"] = CalcFunction.Abs,
        ["floor"] = CalcFunction.Floor,
        ["ceil"] = CalcFunction.Ceil,
        ["round"] = CalcFunction.Round,
        ["sin"] = CalcFunction.Sin,
        ["cos"] = CalcFunction.Cos,
        ["tan"] = CalcFunction.Tan,
        ["ln"] = CalcFunction.Ln,
        ["log"] = CalcFunction.Log,
        ["log10"] = CalcFunction.Log10,
        ["log2"] = CalcFunction.Log2,
        ["exp"] = CalcFunction.Exp,
    };

    private int index;

    private CalcToken? Next => index < tokens.Count ? tokens[index] : null;

    private bool StartsOperand => Next switch
    {
        CalcToken.Number => true,
        CalcToken.Symbol symbol => symbol.Char == '(',
        CalcToken.Word word => !Keywords.Contains(word.Text),
        _ => false,
    };

    /// <summary>The whole input: an expression and what follows <c>to</c>, <c>in</c> or <c>as</c> (null when nothing does).</summary>
    public (CalcValue Value, CalcTarget? Target) ParseInput()
    {
        var value = ParseAdditive();
        var target = TakeWord(Conversions) ? ParseTarget() : null;
        return Next is null ? (value, target) : throw CalcException.Syntax();
    }

    private bool Take(char symbol)
    {
        if (Next is CalcToken.Symbol found && found.Char == symbol)
        {
            index++;
            return true;
        }

        return false;
    }

    private bool TakeWord(HashSet<string> words)
    {
        if (Next is CalcToken.Word word && words.Contains(word.Text))
        {
            index++;
            return true;
        }

        return false;
    }

    private CalcTarget ParseTarget()
    {
        if (Next is CalcToken.Word word && Bases.TryGetValue(word.Text, out var named))
        {
            index++;
            return new(named, null);
        }

        if (Next is CalcToken.Word { Text: "base" })
        {
            index++;
            if (Next is not CalcToken.Number number || !number.Value.IsInteger || CalcInt.AsLong(number.Value.Num) is not { } radix || radix is < 2 or > 36)
            {
                throw CalcException.Syntax();
            }

            index++;
            return new((int)radix, null);
        }

        return new(null, ParseAdditive());
    }

    private CalcValue ParseAdditive()
    {
        var value = ParseOf();
        while (true)
        {
            if (Take('+'))
            {
                value = CalcEval.Add(value, ParseOf(), false);
            }
            else if (Take('-'))
            {
                value = CalcEval.Add(value, ParseOf(), true);
            }
            else
            {
                return value;
            }
        }
    }

    private CalcValue ParseOf()
    {
        var value = ParseMultiplicative();
        if (Next is not CalcToken.Word { Text: "of" })
        {
            return value;
        }

        index++;
        return CalcEval.PercentOf(value, ParseMultiplicative());
    }

    private CalcValue ParseMultiplicative()
    {
        var value = ParseUnary();
        while (true)
        {
            if (Take('*'))
            {
                value = CalcEval.Multiply(value, ParseUnary());
            }
            else if (Take('/'))
            {
                value = CalcEval.Divide(value, ParseUnary());
            }
            else if (StartsOperand)
            {
                // Juxtaposition (`2 h`) multiplies at this level, left to right as fend: `6 km / 2 h` is 3 km h.
                value = CalcEval.Multiply(value, ParseApplied());
            }
            else
            {
                return value;
            }
        }
    }

    private CalcValue ParseUnary() =>
        Take('-') ? CalcEval.Negate(ParseUnary()) : Take('+') ? ParseUnary() : ParseApplied();

    /// <summary>A power, or a function name applied to the operand after it.</summary>
    private CalcValue ParseApplied()
    {
        var value = ParsePower();
        if (value.Function is not { } function)
        {
            return value;
        }

        return StartsOperand ? CalcEval.Apply(function, ParseApplied()) : throw CalcException.Syntax();
    }

    private CalcValue ParsePower()
    {
        var value = ParsePostfix();
        return Take('^') ? CalcEval.Power(value, ParseExponent()) : value;
    }

    private CalcValue ParseExponent() =>
        Take('-') ? CalcEval.Negate(ParseExponent()) : Take('+') ? ParseExponent() : ParsePower();

    private CalcValue ParsePostfix()
    {
        var value = ParsePrimary();
        while (true)
        {
            if (Take('!'))
            {
                value = CalcEval.Factorial(value);
            }
            else if (Take('%'))
            {
                value = CalcEval.Percent(value);
            }
            else
            {
                return value;
            }
        }
    }

    private CalcValue ParsePrimary()
    {
        var token = Next ?? throw CalcException.Syntax();
        index++;
        switch (token)
        {
            case CalcToken.Number number:
                return new CalcValue(new CalcReal(number.Value)) { Radix = number.Radix };
            case CalcToken.Symbol { Char: '(' }:
                var value = ParseAdditive();
                return Take(')') ? value : throw CalcException.Syntax();
            case CalcToken.Word word:
                return Named(word.Text);
            default:
                throw CalcException.Syntax();
        }
    }

    private static CalcValue Named(string word)
    {
        if (Keywords.Contains(word))
        {
            throw CalcException.Syntax();
        }

        if (word == "pi")
        {
            return new(new CalcReal(CalcRat.One, true));
        }

        if (word == "e")
        {
            return new(CalcReal.Euler);
        }

        if (Functions.TryGetValue(word, out var function))
        {
            return new(CalcReal.Of(1)) { Function = function };
        }

        var unit = CalcUnits.Lookup(word) ?? throw CalcException.Syntax();
        return new(CalcReal.Of(1)) { Units = [new CalcUnitPower(unit, 1)] };
    }
}
