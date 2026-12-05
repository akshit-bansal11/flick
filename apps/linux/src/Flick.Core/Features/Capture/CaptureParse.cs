using System.Globalization;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>Which keyword started the capture.</summary>
internal enum CaptureKind
{
    /// <summary><c>log ...</c>: an entry, usually with an amount.</summary>
    Log,

    /// <summary><c>note ...</c>: raw text.</summary>
    Note,

    /// <summary><c>todo ...</c>: a task.</summary>
    Todo,
}

/// <summary>One captured entry, as <c>Parsed</c> in <c>crates/features/src/capture/parse.rs</c>.</summary>
internal sealed record Captured
{
    /// <summary>Keyword used.</summary>
    public required CaptureKind Kind { get; init; }

    /// <summary>The text without the recognised fields (raw text for notes and todos).</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>First amount found (<c>250</c>, <c>$12.50</c>, <c>1.5k</c>).</summary>
    public double? Amount { get; init; }

    /// <summary><c>#tags</c>, lowercase, without the <c>#</c>.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>A date word or ISO date.</summary>
    public DateOnly? Date { get; init; }

    /// <summary><c>HH:MM</c>, 24 hour.</summary>
    public TimeOnly? Time { get; init; }

    /// <summary>True when a log line has both an amount and a label.</summary>
    public bool IsClear => Kind != CaptureKind.Log || (Amount is not null && Text.Length > 0);

    /// <summary>Short preview for the row subtitle.</summary>
    public string Preview()
    {
        List<string> parts = [];
        if (Amount is { } amount)
        {
            parts.Add(CaptureParse.FormatAmount(amount));
        }

        if (Text.Length > 0)
        {
            parts.Add(Text);
        }

        parts.AddRange(Tags.Select(tag => "#" + tag));
        if (Date is { } date)
        {
            parts.Add(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>The <c>fields</c> object sent to a webhook.</summary>
    public JsonObject Fields() => new()
    {
        ["kind"] = Kind switch { CaptureKind.Log => "log", CaptureKind.Note => "note", _ => "todo" },
        ["amount"] = Amount,
        ["tags"] = new JsonArray([.. Tags.Select(tag => (JsonNode?)JsonValue.Create(tag))]),
        ["date"] = Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["time"] = Time?.ToString("HH:mm", CultureInfo.InvariantCulture),
    };

    /// <summary>The Markdown line to append, given the current time for entries without one.</summary>
    public string Line(TimeOnly now)
    {
        var text = Text.Replace('\r', ' ').Replace('\n', ' ');
        var line = Kind == CaptureKind.Todo
            ? $"- [ ] {text}"
            : $"- {(Time ?? now).ToString("HH:mm", CultureInfo.InvariantCulture)} {text}";
        if (Amount is { } amount)
        {
            line += $" ({CaptureParse.FormatAmount(amount)})";
        }

        if (Kind == CaptureKind.Log)
        {
            line += string.Concat(Tags.Select(tag => " #" + tag));
        }

        return line;
    }
}

/// <summary>The local parser for capture input: <c>log 250 lunch #food yesterday 12:30</c>, <c>note ...</c>, <c>todo ...</c>. Pure; no I/O.</summary>
internal static class CaptureParse
{
    private static readonly string[] Typos = ["note", "todo"];

    /// <summary>Splits the leading keyword from the rest. Null when the text is not a capture.</summary>
    public static (CaptureKind Kind, string Rest)? SplitKeyword(string text)
    {
        var trimmed = text.TrimStart();
        var cut = Words.FirstWhiteSpace(trimmed);
        if (cut < 0)
        {
            return null;
        }

        var head = trimmed[..cut].ToLowerInvariant();

        // "log" is too short to fuzz ("logs" would collide), so only note and todo accept a typo.
        var kind = head switch
        {
            "log" => CaptureKind.Log,
            "note" => CaptureKind.Note,
            "todo" => CaptureKind.Todo,
            _ => Keywords.FuzzyPick(head, Typos) switch
            {
                "note" => CaptureKind.Note,
                "todo" => CaptureKind.Todo,
                _ => (CaptureKind?)null,
            },
        };
        return kind is { } found ? (found, trimmed[cut..].Trim()) : null;
    }

    /// <summary>Parses the text after the keyword. <paramref name="today"/> is passed in so tests are stable.</summary>
    public static Captured Parse(CaptureKind kind, string rest, DateOnly today)
    {
        var tokens = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (kind != CaptureKind.Log)
        {
            return new Captured { Kind = kind, Text = rest.Trim(), Tags = [.. tokens.Select(Tag).OfType<string>()] };
        }

        List<string> tags = [];
        List<string> words = [];
        double? amount = null;
        DateOnly? date = null;
        TimeOnly? time = null;
        foreach (var token in tokens)
        {
            if (Tag(token) is { } tag)
            {
                tags.Add(tag);
            }
            else if (amount is null && Amount(token) is { } found)
            {
                amount = found;
            }
            else if (date is null && Day(token, today) is { } day)
            {
                date = day;
            }
            else if (time is null && Clock(token) is { } at)
            {
                time = at;
            }
            else
            {
                words.Add(token);
            }
        }

        return new Captured { Kind = kind, Text = string.Join(' ', words), Amount = amount, Tags = tags, Date = date, Time = time };
    }

    /// <summary>Whole numbers print without decimals, others with two.</summary>
    public static string FormatAmount(double amount) =>
        amount % 1 == 0 ? amount.ToString("F0", CultureInfo.InvariantCulture) : amount.ToString("F2", CultureInfo.InvariantCulture);

    private static double? Amount(string token)
    {
        var text = token.TrimStart('₹', '$', '€', '£');
        var multiplier = 1.0;
        if (text.Length > 0 && text[^1] is 'k' or 'K')
        {
            text = text[..^1];
            multiplier = 1000.0;
        }

        if (text.Length == 0 || !text.All(c => char.IsAsciiDigit(c) || c == '.'))
        {
            return null;
        }

        return double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number * multiplier : null;
    }

    private static DateOnly? Day(string token, DateOnly today) => token.ToLowerInvariant() switch
    {
        "today" => today,
        "yesterday" => today.AddDays(-1),
        "tomorrow" => today.AddDays(1),
        _ => DateOnly.TryParseExact(token, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
    };

    private static TimeOnly? Clock(string token) =>
        token.Contains(':', StringComparison.Ordinal) && TimeOnly.TryParseExact(token, "H:m", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    private static string? Tag(string token)
    {
        if (token.Length < 2 || token[0] != '#')
        {
            return null;
        }

        var name = token[1..];
        return name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-') ? name.ToLowerInvariant() : null;
    }
}
