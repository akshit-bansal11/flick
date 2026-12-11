using System.Globalization;
using System.Reflection;
using System.Text;

namespace Flick;

/// <summary>What a time-zone question gives.</summary>
/// <param name="Rows">One row per zone, in order: the text shown and copied, such as "7:00 AM SYDNEY" or "7:00 AM Eastern (New York)".</param>
/// <param name="Note">Shown after the typed text in every row's subtitle: "1:30 read as 24-hour time" and "from your time", joined by " · "; empty when neither applies.</param>
internal sealed record ZoneConversion(string[] Rows, string Note);

/// <summary>
/// Time-zone conversion: "5pm ist in pst", "1:30 indian to sydney", "9am new york to india", "now in usa" (<c>math/zones.rs</c>).
/// A place is an IANA city from the system's zone list (<c>kolkata</c>, <c>new york</c>), a full IANA id (<c>asia/kolkata</c>), or a
/// country, demonym or abbreviation from <c>crates/features/data/zones.tsv</c>. A country with several clocks gives one row per zone.
/// A time without am/pm is 24-hour and the note says so; a time without a source place is the computer's own time.
/// </summary>
internal static class CalcZones
{
    private const long Day = 86_400;

    /// <summary>Most rows one question gives; no place in the table has more zones.</summary>
    private const int MaxRows = 8;

    /// <summary>Longest input read, in UTF-8 bytes.</summary>
    private const int MaxLen = 100;

    /// <summary>Most words read.</summary>
    private const int MaxWords = 12;

    /// <summary>Longest place name looked up, in UTF-8 bytes (the longest IANA id has 32).</summary>
    private const int MaxName = 40;

    /// <summary>Every place name, built once: see <see cref="Load"/>.</summary>
    private static readonly Lazy<Dictionary<string, Zone[]>> Places = new(Load);

    /// <summary>Builds the place table off the keystroke path; <c>MathFeature.Start</c> calls it.</summary>
    public static void Warm() => _ = Places.Value;

    /// <summary>
    /// Converts a zone expression at <paramref name="nowMs"/>, reading a time with no source place in <paramref name="local"/> (the
    /// computer's zone; tests pass a fixed one). Null when the text is not one. A multi-zone destination gives a row per zone, a
    /// multi-zone source a row per source zone ("7:30 PM INDIA from Eastern (New York)"); both multi-zone gives nothing.
    /// </summary>
    public static ZoneConversion? Convert(string text, long nowMs, TimeZoneInfo local)
    {
        if (Encoding.UTF8.GetByteCount(text) > MaxLen)
        {
            return null;
        }

        var tokens = text.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length is < 3 or > MaxWords)
        {
            return null;
        }

        var now = FloorDiv(nowMs, 1000);
        for (var i = 1; i < tokens.Length - 1; i++)
        {
            if (tokens[i] is "in" or "to" && Split(tokens[..i], tokens[(i + 1)..], now, local) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary><paramref name="left"/> is "now" or a time with an optional source place, <paramref name="right"/> the destination place.</summary>
    private static ZoneConversion? Split(string[] left, string[] right, long now, TimeZoneInfo local)
    {
        if (Place(right) is not { } destination)
        {
            return null;
        }

        List<string> notes = [];

        // Each source zone: the instant, its day number there, and the row suffix naming it.
        List<(long At, long Date, string From)> sources = [];
        if (left is ["now"])
        {
            sources.Add((now, FloorDiv(now + Offset(local, now), Day), string.Empty));
        }
        else
        {
            if (Time(left) is not { } time)
            {
                return null;
            }

            if (!time.AmPm)
            {
                notes.Add(left[0] + " read as 24-hour time");
            }

            if (time.Used == left.Length)
            {
                notes.Add("from your time");
                if (At(local, now, time.Seconds) is not { } mine)
                {
                    return null;
                }

                sources.Add((mine.At, mine.Date, string.Empty));
            }
            else
            {
                if (Place(left[time.Used..]) is not { } source || (source.Length > 1 && destination.Length > 1))
                {
                    return null;
                }

                // A source zone where the time falls in a DST gap gives no row; the others still do.
                foreach (var zone in source.AsSpan(0, Math.Min(source.Length, MaxRows)))
                {
                    if (At(zone.Tz, now, time.Seconds) is { } there)
                    {
                        sources.Add((there.At, there.Date, source.Length > 1 ? " from " + Shown(zone) : string.Empty));
                    }
                }

                if (sources.Count == 0)
                {
                    return null;
                }
            }
        }

        var name = string.Join(' ', right).ToUpperInvariant();
        List<string> rows = [];
        foreach (var (at, date, from) in sources)
        {
            foreach (var zone in destination.AsSpan(0, Math.Min(destination.Length, MaxRows)))
            {
                var wall = at + Offset(zone.Tz, at);
                var shift = FloorDiv(wall, Day) - date;
                var clock = wall - (FloorDiv(wall, Day) * Day);
                var hour = clock / 3600;
                var minute = clock % 3600 / 60;
                var twelve = hour % 12 == 0 ? 12 : hour % 12;
                var day = shift > 0 ? " (next day)" : shift < 0 ? " (previous day)" : string.Empty;
                var shown = destination.Length > 1 ? Shown(zone) : name;
                rows.Add(string.Create(CultureInfo.InvariantCulture, $"{twelve}:{minute:00} {(hour < 12 ? "AM" : "PM")}{day} {shown}{from}"));
            }
        }

        return new([.. rows], string.Join(" · ", notes));
    }

    /// <summary>The zones of the place <paramref name="words"/> name; null when none.</summary>
    private static Zone[]? Place(string[] words)
    {
        var name = string.Join(' ', words);
        return name.Length > 0 && Encoding.UTF8.GetByteCount(name) <= MaxName && Places.Value.TryGetValue(Key(name), out var zones) ? zones : null;
    }

    /// <summary>Lookup key: lowercase, with <c>_</c> and <c>-</c> read as spaces.</summary>
    private static string Key(string name) => name.ToLowerInvariant().Replace('_', ' ').Replace('-', ' ');

    /// <summary>A zone of a multi-zone place as its row shows it: "Eastern (New York)".</summary>
    private static string Shown(Zone zone) => $"{zone.Label} ({zone.Tz.Id[(zone.Tz.Id.LastIndexOf('/') + 1)..].Replace('_', ' ')})";

    /// <summary>
    /// Every place name: cities and full ids from the system's zone list and its tz links first, then the table, which wins over a city of the same name.
    /// Two ids with the same city name give the city to the one that sorts first (ordinal), as in Rust.
    /// </summary>
    private static Dictionary<string, Zone[]> Load()
    {
        var map = new Dictionary<string, Zone[]>(StringComparer.Ordinal);
        var listed = TimeZoneInfo.GetSystemTimeZones().Select(zone => (Name: zone.Id, Tz: zone))
            .Concat(Links().SelectMany(link => (Find(link.Name) ?? Find(link.Target)) is { } tz ? new[] { (Name: link.Name, Tz: tz) } : []))
            .DistinctBy(pair => pair.Name, StringComparer.Ordinal);
        foreach (var (id, tz) in listed.OrderBy(pair => pair.Name, StringComparer.Ordinal))
        {
            var slash = id.IndexOf('/', StringComparison.Ordinal);
            if (slash < 0)
            {
                continue;
            }

            Zone[] one = [new(tz, string.Empty)];

            // Only these areas give city names; legacy ids (US/Eastern) work only as full ids.
            if (id[..slash] is "Africa" or "America" or "Antarctica" or "Arctic" or "Asia" or "Atlantic" or "Australia" or "Europe" or "Indian" or "Pacific")
            {
                map.TryAdd(Key(id[(id.LastIndexOf('/') + 1)..]), one);
            }

            map[Key(id)] = one;
        }

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("data/zones.tsv")
            ?? throw new InvalidOperationException("missing embedded data file data/zones.tsv");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            var tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (line.StartsWith('#') || tab < 0 || TableZones(line[(tab + 1)..]) is not { } zones)
            {
                continue;
            }

            foreach (var name in line[..tab].Split(','))
            {
                map[Key(name)] = zones;
            }
        }

        return map;
    }

    /// <summary>The zones field of a table line ("Asia/Kolkata" or "America/New_York=Eastern,..."); null when an id is unknown here.</summary>
    private static Zone[]? TableZones(string field)
    {
        var entries = field.Split(',');
        var zones = new Zone[entries.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            var equals = entries[i].IndexOf('=', StringComparison.Ordinal);
            if (Find(equals < 0 ? entries[i] : entries[i][..equals]) is not { } tz)
            {
                return null;
            }

            zones[i] = new(tz, equals < 0 ? string.Empty : entries[i][(equals + 1)..]);
        }

        return zones;
    }

    /// <summary>
    /// The tz link names (<c>Asia/Calcutta</c>, <c>Asia/Saigon</c>, <c>Europe/Kiev</c>) from the system's <c>tzdata.zi</c>: the system zone
    /// list has only canonical ids, while Rust's chrono-tz lists the links too. Without <c>tzdata.zi</c> (some Ubuntu images), the zone files
    /// under the folder, which include the link names as files; <see cref="Find"/> drops any file that is not a zone.
    /// </summary>
    private static IEnumerable<(string Name, string Target)> Links()
    {
        var root = Environment.GetEnvironmentVariable("TZDIR") is { Length: > 0 } dir ? dir : "/usr/share/zoneinfo";
        string[] lines;
        try
        {
            lines = File.ReadAllLines(Path.Combine(root, "tzdata.zi"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ZoneFiles(root);
        }

        // "L Asia/Kolkata Asia/Calcutta": target, then the link name.
        return lines.Where(line => line.StartsWith("L ", StringComparison.Ordinal))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 3)
            .Select(parts => (parts[2], parts[1]));
    }

    // "Asia/Calcutta" style paths under the zoneinfo folder; the posix/ and right/ copies are skipped.
    private static List<(string Name, string Target)> ZoneFiles(string root)
    {
        try
        {
            return [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Where(id => id.Contains('/', StringComparison.Ordinal)
                    && !id.StartsWith("posix/", StringComparison.Ordinal)
                    && !id.StartsWith("right/", StringComparison.Ordinal))
                .Select(id => (id, id))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static TimeZoneInfo? Find(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }

    private static long Offset(TimeZoneInfo zone, long seconds) =>
        (long)zone.GetUtcOffset(DateTimeOffset.FromUnixTimeSeconds(seconds)).TotalSeconds;

    private static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    /// <summary>The time of day <paramref name="seconds"/> today in <paramref name="zone"/>: the instant and the zone's day number; null in a gap.</summary>
    private static (long At, long Date)? At(TimeZoneInfo zone, long now, long seconds)
    {
        var date = FloorDiv(now + Offset(zone, now), Day);
        return Instant((date * Day) + seconds, zone) is { } at ? (at, date) : null;
    }

    /// <summary>
    /// "5pm", "5:30pm", "17:30", or a separate "am"/"pm" token: seconds into the day, tokens used, and whether am or pm was given
    /// (without it the time is 24-hour).
    /// </summary>
    private static (long Seconds, int Used, bool AmPm)? Time(ReadOnlySpan<string> tokens)
    {
        if (tokens.IsEmpty)
        {
            return null;
        }

        var first = tokens[0];
        var body = first;
        bool? pm = null;
        if (first.EndsWith("pm", StringComparison.Ordinal) || first.EndsWith("am", StringComparison.Ordinal))
        {
            pm = first.EndsWith("pm", StringComparison.Ordinal);
            body = first[..^2];
        }

        var used = 1;
        if (pm is null && tokens.Length > 1 && tokens[1] is "am" or "pm")
        {
            pm = tokens[1] == "pm";
            used = 2;
        }

        uint hour;
        uint minute = 0;
        var colon = body.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            if (!uint.TryParse(body.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out hour)
                || !uint.TryParse(body.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out minute))
            {
                return null;
            }
        }
        else if (!uint.TryParse(body, NumberStyles.None, CultureInfo.InvariantCulture, out hour))
        {
            return null;
        }

        if (pm is { } afternoon)
        {
            if (hour is < 1 or > 12)
            {
                return null;
            }

            hour = (hour % 12) + (afternoon ? 12u : 0u);
        }

        return hour < 24 && minute < 60 ? ((hour * 3600L) + (minute * 60L), used, pm is not null) : null;
    }

    /// <summary>The earliest instant showing <paramref name="local"/> (seconds since the epoch, wall clock) in <paramref name="zone"/>; null in a gap.</summary>
    private static long? Instant(long local, TimeZoneInfo zone)
    {
        var early = local - Offset(zone, local - Day);
        var late = local - Offset(zone, local + Day);
        var earlyShows = early + Offset(zone, early) == local;
        var lateShows = late + Offset(zone, late) == local;
        return earlyShows && lateShows ? Math.Min(early, late) : earlyShows ? early : lateShows ? late : (long?)null;
    }

    /// <summary>One zone of a place; the label tells the zones of a multi-zone place apart.</summary>
    private readonly record struct Zone(TimeZoneInfo Tz, string Label);
}
