using System.Globalization;
using System.Text;

namespace Flick;

/// <summary>Placeholder expansion for snippet text, as <c>crates/features/src/snippets/expand.rs</c>.</summary>
internal static class SnippetExpand
{
    /// <summary>True when <paramref name="template"/> contains <c>{clipboard}</c>, so the caller knows to read the clipboard.</summary>
    public static bool NeedsClipboard(string template) => template.Contains("{clipboard}", StringComparison.Ordinal);

    /// <summary>
    /// Expands <c>{date}</c> (YYYY-MM-DD), <c>{time}</c> (HH:MM), <c>{clipboard}</c> and <c>{cursor}</c>. The first <c>{cursor}</c> marks the
    /// caret; later ones are removed. Unknown <c>{x}</c> stays literal. Text inserted for a placeholder is never expanded again. The caret
    /// count is the text elements (grapheme clusters) after the marker: one Left press moves over an emoji, a skin-tone or ZWJ sequence,
    /// or a letter with its combining mark, not over each UTF-16 unit.
    /// </summary>
    public static (string Text, int CaretBack) Expand(string template, DateTime now, string? clipboard)
    {
        var output = new StringBuilder(template.Length);
        int? caret = null;
        var at = 0;
        while (template.IndexOf('{', at) is var open and >= 0)
        {
            output.Append(template, at, open - at);
            at = open;
            var close = template.IndexOf('}', open);
            if (close < 0)
            {
                break;
            }

            switch (template[(open + 1)..close])
            {
                case "date":
                    output.Append(now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    break;
                case "time":
                    output.Append(now.ToString("HH:mm", CultureInfo.InvariantCulture));
                    break;
                case "clipboard":
                    output.Append(clipboard);
                    break;
                case "cursor":
                    caret ??= output.Length;
                    break;
                default:
                    output.Append('{');
                    at = open + 1;
                    continue;
            }

            at = close + 1;
        }

        output.Append(template, at, template.Length - at);
        var text = output.ToString();
        return (text, caret is { } mark ? new StringInfo(text[mark..]).LengthInTextElements : 0);
    }
}
