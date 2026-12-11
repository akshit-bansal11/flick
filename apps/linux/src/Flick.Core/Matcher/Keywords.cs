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
    public static bool OneEdit(string a, string b) => OneEdit(Lower(a), Lower(b));

    /// <summary>
    /// Scores a query against one keyword (alias): exact 1.0, prefix 0.95, a later word's prefix 0.6, then fuzzy tiers (subsequence 0.45,
    /// one edit 0.4) that need a query of at least 3 characters. A multi-word query must match the keyword's words one by one; the worst
    /// word sets the score. Null when it does not match.
    /// </summary>
    public static float? Score(string query, string keyword) => Score(new QueryForm(query), new KeywordForm(keyword));

    /// <summary>
    /// <see cref="Score(string, string)"/> on prepared forms: a list scored on every keystroke prepares its keywords once and the query once
    /// per call, so the scoring itself allocates nothing.
    /// </summary>
    public static float? Score(QueryForm query, KeywordForm keyword)
    {
        var q = query.Whole;
        if (q.Text.Length == 0)
        {
            return null;
        }

        if (q.Text == keyword.Text)
        {
            return 1.0f;
        }

        if (keyword.Text.StartsWith(q.Text, StringComparison.Ordinal))
        {
            return 0.95f;
        }

        var keywordWords = keyword.Words;
        for (var i = 1; i < keywordWords.Length; i++)
        {
            if (keywordWords[i].Text.StartsWith(q.Text, StringComparison.Ordinal))
            {
                return 0.6f;
            }
        }

        if (q.Points.Length < 3)
        {
            return null;
        }

        var queryWords = query.Words;
        if (queryWords.Length == 1)
        {
            // A single word: also try the keyword with its spaces removed ("shtdwn" in "shut down").
            if (IsSubsequence(queryWords[0].Points, keyword.Joined))
            {
                return 0.45f;
            }

            return BestWordFuzzy(queryWords[0], keywordWords);
        }

        var worst = 1.0f;
        foreach (var queryWord in queryWords)
        {
            if (BestWordFuzzy(queryWord, keywordWords) is not { } best)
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

    // The best fuzzy tier of one query word against any keyword word; null when none matches.
    private static float? BestWordFuzzy(Part q, Part[] words)
    {
        float? best = null;
        foreach (var w in words)
        {
            if (WordFuzzy(q, w) is { } score && (best is null || score > best))
            {
                best = score;
            }
        }

        return best;
    }

    // The fuzzy tier of one query word against one keyword word: prefix or subsequence 0.45, one edit 0.4.
    private static float? WordFuzzy(Part q, Part w)
    {
        if (w.Text.StartsWith(q.Text, StringComparison.Ordinal))
        {
            return 0.45f;
        }

        // A subsequence needs a word at least as long as the query, one edit a word at most one shorter.
        if (q.Points.Length < 3 || w.Points.Length + 1 < q.Points.Length)
        {
            return null;
        }

        if (IsSubsequence(q.Points, w.Points))
        {
            return 0.45f;
        }

        return OneEdit(q.Points, w.Points) ? 0.4f : null;
    }

    private static bool OneEdit(ReadOnlySpan<int> left, ReadOnlySpan<int> right)
    {
        if (Math.Abs(left.Length - right.Length) > 1)
        {
            return false;
        }

        var prefix = 0;
        while (prefix < left.Length && prefix < right.Length && left[prefix] == right[prefix])
        {
            prefix++;
        }

        var l = left[prefix..];
        var r = right[prefix..];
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

    private static bool IsSubsequence(int[] wanted, int[] haystack)
    {
        if (wanted.Length > haystack.Length)
        {
            return false;
        }

        var next = 0;
        for (var i = 0; i < haystack.Length && next < wanted.Length; i++)
        {
            if (haystack[i] == wanted[next])
            {
                next++;
            }
        }

        return next == wanted.Length;
    }

    private static int Count(string text) => text.EnumerateRunes().Count();

    private static int[] Lower(string text) => MatchIndex.CodePoints(text.ToLowerInvariant());

    /// <summary>One lower-cased word and its code points.</summary>
    public sealed class Part
    {
        /// <summary>Prepares one already lower-cased word.</summary>
        public Part(string text)
        {
            Text = text;
            Points = MatchIndex.CodePoints(text);
        }

        /// <summary>The lower-cased text.</summary>
        public string Text { get; }

        /// <summary>The text's code points.</summary>
        public int[] Points { get; }
    }

    /// <summary>A query trimmed, lower-cased and split on white space, once per call.</summary>
    public sealed class QueryForm
    {
        /// <summary>Prepares <paramref name="query"/>.</summary>
        public QueryForm(string query)
        {
            var q = query.Trim().ToLowerInvariant();
            Whole = new Part(q);
            Words = [.. q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word => new Part(word))];
        }

        /// <summary>The whole query.</summary>
        public Part Whole { get; }

        /// <summary>Its words.</summary>
        public Part[] Words { get; }
    }

    /// <summary>A keyword lower-cased, split on spaces and joined without them, once when its list loads.</summary>
    public sealed class KeywordForm
    {
        /// <summary>Prepares <paramref name="keyword"/>.</summary>
        public KeywordForm(string keyword)
        {
            Text = keyword.ToLowerInvariant();
            Words = [.. Text.Split(' ').Select(word => new Part(word))];
            Joined = MatchIndex.CodePoints(Text.Replace(" ", string.Empty, StringComparison.Ordinal));
        }

        /// <summary>The lower-cased keyword.</summary>
        public string Text { get; }

        /// <summary>Its space-separated words, empty ones kept.</summary>
        public Part[] Words { get; }

        /// <summary>The code points of the keyword with its spaces removed.</summary>
        public int[] Joined { get; }
    }
}
