namespace Flick;

/// <summary>
/// Folders the file scan never enters. Entries use the syntax of <c>[apps] skip</c> (<see cref="SkipRules"/>) with <c>/</c> or <c>\</c> as the
/// separator: a drive-less pattern whose segments match any run of consecutive folder names (<c>node_modules</c>, <c>*cache*</c>,
/// <c>target/*/deps</c>), <c>*</c> standing for part of one name and the match ignoring case; or an absolute folder (<c>/mnt/games</c>)
/// that excludes itself and everything below it. Drive entries mean nothing here and are ignored. Matching is linear in the length of
/// the path and the pattern: no backtracking.
/// </summary>
internal sealed class SkipMatcher
{
    /// <summary>What a scan leaves out whatever the config says, in the same syntax. Names that start with a dot are hidden and never indexed.</summary>
    public static IReadOnlyList<string> Builtin { get; } =
    [
        "node_modules",
        "site-packages",
        "target/*/deps",
        "target/*/build",
        "target/*/incremental",
    ];

    private readonly List<string> prefixes = [];
    private readonly List<string[]> patterns = [];

    /// <summary>A matcher over <paramref name="entries"/>. Unusable entries (empty, an empty segment, only <c>*</c>, a drive) are ignored, so an unchecked list can neither crash nor exclude everything.</summary>
    public SkipMatcher(IEnumerable<string> entries)
    {
        foreach (var raw in entries)
        {
            var entry = raw.Trim().Replace('\\', '/').TrimEnd('/');
            if (entry.Length == 0 || (entry.Length >= 2 && entry[1] == ':' && char.IsAsciiLetter(entry[0])))
            {
                continue;
            }

            if (entry[0] == '/')
            {
                prefixes.Add(entry);
                continue;
            }

            var segments = entry.ToLowerInvariant().Split('/');
            if (segments.Any(s => s.Length == 0) || segments.All(s => s.All(c => c == '*')))
            {
                continue;
            }

            patterns.Add(segments);
        }
    }

    /// <summary>Whether the folder at the absolute <paramref name="path"/> is excluded: it lies in or is an excluded folder, or a pattern matches its last folder names (ancestors were already tested while walking down).</summary>
    public bool ExcludesDir(string path)
    {
        if (prefixes.Count == 0 && patterns.Count == 0)
        {
            return false;
        }

        var trimmed = path.TrimEnd('/');
        if (prefixes.Any(p => trimmed == p || trimmed.StartsWith(p + "/", StringComparison.Ordinal)))
        {
            return true;
        }

        if (patterns.Count == 0)
        {
            return false;
        }

        // The folder names of the path.
        var names = trimmed.ToLowerInvariant().Split('/', StringSplitOptions.RemoveEmptyEntries);
        return patterns.Any(pattern => pattern.Length <= names.Length && Ends(pattern, names));
    }

    // Whether the last segments of the path are matched by the pattern, segment by segment from the end.
    private static bool Ends(string[] pattern, string[] names)
    {
        for (var i = 1; i <= pattern.Length; i++)
        {
            if (!Glob(pattern[^i], names[^i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether <paramref name="text"/> matches <paramref name="pattern"/>, where <c>*</c> matches any run of characters (both lower case). Linear: the pieces between stars are found left to right.</summary>
    internal static bool Glob(string pattern, string text)
    {
        var pieces = pattern.Split('*');
        if (!text.StartsWith(pieces[0], StringComparison.Ordinal))
        {
            return false;
        }

        var rest = text.AsSpan(pieces[0].Length);
        if (pieces.Length == 1)
        {
            return rest.IsEmpty;
        }

        for (var i = 1; i < pieces.Length - 1; i++)
        {
            var at = rest.IndexOf(pieces[i], StringComparison.Ordinal);
            if (at < 0)
            {
                return false;
            }

            rest = rest[(at + pieces[i].Length)..];
        }

        return rest.EndsWith(pieces[^1], StringComparison.Ordinal);
    }
}
