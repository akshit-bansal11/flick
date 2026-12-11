using System.Globalization;
using System.Numerics;
using System.Text;

namespace Flick;

/// <summary>Why an expression has no answer. The calculator shows nothing in every case, so the message only helps tests and logs.</summary>
internal sealed class CalcException(string message) : Exception(message)
{
    /// <summary>Not something this evaluator reads.</summary>
    public static CalcException Syntax() => new("syntax");

    /// <summary>Division by zero.</summary>
    public static CalcException DivideByZero() => new("division by zero");

    /// <summary>Outside a function's domain, or a negative number's even root.</summary>
    public static CalcException Domain() => new("domain");

    /// <summary>Units that do not convert, or a unit where none is allowed.</summary>
    public static CalcException Units() => new("units");

    /// <summary>A result too large to show (fend would run out of time or exceed 50 characters).</summary>
    public static CalcException TooLarge() => new("too large");

    /// <summary>Valid, but this port does not do it; never a guess.</summary>
    public static CalcException Unsupported() => new("unsupported");
}

/// <summary>Big-integer helpers fend's numbers need: radix text, fend's <c>as_f64</c>, and Rust's <c>f64 as u128</c>.</summary>
internal static class CalcInt
{
    private const string Alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";

    /// <summary>Bits in the magnitude; 0 for zero.</summary>
    public static int Bits(BigInteger value) => (int)BigInteger.Abs(value).GetBitLength();

    /// <summary>The value as a <c>long</c>, when it fits.</summary>
    public static long? AsLong(BigInteger value) => value >= long.MinValue && value <= long.MaxValue ? (long)value : null;

    /// <summary>Digits in <paramref name="radix"/> (2 to 36, any case); null when one is not a digit of that radix or there are none.</summary>
    public static BigInteger? Parse(string digits, int radix)
    {
        if (digits.Length == 0)
        {
            return null;
        }

        var value = BigInteger.Zero;
        foreach (var character in digits)
        {
            var digit = Alphabet.IndexOf(char.ToLowerInvariant(character), StringComparison.Ordinal);
            if (digit < 0 || digit >= radix)
            {
                return null;
            }

            value = (value * radix) + digit;
        }

        return value;
    }

    /// <summary>The magnitude's digits in <paramref name="radix"/>, lowercase.</summary>
    public static string Text(BigInteger value, int radix)
    {
        var rest = BigInteger.Abs(value);
        if (radix == 10)
        {
            return rest.ToString(CultureInfo.InvariantCulture);
        }

        if (rest.IsZero)
        {
            return "0";
        }

        var digits = new StringBuilder();
        while (!rest.IsZero)
        {
            rest = BigInteger.DivRem(rest, radix, out var digit);
            digits.Insert(0, Alphabet[(int)digit]);
        }

        return digits.ToString();
    }

    /// <summary>fend's <c>as_f64</c>: 64-bit words folded from the top as <c>res * 2^64 + word</c>.</summary>
    public static double AsDouble(BigInteger value)
    {
        var rest = BigInteger.Abs(value);
        List<ulong> words = [];
        while (!rest.IsZero)
        {
            words.Add((ulong)(rest & ulong.MaxValue));
            rest >>= 64;
        }

        var result = 0.0;
        for (var index = words.Count - 1; index >= 0; index--)
        {
            result = (result * Math.ScaleB(1.0, 64)) + words[index];
        }

        return value.Sign < 0 ? -result : result;
    }

    /// <summary>The integer part of a non-negative finite <paramref name="value"/>, saturated at 2^128 - 1 (Rust's <c>as u128</c>).</summary>
    public static BigInteger Truncate(double value) =>
        !double.IsFinite(value) || value < 1 ? BigInteger.Zero
        : value >= Math.ScaleB(1.0, 128) ? (BigInteger.One << 128) - 1
        : new BigInteger(Math.Truncate(value));
}

/// <summary>A reduced fraction with a positive denominator.</summary>
internal readonly record struct CalcRat
{
    /// <summary>A whole number.</summary>
    public CalcRat(BigInteger integer)
    {
        Num = integer;
        Den = BigInteger.One;
    }

    /// <summary><paramref name="numerator"/> / <paramref name="denominator"/>, reduced; the denominator is not zero.</summary>
    public CalcRat(BigInteger numerator, BigInteger denominator)
    {
        var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
        var top = numerator / divisor;
        var bottom = denominator / divisor;
        if (bottom.Sign < 0)
        {
            top = -top;
            bottom = -bottom;
        }

        Num = top;
        Den = bottom;
    }

    /// <summary>0.</summary>
    public static CalcRat Zero { get; } = new(BigInteger.Zero);

    /// <summary>1.</summary>
    public static CalcRat One { get; } = new(BigInteger.One);

    /// <summary>The numerator.</summary>
    public BigInteger Num { get; }

    /// <summary>The denominator, positive.</summary>
    public BigInteger Den { get; }

    /// <summary>True for 0.</summary>
    public bool IsZero => Num.IsZero;

    /// <summary>True below 0.</summary>
    public bool IsNegative => Num.Sign < 0;

    /// <summary>True for a whole number.</summary>
    public bool IsInteger => Den.IsOne;

    /// <summary>The absolute value.</summary>
    public CalcRat Magnitude => new(BigInteger.Abs(Num), Den);

    /// <summary>Rough size in bits, to refuse work fend would never finish.</summary>
    public int Bits => CalcInt.Bits(Num) + CalcInt.Bits(Den);

    /// <summary>fend's <c>into_f64</c>.</summary>
    public double AsDouble => Num.IsZero ? 0 : CalcInt.AsDouble(Num) / CalcInt.AsDouble(Den);

    /// <summary>Sum.</summary>
    public static CalcRat operator +(CalcRat a, CalcRat b) =>
        a.Den == b.Den ? new(a.Num + b.Num, a.Den) : new((a.Num * b.Den) + (b.Num * a.Den), a.Den * b.Den);

    /// <summary>Negation.</summary>
    public static CalcRat operator -(CalcRat a) => new(-a.Num, a.Den);

    /// <summary>Difference.</summary>
    public static CalcRat operator -(CalcRat a, CalcRat b) => a + -b;

    /// <summary>Product.</summary>
    public static CalcRat operator *(CalcRat a, CalcRat b) => new(a.Num * b.Num, a.Den * b.Den);

    /// <summary>Quotient; <paramref name="b"/> is not zero.</summary>
    public static CalcRat operator /(CalcRat a, CalcRat b) => new(a.Num * b.Den, a.Den * b.Num);

    /// <summary>fend's <c>from_f64</c>: <c>i = trunc(|f| * 2^64)</c> as a u128, then <c>(low + high * (2^64 - 1)) / (2^64 - 1)</c>.</summary>
    public static CalcRat FromFendDouble(double value)
    {
        var scaled = CalcInt.Truncate(Math.Abs(value) * Math.ScaleB(1.0, 64));
        var high = scaled >> 64;
        var low = scaled - (high << 64);
        var maxWord = new BigInteger(ulong.MaxValue);
        var numerator = low + (high * maxWord);
        return new(value < 0 ? -numerator : numerator, maxWord);
    }

    /// <summary>Integer power, <paramref name="exponent"/> at least 0.</summary>
    public CalcRat Power(int exponent) => new(BigInteger.Pow(Num, exponent), BigInteger.Pow(Den, exponent));

    /// <summary>Integer power of a non-zero fraction, any sign.</summary>
    public CalcRat SignedPower(int exponent) =>
        exponent >= 0 ? Power(exponent) : new(BigInteger.Pow(Den, -exponent), BigInteger.Pow(Num, -exponent));
}

/// <summary>A real number as fend keeps it: an exact fraction, optionally times pi, and whether it is still exact.</summary>
/// <param name="Rat">The fraction (the factor of pi when <paramref name="Pi"/> is set).</param>
/// <param name="Pi">True when the value is <c>Rat * pi</c>.</param>
/// <param name="Exact">False once anything approximate went in.</param>
internal readonly record struct CalcReal(CalcRat Rat, bool Pi = false, bool Exact = true)
{
    private const int LargestBits = 6000;

    /// <summary>Pi to 50 decimals, for approximating pi multiples.</summary>
    public static CalcRat PiRat { get; } = new(
        BigInteger.Parse("314159265358979323846264338327950288419716939937510", CultureInfo.InvariantCulture),
        BigInteger.Pow(10, 50));

    /// <summary>fend's <c>e</c>: <c>approx. 2718281828459045235/1000000000000000000</c>.</summary>
    public static CalcReal Euler { get; } = new(new CalcRat(BigInteger.Parse("2718281828459045235", CultureInfo.InvariantCulture), BigInteger.Pow(10, 18)), Exact: false);

    /// <summary>The plain fraction: pi multiples approximated.</summary>
    public CalcRat Approximated => Pi ? Rat * PiRat : Rat;

    /// <summary>True for 0.</summary>
    public bool IsZero => Rat.IsZero;

    /// <summary>True when exactly 1 (fend's <c>equals_int(1)</c>).</summary>
    public bool IsOne => !Pi && Rat == CalcRat.One;

    /// <summary>A whole number.</summary>
    public static CalcReal Of(long value) => new(new CalcRat(value));

    /// <summary>Sum.</summary>
    public static CalcReal operator +(CalcReal a, CalcReal b) =>
        a.Pi == b.Pi ? new(a.Rat + b.Rat, a.Pi, a.Exact && b.Exact) : new(a.Approximated + b.Approximated, Exact: false);

    /// <summary>Negation.</summary>
    public static CalcReal operator -(CalcReal a) => new(-a.Rat, a.Pi, a.Exact);

    /// <summary>Difference.</summary>
    public static CalcReal operator -(CalcReal a, CalcReal b) => a + -b;

    /// <summary>Product.</summary>
    public static CalcReal operator *(CalcReal a, CalcReal b) =>
        a.Pi && b.Pi ? new(a.Approximated * b.Approximated, Exact: false) : new(a.Rat * b.Rat, a.Pi || b.Pi, a.Exact && b.Exact);

    /// <summary>Quotient; throws on division by zero.</summary>
    public static CalcReal operator /(CalcReal a, CalcReal b) =>
        b.IsZero ? throw CalcException.DivideByZero()
        : b.Pi ? new(a.Approximated / b.Approximated, Exact: false)
        : new(a.Rat / b.Rat, a.Pi, a.Exact && b.Exact);

    /// <summary>fend's <c>Real::pow</c> and <c>BigRat::pow</c>.</summary>
    public CalcReal Power(CalcReal exponent)
    {
        if (!exponent.Pi && exponent.Rat == CalcRat.One)
        {
            return this;
        }

        if (!Pi && Rat == CalcRat.One)
        {
            return new(CalcRat.One, Exact: Exact);
        }

        var combinedExact = Exact && exponent.Exact && !Pi && !exponent.Pi;
        var (value, exact) = RatPower(Approximated, exponent.Approximated);
        return new(value, Exact: combinedExact && exact);
    }

    private static (CalcRat Value, bool Exact) RatPower(CalcRat value, CalcRat exponent)
    {
        if (!value.IsZero && value.IsNegative && !exponent.IsInteger)
        {
            throw CalcException.Domain();
        }

        if (exponent.IsNegative)
        {
            var inverse = RatPower(value, -exponent);
            return inverse.Value.IsZero ? throw CalcException.DivideByZero() : (CalcRat.One / inverse.Value, inverse.Exact);
        }

        if (value.IsZero && exponent.IsZero)
        {
            throw CalcException.Domain();
        }

        if (CalcInt.AsLong(exponent.Num) is not { } n || n > 100_000 || (long)value.Bits * Math.Max(n, 1) > LargestBits)
        {
            throw CalcException.TooLarge();
        }

        var raised = value.Power((int)n);
        if (exponent.IsInteger)
        {
            return (raised, true);
        }

        return CalcInt.AsLong(exponent.Den) is { } root && root <= 64 ? RootN(raised, (int)root) : throw CalcException.TooLarge();
    }

    /// <summary>fend's <c>BigRat::root_n</c> for a non-negative fraction.</summary>
    private static (CalcRat Value, bool Exact) RootN(CalcRat value, int n)
    {
        if (value.IsZero || n == 1)
        {
            return (value, true);
        }

        var numRoot = FloorRoot(value.Num, n);
        var denRoot = FloorRoot(value.Den, n);
        var numExact = BigInteger.Pow(numRoot, n) == value.Num;
        var denExact = BigInteger.Pow(denRoot, n) == value.Den;
        if (numExact && denExact)
        {
            return (new(numRoot, denRoot), true);
        }

        var top = numExact ? new CalcRat(numRoot) : IterRoot(value.Num, n);
        var bottom = denExact ? new CalcRat(denRoot) : IterRoot(value.Den, n);
        return (top / bottom, false);
    }

    /// <summary>The largest integer whose <paramref name="n"/>-th power is at most <paramref name="value"/> (positive).</summary>
    private static BigInteger FloorRoot(BigInteger value, int n)
    {
        var low = BigInteger.Zero;
        var high = BigInteger.One << ((CalcInt.Bits(value) / n) + 1);
        while (low < high)
        {
            var middle = (low + high + 1) >> 1;
            if (BigInteger.Pow(middle, n) <= value)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    /// <summary>
    /// fend's <c>iter_root_n</c> for an integer that is no perfect <paramref name="n"/>-th power. Its 50 bisection steps over fractions,
    /// between floor(root) and floor(root) + 1, always end on <c>(2t + 1) / 2^51</c> with <c>t</c> the floor root of
    /// <c>value * 2^(50n)</c>; computed on integers, as the fraction steps are the slowest part of <c>sqrt(2)</c>.
    /// </summary>
    private static CalcRat IterRoot(BigInteger value, int n) =>
        new((FloorRoot(value << (50 * n), n) << 1) + 1, BigInteger.One << 51);

    private static CalcRat FromDouble(double value) => double.IsFinite(value) ? CalcRat.FromFendDouble(value) : throw CalcException.Domain();

    /// <summary><c>6 * Rat</c> when it is a whole number that fits, for the exact table of sin and cos at multiples of pi/6.</summary>
    private long? Sixths
    {
        get
        {
            var scaled = Rat * new CalcRat(6);
            return scaled.IsInteger ? CalcInt.AsLong(scaled.Num) : null;
        }
    }

    /// <summary>Sine, exact at multiples of pi/6.</summary>
    public CalcReal Sin()
    {
        if (Pi)
        {
            if (Rat.IsNegative)
            {
                return -new CalcReal(-Rat, true, Exact).Sin();
            }

            switch (Sixths % 12)
            {
                case 0 or 6:
                    return new(CalcRat.Zero, Exact: Exact);
                case 1 or 5:
                    return new(new CalcRat(1, 2), Exact: Exact);
                case 3:
                    return new(CalcRat.One, Exact: Exact);
                case 7 or 11:
                    return new(new CalcRat(-1, 2), Exact: Exact);
                case 9:
                    return new(new CalcRat(-1), Exact: Exact);
            }
        }

        var value = Approximated;
        return value.IsZero ? new(CalcRat.Zero, Exact: Exact) : new(FromDouble(Math.Sin(value.AsDouble)), Exact: false);
    }

    /// <summary>Cosine, exact at multiples of pi/6.</summary>
    public CalcReal Cos()
    {
        if (Pi)
        {
            if (Rat.IsNegative)
            {
                return new CalcReal(-Rat, true, Exact).Cos();
            }

            switch (Sixths % 12)
            {
                case 0:
                    return new(CalcRat.One, Exact: Exact);
                case 2 or 10:
                    return new(new CalcRat(1, 2), Exact: Exact);
                case 3 or 9:
                    return new(CalcRat.Zero, Exact: Exact);
                case 4 or 8:
                    return new(new CalcRat(-1, 2), Exact: Exact);
                case 6:
                    return new(new CalcRat(-1), Exact: Exact);
            }
        }

        var value = Approximated;
        return value.IsZero ? new(CalcRat.One, Exact: Exact) : new(FromDouble(Math.Cos(value.AsDouble)), Exact: false);
    }

    /// <summary>Tangent: sine over cosine.</summary>
    public CalcReal Tan() => Sin() / Cos();

    /// <summary>fend's <c>BigRat::log2</c>: <c>from_f64(log2(num) - log2(den))</c>.</summary>
    private static CalcRat Log2Rat(CalcRat value) =>
        value.IsNegative || value.IsZero ? throw CalcException.Domain() : FromDouble(Log2Big(value.Num) - Log2Big(value.Den));

    /// <summary>fend's <c>BigUint::log2</c>.</summary>
    private static double Log2Big(BigInteger value)
    {
        var bits = CalcInt.Bits(value);
        var fraction = value << 1;
        var divisor = BigInteger.One << bits;
        while (CalcInt.Bits(fraction) > 1023 || CalcInt.Bits(divisor) > 1023)
        {
            fraction >>= 1;
            divisor >>= 1;
        }

        return bits - 1 + Math.Log2(CalcInt.AsDouble(fraction) / CalcInt.AsDouble(divisor));
    }

    /// <summary>Natural logarithm.</summary>
    public CalcReal Ln()
    {
        var value = Approximated;
        return value == CalcRat.One ? new(CalcRat.Zero, Exact: Exact) : new(Log2Rat(value) / FromDouble(1.4426950408889634), Exact: false);
    }

    /// <summary>Base-2 logarithm.</summary>
    public CalcReal Log2() => new(Log2Rat(Approximated), Exact: false);

    /// <summary>Base-10 logarithm.</summary>
    public CalcReal Log10() => new(Log2Rat(Approximated) / FromDouble(3.321928094887362), Exact: false);

    /// <summary><c>e^this</c>, as fend defines <c>exp</c>.</summary>
    public CalcReal Exp() => Euler.Power(this);

    /// <summary>floor, ceil and round through a double, as fend does.</summary>
    public CalcReal Rounded(Func<double, double> rule) => new(FromDouble(rule(Approximated.AsDouble)), Exact: Exact);

    /// <summary>The absolute value.</summary>
    public CalcReal Abs() => new(Rat.Magnitude, Pi, Exact);

    /// <summary><c>n!</c> for a whole <c>n</c> of at least 0.</summary>
    public CalcReal Factorial()
    {
        var value = Approximated;
        if (!value.IsInteger || value.IsNegative)
        {
            throw CalcException.Domain();
        }

        if (CalcInt.AsLong(value.Num) is not { } n || n > 60)
        {
            throw CalcException.TooLarge();
        }

        var result = BigInteger.One;
        for (var factor = 2; factor <= n; factor++)
        {
            result *= factor;
        }

        return new(new CalcRat(result), Exact: Exact && !Pi);
    }
}

/// <summary>
/// fend's decimal formatting (<c>BigRat::format_as_decimal</c> and <c>format_nonrecurring</c>), rounding quirks included: an exact fraction
/// that ends in the base prints every digit; anything else prints at most 10 places, rounded half up, trailing zeros dropped unless a
/// carry wrote them.
/// </summary>
internal static class CalcFormat
{
    private const string Alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";

    /// <summary>The digits of <paramref name="value"/> in <paramref name="radix"/>, and whether they are the whole value (false when cut or approximate).</summary>
    public static (string Text, bool Complete) Number(CalcReal value, int radix = 10)
    {
        var rat = value.Approximated;
        var allDigits = value.Exact && !value.Pi && Terminates(rat.Den, radix);
        var negative = rat.IsNegative;
        var integerPart = BigInteger.DivRem(BigInteger.Abs(rat.Num), rat.Den, out var current);
        var integerText = CalcInt.Text(integerPart, radix);
        var index = 0;
        var pendingZeros = 0;
        var started = false;
        var output = new StringBuilder();
        while (!current.IsZero)
        {
            if (!allDigits && index == 10)
            {
                var roundUp = !(current + current < rat.Den);
                return Finish(output.ToString(), started, negative, integerPart, integerText, roundUp, radix, false);
            }

            var digit = (int)BigInteger.DivRem(current * radix, rat.Den, out current);
            if (digit == 0)
            {
                pendingZeros++;
            }
            else
            {
                if (!started)
                {
                    started = true;
                    output.Append(integerText).Append('.');
                }

                output.Append('0', pendingZeros).Append(Alphabet[digit]);
                pendingZeros = 0;
            }

            index++;
        }

        return Finish(output.ToString(), started, negative, integerPart, integerText, false, radix, value.Exact && !value.Pi);
    }

    private static (string Text, bool Complete) Finish(string output, bool started, bool negative, BigInteger integerPart, string integerText, bool roundUp, int radix, bool complete)
    {
        var text = output;
        var showMinus = negative;
        if (!started)
        {
            // No non-zero digit printed: the minus goes only with a non-zero integer part.
            text = integerText;
            showMinus = negative && !integerPart.IsZero;
        }

        if (roundUp)
        {
            text = Carry(text, radix);
        }

        return ((showMinus ? "-" : string.Empty) + text, complete);
    }

    /// <summary>Adds one in the last place, carrying through nines (or the base's top digit) and skipping the point.</summary>
    private static string Carry(string text, int radix)
    {
        var characters = new StringBuilder(text);
        for (var index = characters.Length - 1; index >= 0; index--)
        {
            if (characters[index] == '.')
            {
                continue;
            }

            var digit = Alphabet.IndexOf(characters[index], StringComparison.Ordinal);
            if (digit < 0)
            {
                return characters.Insert(index + 1, '1').ToString();
            }

            if (digit + 1 < radix)
            {
                characters[index] = Alphabet[digit + 1];
                return characters.ToString();
            }

            characters[index] = '0';
        }

        return characters.Insert(0, '1').ToString();
    }

    /// <summary>True when <paramref name="den"/> has no prime factor that <paramref name="radix"/> lacks, so the expansion ends.</summary>
    public static bool Terminates(BigInteger den, int radix)
    {
        var rest = den;
        while (!rest.IsOne)
        {
            var common = BigInteger.GreatestCommonDivisor(rest, radix);
            if (common.IsOne)
            {
                return false;
            }

            rest /= common;
        }

        return true;
    }
}
