using System.Buffers;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>One validated shortcut: keyword, title, URL template with <c>{q}</c>, and the host shown under the row.</summary>
internal sealed record WebShortcut(string Keyword, string Title, string Url, string Host);

/// <summary>
/// The validated shortcut list and its lookup, ported from <c>State</c> in <c>crates/features/src/web/mod.rs</c>. Immutable; the feature
/// swaps a whole instance on start.
/// </summary>
internal sealed class WebShortcuts
{
    private static readonly (string Keyword, string Title, string Url)[] DefaultRows =
    [
        ("g", "Google", "https://www.google.com/search?q={q}"),
        ("yt", "YouTube", "https://www.youtube.com/results?search_query={q}"),
        ("gh", "GitHub", "https://github.com/search?q={q}"),
        ("amz", "Amazon", "https://www.amazon.in/s?k={q}"),
        ("maps", "Google Maps", "https://www.google.com/maps/search/{q}"),
        ("wiki", "Wikipedia", "https://en.wikipedia.org/w/index.php?search={q}"),
    ];

    private static readonly SearchValues<char> HostEnd = SearchValues.Create("/?#");

    private readonly List<WebShortcut> list = [];
    private readonly Dictionary<string, int> byKeyword = new(StringComparer.Ordinal);

    private WebShortcuts()
    {
    }

    /// <summary>The six built-in shortcuts, in order.</summary>
    public static WebShortcuts Defaults { get; } = FromRows(DefaultRows);

    /// <summary>The built-in rows, for the schema default.</summary>
    public static IReadOnlyList<(string Keyword, string Title, string Url)> Builtin => DefaultRows;

    /// <summary>The shortcuts in order.</summary>
    public IReadOnlyList<WebShortcut> All => list;

    /// <summary>Validates <paramref name="rows"/>: a keyword without spaces and not repeated, an http(s) URL holding <c>{q}</c>. The scheme is stored lowercase.</summary>
    public static WebShortcuts FromRows(IEnumerable<(string Keyword, string Title, string Url)> rows)
    {
        var shortcuts = new WebShortcuts();
        foreach (var (keyword, title, rawUrl) in rows)
        {
            var key = keyword.Trim().ToLowerInvariant();
            if (key.Length == 0 || key.Any(char.IsWhiteSpace))
            {
                throw Bad($"keyword \"{keyword}\" must be non-empty, no spaces");
            }

            if (shortcuts.byKeyword.ContainsKey(key))
            {
                throw Bad($"duplicate keyword \"{key}\"");
            }

            var url = rawUrl.Trim();
            var lower = url.ToLowerInvariant();
            if (!(lower.StartsWith("http://", StringComparison.Ordinal) || lower.StartsWith("https://", StringComparison.Ordinal))
                || !url.Contains("{q}", StringComparison.Ordinal))
            {
                throw Bad($"url for \"{key}\" must be http(s) and contain {{q}}");
            }

            // The scheme is stored lowercase so Execute, which accepts only lowercase http(s), opens an HTTPS:// template too.
            var schemeEnd = lower.IndexOf("://", StringComparison.Ordinal);
            url = lower[..schemeEnd] + url[schemeEnd..];
            shortcuts.byKeyword[key] = shortcuts.list.Count;
            shortcuts.list.Add(new WebShortcut(key, title.Trim().Length == 0 ? key : title.Trim(), url, HostOf(url)));
        }

        return shortcuts;
    }

    /// <summary>The row for <c>&lt;keyword&gt; &lt;text&gt;</c>, a hint row with no action for a bare keyword, or nothing.</summary>
    public IReadOnlyList<Item> Query(Input input)
    {
        if (input.Mode != SearchMode.Command)
        {
            return [];
        }

        var text = input.Text.Trim();
        var cut = Words.FirstWhiteSpace(text);
        var word = cut < 0 ? text : text[..cut];
        var rest = cut < 0 ? string.Empty : text[cut..].Trim();
        var lower = word.ToLowerInvariant();

        var at = Find(lower);
        if (at < 0)
        {
            return [];
        }

        var shortcut = list[at];
        var found = rest.Length == 0
            ? new Item($"web:{shortcut.Keyword}", ItemKind.Command, $"Type to search {shortcut.Title}…", "web")
            {
                Payload = new JsonObject { ["url"] = string.Empty },
            }
            : new Item($"web:{shortcut.Keyword}", ItemKind.Command, $"Search {shortcut.Title} for “{rest}”", "web")
            {
                Actions = [ActionKind.Primary],
                Payload = new JsonObject { ["url"] = shortcut.Url.Replace("{q}", Uri.EscapeDataString(rest), StringComparison.Ordinal) },
            };
        return [found with { Subtitle = shortcut.Host, Score = 1.0f }];
    }

    /// <summary>The row <c>Query</c> builds for the first shortcut and <paramref name="text"/>, with id <c>web:fallback</c>; null for blank text or no shortcuts.</summary>
    public Item? FallbackItem(string text)
    {
        var typed = text.Trim();
        if (typed.Length == 0 || list.Count == 0)
        {
            return null;
        }

        var found = Query(new Input(string.Empty, $"{list[0].Keyword} {typed}", SearchMode.Command, 0));
        return found.Count == 0 ? null : found[0] with { Id = "web:fallback" };
    }

    // A typo is tolerated for keywords of 4 or more characters only; short ones would match too much.
    private int Find(string lower)
    {
        if (byKeyword.TryGetValue(lower, out var exact))
        {
            return exact;
        }

        var near = Keywords.FuzzyPick(lower, list.Select(s => s.Keyword).Where(k => k.Length >= 4));
        return near is null ? -1 : byKeyword[near];
    }

    private static FeatureException Bad(string why) => FeatureException.Options($"shortcuts: {why}");

    private static string HostOf(string url)
    {
        var rest = url[(url.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var end = rest.AsSpan().IndexOfAny(HostEnd);
        return end < 0 ? rest : rest[..end];
    }
}
