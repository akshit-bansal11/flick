using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;

namespace Flick;

/// <summary>A currency question: "250 usd in inr", "$20 in inr".</summary>
internal sealed record MathAsk(double Amount, string From, string To);

/// <summary>One day of ECB reference rates: units of each currency per euro (<c>math/rates.rs</c>).</summary>
/// <param name="Date">ECB reference date, <c>YYYY-MM-DD</c>.</param>
/// <param name="FetchedAt">Fetch time, Unix ms.</param>
/// <param name="PerEur">Currency code to units per EUR; always holds EUR = 1. Never edited after parsing.</param>
internal sealed partial record MathRates(string Date, long FetchedAt, Dictionary<string, double> PerEur)
{
    /// <summary>ECB daily reference rates, HTTPS only.</summary>
    public const string Url = "https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml";

    private const long DayMs = 86_400_000;

    /// <summary>
    /// Parses the ECB daily XML. Malformed XML throws <see cref="XmlException"/>; no dated <c>Cube</c> or no rates in it throws
    /// <see cref="InvalidDataException"/>. Document type declarations are refused.
    /// </summary>
    public static MathRates Parse(string xml, long fetchedAt)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            throw new InvalidDataException("no rates");
        }

        string? date = null;
        var perEur = new Dictionary<string, double>(StringComparer.Ordinal);
        using (var text = new StringReader(xml))
        using (var reader = XmlReader.Create(text, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
        {
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Cube")
                {
                    continue;
                }

                date = reader.GetAttribute("time") ?? date;
                if (reader.GetAttribute("currency") is { } currency
                    && double.TryParse(reader.GetAttribute("rate"), NumberStyles.Float, CultureInfo.InvariantCulture, out var rate)
                    && rate > 0 && double.IsFinite(rate))
                {
                    perEur[currency.ToUpperInvariant()] = rate;
                }
            }
        }

        if (date is null || perEur.Count == 0)
        {
            throw new InvalidDataException("no rates");
        }

        perEur["EUR"] = 1;
        return new(date, fetchedAt, perEur);
    }

    /// <summary>Two decimals, four under 1: "1234.50 USD", "0.5000 INR".</summary>
    public static string Format(double value, string code) =>
        value.ToString(Math.Abs(value) >= 1 ? "F2" : "F4", CultureInfo.InvariantCulture) + " " + code;

    /// <summary><paramref name="amount"/> of <paramref name="from"/> in <paramref name="to"/>; null for an unknown currency.</summary>
    public double? Convert(double amount, string from, string to) =>
        PerEur.TryGetValue(to, out var target) && PerEur.TryGetValue(from, out var source) ? amount * target / source : null;

    /// <summary>Whole days since the fetch, 0 when <paramref name="nowMs"/> is earlier.</summary>
    public long AgeDays(long nowMs) => Math.Max(0, unchecked(nowMs - FetchedAt) / DayMs);

    /// <summary>"rates from 3 days ago" once the fetch is over two days old, else the ECB date.</summary>
    public string Subtitle(string typed, long nowMs)
    {
        var age = AgeDays(nowMs);
        return age > 2
            ? string.Create(CultureInfo.InvariantCulture, $"{typed} · rates from {age} days ago")
            : $"{typed} · ECB rates {Date}";
    }

    /// <summary>Parses "250 usd in inr", "$20 in inr", "₹500 to usd" against the known currencies.</summary>
    public MathAsk? Ask(string text)
    {
        var match = Question().Match(text.Trim());
        if (!match.Success)
        {
            return null;
        }

        var symbol = match.Groups["fs"];
        var word = match.Groups["fw"];
        if (symbol.Success && word.Success)
        {
            return null;
        }

        var typed = symbol.Success ? symbol.Value : word.Success ? word.Value : null;
        return typed is not null
            && double.TryParse(match.Groups["n"].Value.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount)
            && Code(typed) is { } from && Code(match.Groups["to"].Value) is { } to
            ? new MathAsk(amount, from, to)
            : null;
    }

    /// <summary>A symbol, word or ISO code as a code with a rate.</summary>
    private string? Code(string token)
    {
        var mapped = token.ToLowerInvariant() switch
        {
            "$" or "dollar" or "dollars" => "USD",
            "€" or "euro" or "euros" => "EUR",
            "₹" or "rupee" or "rupees" => "INR",
            "£" or "pound" or "pounds" => "GBP",
            "¥" or "yen" => "JPY",
            _ => token.ToUpperInvariant(),
        };
        return PerEur.ContainsKey(mapped) ? mapped : null;
    }

    // A comma only groups thousands (1,500), so a decimal comma (1,5) is not a number here.
    [GeneratedRegex(@"^(?:(?<fs>[$€₹£¥])\s*)?(?<n>(?:(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]+)?|\.[0-9]+))(?:\s*(?<fw>\p{L}+|[$€₹£¥]))?\s+(?:in|to|as)\s+(?<to>\p{L}+|[$€₹£¥])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Question();
}
