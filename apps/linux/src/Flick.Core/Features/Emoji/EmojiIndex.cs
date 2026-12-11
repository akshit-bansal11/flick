using System.Globalization;
using System.Text;

namespace Flick;

/// <summary>One emoji or symbol (<c>Row</c> of <c>crates/features/src/emoji/index.rs</c>).</summary>
/// <param name="Hex">Hyphen-joined hex code points as in the data; the id suffix.</param>
/// <param name="Glyph">The character(s) built from <paramref name="Hex"/>.</param>
/// <param name="Name">ASCII-lowercased name.</param>
/// <param name="Keywords">ASCII-lowercased keywords.</param>
/// <param name="Group">Index into the index's group list.</param>
/// <param name="Alt">Alt code as shown (<c>Alt+0169</c>), empty when none.</param>
/// <param name="NameBytes">UTF-8 length of the name, the Rust tie-break.</param>
internal sealed record EmojiRow(string Hex, string Glyph, string Name, string Keywords, int Group, string Alt, int NameBytes)
{
    /// <summary>The characters of the name and keywords as an <see cref="EmojiIndex.LetterMask"/>, built once at load.</summary>
    public ulong Letters { get; } = EmojiIndex.LetterMask(Name) | EmojiIndex.LetterMask(Keywords);
}

/// <summary>
/// The emoji and symbol index: parsed once from the two vendored TSV files, searched by word. Pure; no I/O. A port of
/// <c>crates/features/src/emoji/index.rs</c>.
/// </summary>
internal sealed class EmojiIndex
{
    private const string SmileysGroup = "smileys & emotion";

    private readonly List<string> groups = [];

    private EmojiIndex()
    {
    }

    /// <summary>All rows, in data order.</summary>
    public List<EmojiRow> Rows { get; } = [];

    /// <summary>Lines skipped: too few columns or an invalid code point.</summary>
    public int Skipped { get; private set; }

    /// <summary>
    /// Parses TSV text (<c>hex name keywords group altcode ...</c>). Rows that cannot be read are counted in <see cref="Skipped"/>, never
    /// an error.
    /// </summary>
    public static EmojiIndex Parse(params string[] sources)
    {
        var index = new EmojiIndex();
        foreach (var source in sources)
        {
            foreach (var raw in source.Split('\n'))
            {
                var line = raw.EndsWith('\r') ? raw[..^1] : raw;
                if (line.Trim().Length == 0)
                {
                    continue;
                }

                var cells = line.Split('\t');
                if (Glyph(cells[0]) is not { } glyph || cells.Length < 4)
                {
                    index.Skipped++;
                    continue;
                }

                var group = index.groups.IndexOf(cells[3]);
                if (group < 0)
                {
                    index.groups.Add(cells[3]);
                    group = index.groups.Count - 1;
                }

                var name = AsciiLower(cells[1]);
                index.Rows.Add(new EmojiRow(cells[0], glyph, name, AsciiLower(cells[2]), group, cells.Length > 4 ? cells[4] : string.Empty, Encoding.UTF8.GetByteCount(name)));
            }
        }

        return index;
    }

    /// <summary>Group label of a row, first letter upper-cased.</summary>
    public string GroupLabel(EmojiRow row)
    {
        var group = groups[row.Group];
        return group.Length == 0 ? group : char.ToUpperInvariant(group[0]) + group[1..];
    }

    /// <summary>The first <paramref name="count"/> rows of the smileys group.</summary>
    public IEnumerable<EmojiRow> Smileys(int count)
    {
        var group = groups.IndexOf(SmileysGroup);
        return Rows.Where(row => row.Group == group).Take(count);
    }

    /// <summary>The row with this hex id, or null.</summary>
    public EmojiRow? ByHex(string hex) => Rows.Find(row => row.Hex == hex);

    /// <summary>Rows whose Alt code is <paramref name="code"/> (<c>169</c>) or its four-digit form (<c>0169</c>), four-digit first.</summary>
    public List<EmojiRow> ByAlt(string code)
    {
        var padded = code.PadLeft(4, '0');
        List<EmojiRow> exact = [];
        List<EmojiRow> plain = [];
        foreach (var row in Rows)
        {
            if (!row.Alt.StartsWith("Alt+", StringComparison.Ordinal))
            {
                continue;
            }

            var digits = row.Alt[4..];
            if (digits == padded)
            {
                exact.Add(row);
            }
            else if (digits == code)
            {
                plain.Add(row);
            }
        }

        exact.AddRange(plain);
        return exact;
    }

    /// <summary>
    /// Best <paramref name="limit"/> rows for the words of <paramref name="text"/>: every word must be a word prefix or a substring of the
    /// name or keywords. Exact name beats name prefix beats keyword; ties go to the shorter name, then data order.
    /// </summary>
    public List<EmojiRow> Search(string text, int limit)
    {
        var full = AsciiLower(text.Trim());
        var words = full.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return [];
        }

        ulong need = 0;
        foreach (var word in words)
        {
            need |= LetterMask(word);
        }

        List<(int Score, int At)> hits = [];
        for (var at = 0; at < Rows.Count; at++)
        {
            // A row missing any character of the words cannot match: one AND skips most rows before the substring checks.
            if ((Rows[at].Letters & need) == need && Score(Rows[at], words, full) is { } score)
            {
                hits.Add((score, at));
            }
        }

        hits.Sort((a, b) =>
        {
            var byScore = b.Score.CompareTo(a.Score);
            if (byScore != 0)
            {
                return byScore;
            }

            var byLength = Rows[a.At].NameBytes.CompareTo(Rows[b.At].NameBytes);
            return byLength != 0 ? byLength : a.At.CompareTo(b.At);
        });
        List<EmojiRow> best = [];
        for (var i = 0; i < hits.Count && i < limit; i++)
        {
            best.Add(Rows[hits[i].At]);
        }

        return best;
    }

    /// <summary>
    /// One bit per ASCII letter and digit in <paramref name="text"/> and bit 63 for any other character, so a text whose mask lacks a
    /// bit of a word's mask cannot contain that word.
    /// </summary>
    internal static ulong LetterMask(string text)
    {
        ulong mask = 0;
        foreach (var c in text)
        {
            mask |= c is >= 'a' and <= 'z' ? 1UL << (c - 'a')
                : c is >= '0' and <= '9' ? 1UL << (26 + c - '0')
                : 1UL << 63;
        }

        return mask;
    }

    private static int? Score(EmojiRow row, string[] words, string full)
    {
        var score = 0;
        foreach (var word in words)
        {
            // A word prefix is also a substring, so the two vectorised substring checks reject most rows before any prefix walk.
            var inName = row.Name.Contains(word, StringComparison.Ordinal);
            var inKeywords = row.Keywords.Contains(word, StringComparison.Ordinal);
            if (!inName && !inKeywords)
            {
                return null;
            }

            score += inName && HasPrefix(row.Name, word) ? 4
                : inKeywords && HasPrefix(row.Keywords, word) ? 3
                : inName ? 2
                : 1;
        }

        if (row.Name == full)
        {
            score += 100;
        }
        else if (row.Name.StartsWith(full, StringComparison.Ordinal))
        {
            score += 50;
        }

        return score;
    }

    // True when one of the space-separated words of the haystack starts with the word. No allocation: query() runs on every keystroke.
    private static bool HasPrefix(string hay, string word)
    {
        var rest = hay.AsSpan();
        while (true)
        {
            if (rest.StartsWith(word, StringComparison.Ordinal))
            {
                return true;
            }

            var space = rest.IndexOf(' ');
            if (space < 0)
            {
                return false;
            }

            rest = rest[(space + 1)..];
        }
    }

    // The glyph for hyphen-joined hex code points; null when any part is not a Unicode scalar value.
    private static string? Glyph(string hex)
    {
        var builder = new StringBuilder();
        foreach (var part in hex.Split('-'))
        {
            if (!uint.TryParse(part, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
                || value > int.MaxValue
                || !Rune.TryCreate((int)value, out var rune))
            {
                return null;
            }

            builder.Append(rune.ToString());
        }

        return builder.ToString();
    }

    // Rust's to_ascii_lowercase: only A-Z change.
    private static string AsciiLower(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                span[i] = c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
            }
        });
}
