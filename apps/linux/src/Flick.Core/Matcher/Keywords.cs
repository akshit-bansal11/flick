namespace Flick;

/// <summary>
/// Keyword matching for command aliases and the one-edit typo check, ported tier by tier from <c>keyword_score</c>, <c>word_fuzzy</c> and
/// <c>one_edit</c> in <c>crates/launcher-core/src/matcher.rs</c>.
/// </summary>
internal static class Keywords
{
    /// <summary>
    /// True when <paramref name="a"/> and <paramref name="b"/> are within one Damerau-Levenshtein edit (insert, delete, substitute or
    /// adjacent swap), case-insensitively. Equal strings count as within one edit.
    /// </summary>
    public static bool OneEdit(string a, string b)
    {
        var left = Lower(a);
        var right = Lower(b);
        if (Math.Abs(left.Length - right.Length) > 1)
        {
            return false;
        }

        var prefix = 0;
        while (prefix < left.Length && prefix < right.Length && left[prefix] == right[prefix])
        {
            prefix++;
        }

        var l = left.AsSpan(prefix);
        var r = right.AsSpan(prefix);
        var suffix = 0;
        while (suffix < l.Length && suffix < r.Length && l[^(suffix + 1)] == r[^(suffix + 1)])
        {
            suffix++;
        }

        l = l[..^suffix];
        r = r[..^suffix];
        return (l.Length, r.Length) switch
        {
            (0, 0) or (1, 0) or (0, 1) or (1, 1) => true,
            (2, 2) => l[0] == r[1] && l[1] == r[0],
            _ => false,
        };
    }

    /// <summary>
    /// Scores a query against one keyword (alias): exact 1.0, prefix 0.95, a later word's prefix 0.6, then fuzzy tiers (subsequence 0.45,
    /// one edit 0.4) that need a query of at least 3 characters. A multi-word query must match the keyword's words one by one; the worst
    /// word sets the score. Null when it does not match.
    /// </summary>
    public static float? Score(string query, string keyword)
    {
        var q = query.Trim().ToLowerInvariant();
        var k = keyword.ToLowerInvariant();
        if (q.Length == 0)
        {
            return null;
        }

        if (q == k)
        {
            return 1.0f;
        }

        if (k.StartsWith(q, StringComparison.Ordinal))
        {
            return 0.95f;
        }

        var keywordWords = k.Split(' ');
        if (keywordWords.Skip(1).Any(w => w.StartsWith(q, StringComparison.Ordinal)))
        {
            return 0.6f;
        }

        if (Count(q) < 3)
        {
            return null;
        }

        var queryWords = q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (queryWords.Length == 1)
        {
            // A single word: also try the keyword with its spaces removed ("shtdwn" in "shut down").
            if (IsSubsequence(queryWords[0], k.Replace(" ", string.Empty, StringComparison.Ordinal)))
            {
                return 0.45f;
            }

            return keywordWords.Select(w => WordFuzzy(queryWords[0], w)).Max();
        }

        var worst = 1.0f;
        foreach (var queryWord in queryWords)
        {
            if (keywordWords.Select(w => WordFuzzy(queryWord, w)).Max() is not { } best)
            {
                return null;
            }

            worst = Math.Min(worst, best);
        }

        return worst;
    }

    /// <summary>
    /// The one keyword the mistyped <paramref name="word"/> is a fuzzy (subsequence or one-edit) match for, as <c>fuzzy_pick</c> in
    /// <c>crates/features/src/search.rs</c>. Prefixes are not accepted, so the fuzzy path never changes what correct or half-typed input
    /// does. A word under 4 characters matches nothing, and a tie between keywords matches nothing.
    /// </summary>
    public static string? FuzzyPick(string word, IEnumerable<string> keywords)
    {
        if (Count(word) < 4)
        {
            return null;
        }

        string? best = null;
        var bestScore = 0f;
        var tie = false;
        foreach (var keyword in keywords)
        {
            if (Score(word, keyword) is not { } score || (score < 1.0f && score >= 0.5f) || (best is not null && score < bestScore))
            {
                continue;
            }

            tie = best is not null && score == bestScore;
            if (!tie)
            {
                best = keyword;
                bestScore = score;
            }
        }

        return tie ? null : best;
    }

    /// <summary>The fuzzy tier of one query word against one keyword word: prefix or subsequence 0.45, one edit 0.4.</summary>
    private static float? WordFuzzy(string q, string w)
    {
        if (w.StartsWith(q, StringComparison.Ordinal))
        {
            return 0.45f;
        }

        if (Count(q) < 3)
        {
            return null;
        }

        if (IsSubsequence(q, w))
        {
            return 0.45f;
        }

        return OneEdit(q, w) ? 0.4f : null;
    }

    private static bool IsSubsequence(string query, string haystack)
    {
        var wanted = MatchIndex.CodePoints(query);
        var next = 0;
        foreach (var rune in haystack.EnumerateRunes())
        {
            if (next < wanted.Length && rune.Value == wanted[next])
            {
                next++;
            }
        }

        return next == wanted.Length;
    }

    private static int Count(string text) => text.EnumerateRunes().Count();

    private static int[] Lower(string text) => MatchIndex.CodePoints(text.ToLowerInvariant());
}
