using System.Buffers;
using System.Globalization;

namespace Flick;

/// <summary>Why a skip entry or list was rejected. Never carries the entry text.</summary>
internal enum SkipError
{
    /// <summary>The entry is empty after trimming.</summary>
    Empty,

    /// <summary>The entry is longer than <see cref="SkipRules.MaxLength"/>.</summary>
    TooLong,

    /// <summary>The entry holds a control character.</summary>
    Control,

    /// <summary>The entry has a <c>..</c> segment.</summary>
    ParentDir,

    /// <summary>A UNC, device (<c>\\?\</c>, <c>\\.\</c>) or drive-less rooted path.</summary>
    Unc,

    /// <summary>A character Windows paths cannot hold, <c>:</c> outside the drive, or a wildcard other than <c>*</c>.</summary>
    BadChar,

    /// <summary>An empty or <c>.</c> segment.</summary>
    Malformed,

    /// <summary>The pattern is only <c>*</c>, which would exclude everything.</summary>
    OnlyWildcards,

    /// <summary>A <c>*</c> in an entry that has a drive; only drive-less patterns may use wildcards.</summary>
    WildcardWithDrive,

    /// <summary>More than <see cref="SkipRules.MaxEntries"/> entries.</summary>
    TooMany,
}

/// <summary>
/// The rules for <c>[apps] skip</c> entries, exactly those of <c>validate_skip</c> and <c>sanitize_skip</c> in
/// <c>crates/launcher-core/src/config.rs</c> so one <c>config.toml</c> means the same on every platform. The entry forms are the
/// Windows ones (backslash separators, drive letters); an entry is only ever compared with paths, never opened or run.
/// </summary>
internal static class SkipRules
{
    /// <summary>Most entries <c>[apps] skip</c> may hold.</summary>
    public const int MaxEntries = 200;

    /// <summary>Longest single skip entry, in characters (code points).</summary>
    public const int MaxLength = 260;

    /// <summary>The exclusions a fresh config starts with, each removable in Settings.</summary>
    public static IReadOnlyList<string> Defaults { get; } =
    [
        "winsxs",
        "node_modules",
        "recent",
        "site-packages",
        @"target\*\deps",
        @"target\*\build",
        @"target\*\incremental",
    ];

    private static readonly SearchValues<char> BadBodyChars = SearchValues.Create(":<>\"|?");

    /// <summary>
    /// Validates a skip list from the UI: every entry through the entry rules, then deduplicated case-insensitively. Returns the
    /// first error, or null with the normalised list in <paramref name="result"/>.
    /// </summary>
    public static SkipError? Validate(IReadOnlyList<string> entries, out List<string> result)
    {
        result = [];
        if (entries.Count > MaxEntries)
        {
            return SkipError.TooMany;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in entries)
        {
            var entry = ValidateEntry(raw, out var error);
            if (entry is null)
            {
                return error;
            }

            if (seen.Add(entry.ToLowerInvariant()))
            {
                result.Add(entry);
            }
        }

        return null;
    }

    /// <summary>
    /// Load-time cleanup of a hand-edited list: invalid entries are dropped (never a crash), duplicates removed, the list cut at
    /// <see cref="MaxEntries"/>.
    /// </summary>
    public static List<string> Sanitize(IEnumerable<string> entries)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var raw in entries)
        {
            if (ValidateEntry(raw, out _) is { } entry && result.Count < MaxEntries && seen.Add(entry.ToLowerInvariant()))
            {
                result.Add(entry);
            }
        }

        return result;
    }

    /// <summary>
    /// One entry, normalised: trimmed, <c>/</c> to <c>\</c>, <c>e:</c> to <c>E:\</c>. Accepts a drive (<c>E:\</c>), a path under a drive
    /// (<c>E:\games</c>), or a pattern without a drive (<c>node_modules</c>, <c>*cache*</c>, <c>target\*\deps</c>) that matches any run
    /// of consecutive folder names. Null with <paramref name="error"/> set when the entry is rejected.
    /// </summary>
    public static string? ValidateEntry(string raw, out SkipError error)
    {
        error = default;
        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            error = SkipError.Empty;
            return null;
        }

        if (trimmed.EnumerateRunes().Count() > MaxLength)
        {
            error = SkipError.TooLong;
            return null;
        }

        if (trimmed.Any(char.IsControl))
        {
            error = SkipError.Control;
            return null;
        }

        var s = trimmed.Replace('/', '\\');
        if (s.StartsWith('\\'))
        {
            error = SkipError.Unc;
            return null;
        }

        var drive = s.Length >= 2 && char.IsAsciiLetter(s[0]) && s[1] == ':';
        if (drive && s.Length > 2 && s[2] != '\\')
        {
            error = SkipError.BadChar;
            return null;
        }

        var body = drive ? s[2..] : s;
        if (body.AsSpan().IndexOfAny(BadBodyChars) >= 0)
        {
            error = SkipError.BadChar;
            return null;
        }

        var segments = new List<string>();
        var inner = body.Trim('\\');
        if (inner.Length > 0)
        {
            foreach (var segment in inner.Split('\\'))
            {
                if (segment is "" or ".")
                {
                    error = SkipError.Malformed;
                    return null;
                }

                if (segment == "..")
                {
                    error = SkipError.ParentDir;
                    return null;
                }

                segments.Add(segment);
            }
        }

        if (drive && segments.Any(g => g.Contains('*', StringComparison.Ordinal)))
        {
            error = SkipError.WildcardWithDrive;
            return null;
        }

        if (drive)
        {
            var letter = char.ToUpperInvariant(s[0]);
            return string.Create(CultureInfo.InvariantCulture, $"{letter}:\\{string.Join('\\', segments)}");
        }

        if (segments.All(g => g.All(c => c == '*')))
        {
            error = SkipError.OnlyWildcards;
            return null;
        }

        return string.Join('\\', segments);
    }

    /// <summary>The message shown to the user for <paramref name="error"/>.</summary>
    public static string Message(SkipError error) => error switch
    {
        SkipError.Empty => "skip entry is empty",
        SkipError.TooLong => "skip entry is too long",
        SkipError.Control => "skip entry has a control character",
        SkipError.ParentDir => "skip entry has a .. segment",
        SkipError.Unc => "skip entry is a UNC, device or rooted path",
        SkipError.BadChar => "skip entry has a character that is not allowed",
        SkipError.Malformed => "skip entry has an empty segment",
        SkipError.OnlyWildcards => "skip entry is only wildcards",
        SkipError.WildcardWithDrive => "wildcards are only allowed in patterns without a drive",
        SkipError.TooMany => "too many skip entries",
        _ => throw new ArgumentOutOfRangeException(nameof(error)),
    };
}
