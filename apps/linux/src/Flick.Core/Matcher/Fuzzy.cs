using System.Runtime.CompilerServices;
using System.Text;

namespace Flick;

/// <summary>One scored hit: the index of the haystack and its score, higher is better.</summary>
internal readonly record struct Scored(int Index, int Score);

/// <summary>The class of a character, for the boundary bonuses.</summary>
internal enum CharClass
{
    /// <summary>Whitespace.</summary>
    White,

    /// <summary>Punctuation and symbols.</summary>
    NonWord,

    /// <summary>A path or list delimiter.</summary>
    Delimiter,

    /// <summary>A lower-case letter.</summary>
    Lower,

    /// <summary>An upper-case letter.</summary>
    Upper,

    /// <summary>A letter without case.</summary>
    Letter,

    /// <summary>A decimal digit.</summary>
    Number,
}

/// <summary>
/// Haystacks converted once, when the list changes, into UTF-32 code points (<c>int[]</c>), their case-folded copies and the
/// per-character bonuses of the matcher, so a keystroke does no conversion. Port of <c>MatchIndex</c> in
/// <c>crates/launcher-core/src/matcher.rs</c>.
/// </summary>
internal sealed class MatchIndex
{
    private readonly int[][] raw;
    private readonly int[][] folded;
    private readonly byte[][] bonus;

    /// <summary>Converts every haystack. <paramref name="paths"/> tunes the bonuses for file paths (Find mode).</summary>
    public MatchIndex(IReadOnlyList<string> haystacks, bool paths = false)
    {
        raw = new int[haystacks.Count][];
        folded = new int[haystacks.Count][];
        bonus = new byte[haystacks.Count][];
        for (var i = 0; i < haystacks.Count; i++)
        {
            raw[i] = CodePoints(haystacks[i]);
            folded[i] = Fold(raw[i]);
            bonus[i] = Bonuses(raw[i], paths);
        }
    }

    /// <summary>Number of haystacks.</summary>
    public int Count => raw.Length;

    /// <summary>The code points of <paramref name="text"/>.</summary>
    internal static int[] CodePoints(string text)
    {
        var points = new List<int>(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            points.Add(rune.Value);
        }

        return [.. points];
    }

    /// <summary>The lower-cased copy of <paramref name="points"/> (simple case folding, one code point to one).</summary>
    internal static int[] Fold(int[] points)
    {
        var result = new int[points.Length];
        for (var i = 0; i < points.Length; i++)
        {
            result[i] = Rune.ToLowerInvariant(new Rune(points[i])).Value;
        }

        return result;
    }

    internal int[] Raw(int index) => raw[index];

    internal int[] Folded(int index) => folded[index];

    internal byte[] Bonus(int index) => bonus[index];

    private static byte[] Bonuses(int[] points, bool paths)
    {
        var result = new byte[points.Length];
        var previous = paths ? CharClass.Delimiter : CharClass.White;
        for (var i = 0; i < points.Length; i++)
        {
            var current = Classify(points[i], paths);
            result[i] = FuzzyMatcher.BonusFor(previous, current, paths);
            previous = current;
        }

        return result;
    }

    private static CharClass Classify(int codePoint, bool paths)
    {
        var rune = new Rune(codePoint);
        if (Rune.IsWhiteSpace(rune))
        {
            return CharClass.White;
        }

        if (codePoint == '/' || (!paths && codePoint is ',' or ':' or ';' or '|'))
        {
            return CharClass.Delimiter;
        }

        if (Rune.IsLower(rune))
        {
            return CharClass.Lower;
        }

        if (Rune.IsUpper(rune))
        {
            return CharClass.Upper;
        }

        if (Rune.IsDigit(rune))
        {
            return CharClass.Number;
        }

        return Rune.IsLetter(rune) ? CharClass.Letter : CharClass.NonWord;
    }
}

/// <summary>
/// Fuzzy matcher for app and command names (prefix matches preferred) and, with <c>paths</c>, file paths. The scoring is the
/// well-known fzf/nucleo family: every query character must appear in order (smart case: case-sensitive only when the query holds a
/// capital); a matched character scores 16, plus a bonus when it starts a word, follows a delimiter or a lower-to-upper step, plus 4 for
/// each character that directly follows its predecessor; a gap costs 3 and 1 more per extra character; the first character's bonus
/// counts double and a match near the start gets up to 8 more (<c>prefer_prefix</c>). A query of several words (split on spaces) needs
/// every word to match, and their scores add. A word takes nucleo's <c>^ $ ' !</c> operators (prefix, postfix, substring, exclude); it
/// does not strip diacritics.
/// Port of <c>FuzzyMatcher</c> in <c>crates/launcher-core/src/matcher.rs</c>; the scores are this matcher's own, the shared vectors pin
/// order constraints, not numbers.
/// </summary>
internal sealed class FuzzyMatcher
{
    private const int ScoreMatch = 16;
    private const int GapStart = 3;
    private const int GapExtension = 1;
    private const int BonusBoundary = ScoreMatch / 2;
    private const int BonusCamel = BonusBoundary - GapStart;
    private const int BonusConsecutive = GapStart + GapExtension;
    private const int MaxPrefixBonus = BonusBoundary;
    private const int Impossible = -1_000_000;

    /// <summary>The longest query <see cref="PerfectScore"/> scores in full; far past any app name.</summary>
    public const int PerfectChars = 256;

    private readonly bool paths;
    private int[] previousRow = [];
    private int[] currentRow = [];

    /// <summary>A matcher for names, or for paths when <paramref name="paths"/> is true (build the <see cref="MatchIndex"/> the same way).</summary>
    public FuzzyMatcher(bool paths = false) => this.paths = paths;

    /// <summary>The bonus for a character of class <paramref name="current"/> that follows one of class <paramref name="previous"/>.</summary>
    internal static byte BonusFor(CharClass previous, CharClass current, bool paths)
    {
        var white = paths ? BonusBoundary + 1 : BonusBoundary + 2;
        var delimiter = BonusBoundary + 1;
        var isWord = current is CharClass.Lower or CharClass.Upper or CharClass.Letter or CharClass.Number;
        if (!isWord)
        {
            return (byte)(current == CharClass.White ? white : BonusBoundary);
        }

        return (byte)(previous switch
        {
            CharClass.White => white,
            CharClass.Delimiter => delimiter,
            CharClass.NonWord => BonusBoundary,
            CharClass.Lower when current == CharClass.Upper => BonusCamel,
            not CharClass.Number when current == CharClass.Number => BonusCamel,
            _ => 0,
        });
    }

    /// <summary>
    /// The score of <paramref name="query"/> matched against itself: the ceiling a haystack hit can reach, so callers can scale scores on
    /// one absolute scale. 0 for an empty query. A query longer than <see cref="PerfectChars"/> is scored on its first
    /// <see cref="PerfectChars"/> characters only: matched against itself every word is a row of the score table over the whole query, so the
    /// full score costs the square of its length (5,000 pasted characters took tens of milliseconds a keystroke). Callers take the larger of
    /// this and their best hit, so a lower ceiling never lets a hit score past it.
    /// </summary>
    public int PerfectScore(string query)
    {
        if (query.Length > PerfectChars)
        {
            query = query[..(char.IsHighSurrogate(query[PerfectChars - 1]) ? PerfectChars - 1 : PerfectChars)];
        }

        if (Atoms(query).Length == 0)
        {
            return 0;
        }

        var index = new MatchIndex([query], paths);
        return ScoreAll(Atoms(query), index, 0) ?? 0;
    }

    /// <summary>
    /// The best <paramref name="k"/> hits for <paramref name="query"/>, best first (ties: lower index first). An empty query returns
    /// nothing; callers show most-used. <paramref name="accept"/>, when given, is asked about each haystack first and skips those it refuses.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public List<Scored> TopK(string query, MatchIndex index, int k, Func<int, bool>? accept = null)
    {
        // This and the scoring methods are optimised on first call: a launcher answers a few keystrokes, long before tiered compilation would promote them.
        var atoms = Atoms(query);
        if (atoms.Length == 0 || k <= 0)
        {
            return [];
        }

        // Min-heap: the worst hit (lowest score, then highest index) is on top and is the one evicted.
        var heap = new PriorityQueue<Scored, long>();
        for (var i = 0; i < index.Count; i++)
        {
            if (accept is not null && !accept(i))
            {
                continue;
            }

            if (ScoreAll(atoms, index, i) is not { } score)
            {
                continue;
            }

            // Full and no better than the worst kept hit (a tie loses on its later index): nothing to do.
            if (heap.Count == k && heap.TryPeek(out var worst, out _) && score <= worst.Score)
            {
                continue;
            }

            heap.Enqueue(new Scored(i, score), (((long)score) << 32) | (uint)(int.MaxValue - i));
            if (heap.Count > k)
            {
                heap.Dequeue();
            }
        }

        var hits = new List<Scored>(heap.Count);
        while (heap.Count > 0)
        {
            hits.Add(heap.Dequeue());
        }

        hits.Reverse();
        return hits;
    }

    /// <summary>The score of <paramref name="query"/> against haystack <paramref name="i"/> alone; null when it does not match.</summary>
    public int? Score(string query, MatchIndex index, int i) => Atoms(query) is { Length: > 0 } atoms ? ScoreAll(atoms, index, i) : null;

    private static Atom[] Atoms(string query) =>
        [.. query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ParseAtom).OfType<Atom>()];

    /// <summary>
    /// One word with nucleo's syntax resolved, as the Mac port's <c>Pattern.swift</c> does: <c>!</c> excludes (as a substring),
    /// <c>^</c> anchors at the start, <c>'</c> asks for the characters side by side, a trailing <c>$</c> anchors at the end. Null when
    /// nothing is left.
    /// </summary>
    private static Atom? ParseAtom(string word)
    {
        var negated = word.StartsWith('!');
        var text = negated ? word[1..] : word;
        var kind = AtomKind.Fuzzy;
        if (text.StartsWith('^'))
        {
            kind = AtomKind.Prefix;
            text = text[1..];
        }
        else if (text.StartsWith('\''))
        {
            kind = AtomKind.Substring;
            text = text[1..];
        }

        if (text.EndsWith('$'))
        {
            kind = kind == AtomKind.Prefix ? AtomKind.Exact : AtomKind.Postfix;
            text = text[..^1];
        }

        if (negated && kind == AtomKind.Fuzzy)
        {
            kind = AtomKind.Substring;
        }

        if (text.Length == 0)
        {
            return null;
        }

        var points = MatchIndex.CodePoints(text);
        var caseSensitive = points.Any(p => Rune.IsUpper(new Rune(p)));
        return new Atom(caseSensitive ? points : MatchIndex.Fold(points), caseSensitive, kind, negated);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int? ScoreAll(Atom[] atoms, MatchIndex index, int i)
    {
        var total = 0;
        foreach (var atom in atoms)
        {
            var haystack = atom.CaseSensitive ? index.Raw(i) : index.Folded(i);
            var score = atom.Kind switch
            {
                AtomKind.Fuzzy => ScoreAtom(atom.Points, haystack, index.Bonus(i)),
                AtomKind.Substring => Aligned(atom.Points, haystack, index.Bonus(i), 0, haystack.Length - atom.Points.Length),
                AtomKind.Prefix => Aligned(atom.Points, haystack, index.Bonus(i), 0, 0),
                AtomKind.Postfix => Aligned(atom.Points, haystack, index.Bonus(i), haystack.Length - atom.Points.Length, haystack.Length - atom.Points.Length),
                _ => haystack.Length == atom.Points.Length ? Aligned(atom.Points, haystack, index.Bonus(i), 0, 0) : -1,
            };
            if (atom.Negated)
            {
                if (score >= 0)
                {
                    return null;
                }

                continue;
            }

            if (score < 0)
            {
                return null;
            }

            total += score;
        }

        return total;
    }

    /// <summary>
    /// The best score of <paramref name="needle"/> placed side by side at a start from <paramref name="from"/> to <paramref name="through"/>,
    /// scored as the fuzzy path scores consecutive characters; -1 when it fits nowhere.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int Aligned(int[] needle, int[] haystack, byte[] bonus, int from, int through)
    {
        var best = -1;
        for (var start = Math.Max(from, 0); start <= through && start + needle.Length <= haystack.Length; start++)
        {
            if (!haystack.AsSpan(start, needle.Length).SequenceEqual(needle))
            {
                continue;
            }

            var score = ScoreMatch + (bonus[start] * 2) + Math.Max(0, MaxPrefixBonus - start);
            for (var j = start + 1; j < start + needle.Length; j++)
            {
                score += ScoreMatch + Math.Max((int)bonus[j], BonusConsecutive);
            }

            best = Math.Max(best, Math.Max(score, 1));
        }

        return best;
    }

    /// <summary>The score of one needle in one haystack, or -1 when its characters do not appear in order.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private int ScoreAtom(int[] needle, int[] haystack, byte[] bonus)
    {
        // Cheap reject first, as nucleo's prefilter: each needle character after the previous one, found with a vectorised IndexOf.
        // Most haystacks end here.
        var span = haystack.AsSpan();
        var first = span.IndexOf(needle[0]);
        if (first < 0)
        {
            return -1;
        }

        var at = first;
        for (var i = 1; i < needle.Length; i++)
        {
            var found = span[(at + 1)..].IndexOf(needle[i]);
            if (found < 0)
            {
                return -1;
            }

            at += found + 1;
        }

        // No match can end after the last occurrence of the last needle character, so the columns past it are never needed.
        var end = at + 2 + span[(at + 1)..].LastIndexOf(needle[^1]);
        if (previousRow.Length < end)
        {
            previousRow = new int[haystack.Length];
            currentRow = new int[haystack.Length];
        }

        var previous = previousRow;
        var current = currentRow;
        for (var i = 0; i < needle.Length; i++)
        {
            var gap = Impossible;
            for (var j = first; j < end; j++)
            {
                // Best way to reach column j from a column at least two back, paying the gap in between.
                if (i > 0 && j >= first + 2)
                {
                    gap = Math.Max(gap - GapExtension, previous[j - 2] - GapStart);
                }

                current[j] = Impossible;
                if (haystack[j] != needle[i])
                {
                    continue;
                }

                if (i == 0)
                {
                    current[j] = ScoreMatch + (bonus[j] * 2) + Math.Max(0, MaxPrefixBonus - j);
                    continue;
                }

                var best = Impossible;
                if (j > first && previous[j - 1] > Impossible / 2)
                {
                    best = previous[j - 1] + Math.Max((int)bonus[j], BonusConsecutive);
                }

                if (gap > Impossible / 2)
                {
                    best = Math.Max(best, gap + bonus[j]);
                }

                current[j] = best > Impossible / 2 ? best + ScoreMatch : Impossible;
            }

            (previous, current) = (current, previous);
        }

        var result = Impossible;
        for (var j = first; j < end; j++)
        {
            result = Math.Max(result, previous[j]);
        }

        previousRow = previous;
        currentRow = current;
        return result > Impossible / 2 ? Math.Max(result, 1) : -1;
    }

    private readonly record struct Atom(int[] Points, bool CaseSensitive, AtomKind Kind, bool Negated);
}

/// <summary>How one word of a query is matched.</summary>
internal enum AtomKind
{
    /// <summary>The characters in order, anywhere.</summary>
    Fuzzy,

    /// <summary><c>'text</c>: the characters side by side.</summary>
    Substring,

    /// <summary><c>^text</c>: at the start.</summary>
    Prefix,

    /// <summary><c>text$</c>: at the end.</summary>
    Postfix,

    /// <summary><c>^text$</c>: the whole haystack.</summary>
    Exact,
}
