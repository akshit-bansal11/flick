using System.Text;
using System.Text.RegularExpressions;

namespace Flick;

/// <summary>
/// Log redaction, as <c>crates/launcher-core/src/redact.rs</c>: key-shaped text (the <see cref="SecretDetector"/> patterns plus a whole
/// PEM block) and every registered secret value become <c>[REDACTED]</c> (ADR-011 rule 7). Matches are found on the original text,
/// merged when they overlap or touch, and masked once. Thread-safe.
/// </summary>
internal sealed partial class Redactor
{
    /// <summary>What a match is replaced with.</summary>
    public const string Mask = "[REDACTED]";

    /// <summary>Registered values shorter than this many UTF-8 bytes are ignored (too many false positives), as in Rust.</summary>
    public const int MinSecretBytes = 8;

    private static readonly Regex[] Patterns = [.. SecretDetector.KeyPatterns, PemBlock()];

    private readonly Lock gate = new();
    private readonly List<char[]> literals = [];

    /// <summary>The process-wide redactor the log writes through; the secret store registers every value it saves or reads.</summary>
    public static Redactor Global { get; } = new();

    /// <summary>Registers a literal secret. Values under <see cref="MinSecretBytes"/> bytes are ignored, and a value already registered is not added twice.</summary>
    public void Register(ReadOnlySpan<char> value)
    {
        if (Encoding.UTF8.GetByteCount(value) < MinSecretBytes)
        {
            return;
        }

        lock (gate)
        {
            foreach (var known in literals)
            {
                if (value.SequenceEqual(known))
                {
                    return;
                }
            }

            literals.Add(value.ToArray());
        }
    }

    /// <summary>Forgets every registered value, zeroing the copies.</summary>
    public void UnregisterAll()
    {
        lock (gate)
        {
            foreach (var known in literals)
            {
                Array.Clear(known);
            }

            literals.Clear();
        }
    }

    /// <summary><paramref name="text"/> with key patterns and registered secrets replaced by <see cref="Mask"/>; the same string when nothing matched.</summary>
    public string Redact(string text)
    {
        List<(int Start, int End)> ranges = [];
        lock (gate)
        {
            foreach (var known in literals)
            {
                var from = 0;
                while (from < text.Length)
                {
                    var at = text.AsSpan(from).IndexOf(known);
                    if (at < 0)
                    {
                        break;
                    }

                    ranges.Add((from + at, from + at + known.Length));
                    from += at + known.Length;
                }
            }
        }

        foreach (var pattern in Patterns)
        {
            foreach (Match match in pattern.Matches(text))
            {
                ranges.Add((match.Index, match.Index + match.Length));
            }
        }

        if (ranges.Count == 0)
        {
            return text;
        }

        ranges.Sort();
        var output = new StringBuilder(text.Length);
        var position = 0;
        var current = ranges[0];
        foreach (var (start, end) in ranges.Skip(1))
        {
            if (start <= current.End)
            {
                current.End = Math.Max(current.End, end);
                continue;
            }

            output.Append(text, position, current.Start - position).Append(Mask);
            position = current.End;
            current = (start, end);
        }

        output.Append(text, position, current.Start - position).Append(Mask).Append(text, current.End, text.Length - current.End);
        return output.ToString();
    }

    /// <summary>A PEM private key from its header through its END line, or to the end of the text when the END line is missing.</summary>
    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----.*?(?:-----END [A-Z0-9 ]*PRIVATE KEY-----|\z)", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex PemBlock();
}
