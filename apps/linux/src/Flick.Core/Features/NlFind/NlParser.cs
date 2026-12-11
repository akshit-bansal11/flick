using System.Globalization;

namespace Flick;

/// <summary>A folder a phrase can point at.</summary>
internal enum KnownRoot
{
    /// <summary>The Desktop folder.</summary>
    Desktop,

    /// <summary>The Documents folder.</summary>
    Documents,

    /// <summary>The Downloads folder.</summary>
    Downloads,

    /// <summary>The Pictures folder.</summary>
    Pictures,

    /// <summary>The Music folder.</summary>
    Music,

    /// <summary>The Videos folder.</summary>
    Videos,
}

/// <summary>An inclusive range of days.</summary>
/// <param name="Start">First day.</param>
/// <param name="End">Last day.</param>
internal readonly record struct DateRange(DateOnly Start, DateOnly End);

/// <summary>What a natural-language phrase asks for.</summary>
/// <param name="Terms">Name words that remain; may be empty (match by the filters alone).</param>
/// <param name="Roots">Location roots, in phrase order.</param>
/// <param name="Exts">Allowed extensions (lowercase, no dot); empty means any type.</param>
/// <param name="Modified">The modified-date filter, if any.</param>
internal sealed record ParsedPhrase(IReadOnlyList<string> Terms, IReadOnlyList<KnownRoot> Roots, IReadOnlyList<string> Exts, DateRange? Modified);

/// <summary>
/// Stage 1 of ADR-005: the offline natural-language parser, a port of <c>crates/decision/src/parser.rs</c> held to
/// <c>vectors/nlparse.txt</c>. Pure: the day is passed in, no disk, no network.
/// </summary>
internal static class NlParser
{
    private static readonly HashSet<string> Markers = new(StringComparer.Ordinal) { "my", "from", "in", "the", "that", "last", "yesterday" };

    private static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "open", "find", "show", "get", "me", "my", "the", "a", "an", "that", "which", "file", "files", "called", "named", "from", "in", "on", "at",
        "of", "with", "to", "into", "for", "i", "it", "is", "was", "were", "please", "and", "about", "this", "last", "downloaded", "saved",
        "created", "edited", "modified", "folder", "inside", "your", "our", "some", "all",
    };

    private static readonly HashSet<string> Prepositions = new(StringComparer.Ordinal) { "from", "in", "on", "at", "of", "to", "into", "inside" };

    private static readonly HashSet<string> Possessives = new(StringComparer.Ordinal) { "the", "my", "your" };

    private static readonly string[] Images = ["jpg", "jpeg", "png", "webp", "heic", "gif", "bmp"];
    private static readonly string[] Sheets = ["xlsx", "xls", "csv"];
    private static readonly string[] Documents = ["docx", "doc", "odt", "rtf", "txt"];
    private static readonly string[] Slides = ["pptx", "ppt", "odp"];
    private static readonly string[] Videos = ["mp4", "mkv", "mov", "avi", "webm"];
    private static readonly string[] Audio = ["mp3", "flac", "wav", "m4a", "ogg"];
    private static readonly string[] Archives = ["zip", "7z", "rar", "tar", "gz"];
    private static readonly string[] Pdf = ["pdf"];

    // The only types a phrase may open directly: plain documents and media.
    private static readonly HashSet<string> AutoOpen = new([.. Images, .. Sheets, .. Documents, .. Slides, .. Videos, .. Audio, .. Pdf, "md"], StringComparer.Ordinal);

    // Type words and the extensions they imply, first match wins.
    private static readonly (HashSet<string> Words, string[] Exts)[] Types =
    [
        (new(StringComparer.Ordinal) { "photo", "photos", "picture", "pictures", "image", "images", "pic", "pics", "pfp", "screenshot", "screenshots" }, Images),
        (new(StringComparer.Ordinal) { "pdf", "pdfs" }, Pdf),
        (new(StringComparer.Ordinal) { "sheet", "sheets", "spreadsheet", "spreadsheets", "excel" }, Sheets),
        (new(StringComparer.Ordinal) { "doc", "docs", "document", "documents", "word" }, Documents),
        (new(StringComparer.Ordinal) { "slide", "slides", "deck", "decks", "presentation", "presentations", "ppt", "powerpoint" }, Slides),
        (new(StringComparer.Ordinal) { "video", "videos", "clip", "clips", "movie", "movies" }, Videos),
        (new(StringComparer.Ordinal) { "song", "songs", "music", "audio", "track", "tracks" }, Audio),
        (new(StringComparer.Ordinal) { "zip", "archive", "archives" }, Archives),
    ];

    private static readonly string[] Months = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    // Days since Monday.
    private static readonly Dictionary<string, int> Weekdays = new(StringComparer.Ordinal)
    {
        ["monday"] = 0,
        ["mon"] = 0,
        ["tuesday"] = 1,
        ["tue"] = 1,
        ["tues"] = 1,
        ["wednesday"] = 2,
        ["wed"] = 2,
        ["thursday"] = 3,
        ["thu"] = 3,
        ["thur"] = 3,
        ["thurs"] = 3,
        ["friday"] = 4,
        ["fri"] = 4,
        ["saturday"] = 5,
        ["sat"] = 5,
        ["sunday"] = 6,
        ["sun"] = 6,
    };

    /// <summary>Lowercase words, with everything but letters, digits and dots trimmed from both ends, then trailing dots.</summary>
    internal static List<string> Tokens(string input)
    {
        List<string> words = [];
        foreach (var word in input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var start = 0;
            var end = word.Length;
            while (start < end && !Keeps(word[start]))
            {
                start++;
            }

            while (end > start && !Keeps(word[end - 1]))
            {
                end--;
            }

            while (end > start && word[end - 1] == '.')
            {
                end--;
            }

            if (end > start)
            {
                words.Add(word[start..end].ToLowerInvariant());
            }
        }

        return words;
    }

    /// <summary>True when the input has three or more words or holds a marker word (ADR-005).</summary>
    public static bool IsNatural(string input)
    {
        var words = Tokens(input);
        return words.Count >= 3 || words.Exists(Markers.Contains);
    }

    /// <summary>True only for allowlisted document and media extensions (with or without a dot, any case); everything else is listed, never opened.</summary>
    public static bool MayAutoOpen(string ext) =>
        !ext.Contains(':', StringComparison.Ordinal) && AutoOpen.Contains(ext.TrimEnd('.', ' ').TrimStart('.').ToLowerInvariant());

    /// <summary>The extension of a file name as the finder judges it: after the last dot, empty for none or for a name that only starts with a dot.</summary>
    public static string Extension(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot <= 0 ? string.Empty : name[(dot + 1)..];
    }

    /// <summary>Parses a phrase into name words and filters. <paramref name="today"/> is passed in so tests control it.</summary>
    public static ParsedPhrase Parse(string input, DateOnly today)
    {
        var words = Tokens(input);
        List<string> terms = [];
        List<KnownRoot> roots = [];
        List<string> exts = [];
        DateRange? modified = null;
        var at = 0;
        while (at < words.Count)
        {
            var word = words[at];

            // A location: "<preposition> [the|my|your] <root>", or "<root> folder".
            if (Prepositions.Contains(word))
            {
                var next = at + 1;
                while (next < words.Count && Possessives.Contains(words[next]))
                {
                    next++;
                }

                if (next < words.Count && RootAlias(words[next]) is { } root)
                {
                    roots.Add(root);
                    at = next + 1;
                    continue;
                }
            }

            if (at + 1 < words.Count && words[at + 1] == "folder" && RootAlias(word) is { } named)
            {
                roots.Add(named);
                at += 2;
                continue;
            }

            if (TimePhrase(words, at, today) is { } phrase)
            {
                modified = phrase.Range;
                at += phrase.Used;
                continue;
            }

            var dot = word.LastIndexOf('.');
            var type = Array.FindIndex(Types, kind => kind.Words.Contains(word));
            if (type >= 0)
            {
                Add(exts, Types[type].Exts);
            }
            else if (word.StartsWith('.') && IsExtension(word[1..]))
            {
                Add(exts, [word[1..]]);
            }
            else if (dot > 0 && IsExtension(word[(dot + 1)..]))
            {
                terms.Add(word[..dot]);
                Add(exts, [word[(dot + 1)..]]);
            }
            else if (!Filler.Contains(word))
            {
                terms.Add(word);
            }

            at++;
        }

        return new ParsedPhrase(terms, roots, exts, modified);
    }

    private static bool Keeps(char c) => char.IsLetterOrDigit(c) || c == '.';

    private static bool IsExtension(string text) =>
        text.Length is >= 1 and <= 5 && text.All(char.IsAsciiLetterOrDigit) && text.Any(char.IsAsciiLetter);

    private static void Add(List<string> exts, IEnumerable<string> more)
    {
        foreach (var ext in more)
        {
            if (!exts.Contains(ext))
            {
                exts.Add(ext);
            }
        }
    }

    private static KnownRoot? RootAlias(string word) => word switch
    {
        "desktop" => KnownRoot.Desktop,
        "documents" or "document" or "docs" => KnownRoot.Documents,
        "downloads" or "download" => KnownRoot.Downloads,
        "pictures" or "picture" or "photos" or "images" => KnownRoot.Pictures,
        "music" => KnownRoot.Music,
        "videos" or "video" => KnownRoot.Videos,
        _ => null,
    };

    private static int DaysSinceMonday(DateOnly day) => ((int)day.DayOfWeek + 6) % 7;

    private static DateRange Single(DateOnly day) => new(day, day);

    private static DateRange MonthRange(int year, int month) => new(new DateOnly(year, month, 1), new DateOnly(year, month, DateTime.DaysInMonth(year, month)));

    private static DateRange YearRange(int year) => new(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));

    // The Monday to Sunday week, `back` weeks before the current one.
    private static DateRange WeekRange(DateOnly today, int back)
    {
        var start = today.AddDays(-(DaysSinceMonday(today) + (7 * back)));
        return new DateRange(start, start.AddDays(6));
    }

    // `days` days before `today`; null past the first representable day (where the Rust parser would panic).
    private static DateOnly? Back(DateOnly today, long days) =>
        days >= 0 && days <= today.DayNumber ? DateOnly.FromDayNumber(today.DayNumber - (int)days) : null;

    private static long? Number(string text) =>
        long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : null;

    // A time phrase starting at words[at]: the range and the number of words used, in the order of `time_phrase` in parser.rs.
    private static (DateRange Range, int Used)? TimePhrase(List<string> words, int at, DateOnly today)
    {
        var word = words[at];
        var next = at + 1 < words.Count ? words[at + 1] : null;
        var third = at + 2 < words.Count ? words[at + 2] : null;
        switch (word, next)
        {
            case ("today", _):
                return (Single(today), 1);
            case ("yesterday", _):
                return (Single(today.AddDays(-1)), 1);
            case ("this", "week"):
                return (WeekRange(today, 0), 2);
            case ("last", "week"):
                return (WeekRange(today, 1), 2);
            case ("this", "month"):
                return (MonthRange(today.Year, today.Month), 2);
            case ("last", "month"):
                return (today.Month == 1 ? MonthRange(today.Year - 1, 12) : MonthRange(today.Year, today.Month - 1), 2);
            case ("this", "year"):
                return (YearRange(today.Year), 2);
            case ("last", "year"):
                return (YearRange(today.Year - 1), 2);
            case ("last", { } count) when third is "day" or "days":
                return Number(count) is { } span && Back(today, span) is { } start ? (new DateRange(start, today), 3) : null;
            case (_, "day" or "days") when third == "ago":
                return Number(word) is { } ago && Back(today, ago) is { } day ? (Single(day), 3) : null;
        }

        if (Weekdays.TryGetValue(word, out var weekday))
        {
            var back = (DaysSinceMonday(today) + 7 - weekday) % 7;
            return (Single(today.AddDays(-(back == 0 ? 7 : back))), 1);
        }

        var month = Array.IndexOf(Months, word) + 1;
        return month == 0 ? null : (MonthRange(month <= today.Month ? today.Year : today.Year - 1, month), 1);
    }
}
