using System.Text;
using System.Text.RegularExpressions;

namespace Flick;

/// <summary>An inline span of a Markdown answer.</summary>
internal abstract record MdInline;

/// <summary>Plain text.</summary>
internal sealed record MdText(string Value) : MdInline;

/// <summary><c>**bold**</c> or <c>__bold__</c>.</summary>
internal sealed record MdStrong(IReadOnlyList<MdInline> Children) : MdInline;

/// <summary><c>*italic*</c> or <c>_italic_</c>.</summary>
internal sealed record MdEm(IReadOnlyList<MdInline> Children) : MdInline;

/// <summary><c>`code`</c>.</summary>
internal sealed record MdCode(string Value) : MdInline;

/// <summary>A link with an http(s) target. It is only drawn: model output never opens anything.</summary>
internal sealed record MdLink(string Url, IReadOnlyList<MdInline> Children) : MdInline;

/// <summary>A line break inside a paragraph.</summary>
internal sealed record MdBreak : MdInline;

/// <summary>A block of a Markdown answer.</summary>
internal abstract record MdBlock;

/// <summary>A paragraph.</summary>
internal sealed record MdParagraph(IReadOnlyList<MdInline> Inlines) : MdBlock;

/// <summary>A heading, level 1 to 3.</summary>
internal sealed record MdHeading(int Level, IReadOnlyList<MdInline> Inlines) : MdBlock;

/// <summary>A fenced code block; <paramref name="Lang"/> is the fence's info word, or empty.</summary>
internal sealed record MdCodeBlock(string Lang, string Text) : MdBlock;

/// <summary>A bullet or numbered list, one level of nesting.</summary>
internal sealed record MdList(bool Ordered, IReadOnlyList<MdListItem> Items) : MdBlock;

/// <summary>One list item and its nested list, if any.</summary>
internal sealed record MdListItem(IReadOnlyList<MdInline> Inlines, MdList? Sub);

/// <summary>A block quote.</summary>
internal sealed record MdQuote(IReadOnlyList<MdBlock> Blocks) : MdBlock;

/// <summary>A horizontal rule.</summary>
internal sealed record MdRule : MdBlock;

/// <summary>
/// The safe Markdown subset of the Windows answer view (<c>apps/desktop/src/query/mdast.ts</c>), ported line for line: text to typed
/// blocks, never HTML. Raw HTML stays text (ADR-011 rule 4), images show their alt text, links keep only http(s) targets. It takes a
/// streaming prefix: a half-typed <c>**</c> or <c>`</c> stays literal text until it closes, and an open fence runs to the end as code,
/// as on Windows. Every closer search is bounded, so parsing stays linear.
/// </summary>
internal static partial class Markdown
{
    /// <summary>Input cap in characters; the rest is cut with a note.</summary>
    public const int MaxInput = 200_000;

    private const int Lookahead = 200;
    private const int MaxDepth = 3;
    private const int MaxBareUrl = 2000;

    private static readonly char[] UrlTail = ['.', ',', ';', ':', '!', '?', ')', ']', '\'', '"'];

    /// <summary>The blocks of <paramref name="text"/>. Never throws.</summary>
    public static IReadOnlyList<MdBlock> Parse(string text)
    {
        var src = text.Length > MaxInput ? text[..MaxInput] + "\n\n… (truncated)" : text;
        return ParseLines(src.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'), 0);
    }

    /// <summary>True only for absolute http and https URLs; <c>javascript:</c>, <c>data:</c>, <c>file:</c> and relative ones are not.</summary>
    public static bool IsSafeUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>The inline spans of one line. Unterminated markers stay literal text.</summary>
    public static IReadOnlyList<MdInline> ParseInline(string s) => ParseInline(s, 0);

    private static List<MdInline> ParseInline(string s, int depth)
    {
        var output = new List<MdInline>();
        var text = new StringBuilder();
        var i = 0;
        while (i < s.Length)
        {
            var ch = s[i];
            if (ch == '`')
            {
                var e = Find(s, "`", i + 1);
                if (e > i + 1)
                {
                    Flush(output, text);
                    output.Add(new MdCode(s[(i + 1)..e]));
                    i = e + 1;
                    continue;
                }
            }
            else if ((ch == '*' || ch == '_') && depth < MaxDepth)
            {
                var dbl = i + 1 < s.Length && s[i + 1] == ch;
                var mark = new string(ch, dbl ? 2 : 1);
                var e = Find(s, mark, i + mark.Length);
                if (e > i + mark.Length)
                {
                    Flush(output, text);
                    var children = ParseInline(s[(i + mark.Length)..e], depth + 1);
                    output.Add(dbl ? new MdStrong(children) : new MdEm(children));
                    i = e + mark.Length;
                    continue;
                }
            }
            else if (ch == '[' || (ch == '!' && i + 1 < s.Length && s[i + 1] == '['))
            {
                var image = ch == '!';
                var open = image ? i + 1 : i;
                var close = Find(s, "]", open + 1);
                if (close > 0 && close + 1 < s.Length && s[close + 1] == '(')
                {
                    var end = Find(s, ")", close + 2);
                    if (end > 0)
                    {
                        var label = s[(open + 1)..close];
                        var url = s[(close + 2)..end].Trim();
                        if (image)
                        {
                            text.Append(label);
                        }
                        else
                        {
                            List<MdInline> children = depth < MaxDepth ? ParseInline(label, depth + 1) : [new MdText(label)];
                            Flush(output, text);
                            if (IsSafeUrl(url))
                            {
                                output.Add(new MdLink(url, children));
                            }
                            else
                            {
                                output.AddRange(children);
                            }
                        }

                        i = end + 1;
                        continue;
                    }
                }
            }
            else if (ch == 'h' && (s.AsSpan(i).StartsWith("http://", StringComparison.Ordinal) || s.AsSpan(i).StartsWith("https://", StringComparison.Ordinal)))
            {
                var j = i;
                var limit = Math.Min(s.Length, i + MaxBareUrl);
                while (j < limit && !char.IsWhiteSpace(s[j]) && s[j] != '<' && s[j] != '>')
                {
                    j++;
                }

                var url = s[i..j].TrimEnd(UrlTail);
                if (IsSafeUrl(url))
                {
                    Flush(output, text);
                    output.Add(new MdLink(url, [new MdText(url)]));
                    i += url.Length;
                    continue;
                }
            }

            text.Append(ch);
            i++;
        }

        Flush(output, text);
        return output;
    }

    // Text runs merge, as pushText does on Windows: a span list never holds two texts side by side.
    private static void Flush(List<MdInline> output, StringBuilder text)
    {
        if (text.Length == 0)
        {
            return;
        }

        if (output.Count > 0 && output[^1] is MdText last)
        {
            output[^1] = new MdText(last.Value + text.ToString());
        }
        else
        {
            output.Add(new MdText(text.ToString()));
        }

        text.Clear();
    }

    private static int Find(string s, string needle, int from)
    {
        if (from >= s.Length)
        {
            return -1;
        }

        return s.IndexOf(needle, from, Math.Min(Lookahead, s.Length - from), StringComparison.Ordinal);
    }

    private static bool StartsBlock(string line) =>
        Fence().IsMatch(line) || Rule().IsMatch(line) || Heading().IsMatch(line) || Quote().IsMatch(line) || Item().IsMatch(line);

    private static (MdList Block, int Next) ParseList(string[] lines, int start)
    {
        var items = new List<(List<MdInline> Inlines, MdList? Sub)>();
        var ordered = StartsWithDigit().IsMatch(lines[start]);
        List<MdListItem>? sub = null;
        var subOrdered = false;
        var i = start;
        while (i < lines.Length)
        {
            var line = lines[i];
            var m = Item().Match(line);
            if (!m.Success || Rule().IsMatch(line))
            {
                break;
            }

            var inlines = ParseInline(m.Groups[3].Value.Trim(), 0);
            if (m.Groups[1].Length >= 2 && items.Count > 0)
            {
                if (sub is null)
                {
                    sub = [];
                    subOrdered = char.IsAsciiDigit(m.Groups[2].Value[0]);
                }

                sub.Add(new MdListItem(inlines, null));
                items[^1] = (items[^1].Inlines, new MdList(subOrdered, sub));
            }
            else
            {
                sub = null;
                items.Add((inlines, null));
            }

            i++;
        }

        return (new MdList(ordered, [.. items.Select(it => new MdListItem(it.Inlines, it.Sub))]), i);
    }

    private static List<MdBlock> ParseLines(string[] lines, int depth)
    {
        var blocks = new List<MdBlock>();
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            var fence = Fence().Match(line);
            var heading = Heading().Match(line);
            if (fence.Success)
            {
                var body = new List<string>();
                i++;
                while (i < lines.Length && !FenceClose().IsMatch(lines[i]))
                {
                    body.Add(lines[i++]);
                }

                i++; // the closing fence, or past the end for an open one
                blocks.Add(new MdCodeBlock(fence.Groups[1].Value, string.Join('\n', body)));
            }
            else if (string.IsNullOrWhiteSpace(line))
            {
                i++;
            }
            else if (Rule().IsMatch(line))
            {
                blocks.Add(new MdRule());
                i++;
            }
            else if (heading.Success)
            {
                blocks.Add(new MdHeading(heading.Groups[1].Length, ParseInline(heading.Groups[2].Value.Trim(), 0)));
                i++;
            }
            else if (Quote().IsMatch(line))
            {
                var inner = new List<string>();
                while (i < lines.Length && Quote().IsMatch(lines[i]))
                {
                    inner.Add(QuoteMarker().Replace(lines[i++], string.Empty, 1));
                }

                blocks.Add(new MdQuote(depth < MaxDepth ? ParseLines([.. inner], depth + 1) : [new MdParagraph(ParseInline(string.Join(' ', inner), 0))]));
            }
            else if (Item().IsMatch(line))
            {
                var (list, next) = ParseList(lines, i);
                blocks.Add(list);
                i = next;
            }
            else
            {
                var inlines = new List<MdInline>();
                var first = true;
                while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && (first || !StartsBlock(lines[i])))
                {
                    if (!first)
                    {
                        inlines.Add(new MdBreak());
                    }

                    inlines.AddRange(ParseInline(lines[i++].Trim(), 0));
                    first = false;
                }

                blocks.Add(new MdParagraph(inlines));
            }
        }

        return blocks;
    }

    [GeneratedRegex(@"^ {0,3}```(\S*)", RegexOptions.CultureInvariant)]
    private static partial Regex Fence();

    [GeneratedRegex(@"^ *``` *$", RegexOptions.CultureInvariant)]
    private static partial Regex FenceClose();

    [GeneratedRegex(@"^ {0,3}([-*_])(?: *\1){2,} *$", RegexOptions.CultureInvariant)]
    private static partial Regex Rule();

    [GeneratedRegex(@"^ {0,3}(#{1,3}) +(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Heading();

    [GeneratedRegex(@"^ {0,3}>", RegexOptions.CultureInvariant)]
    private static partial Regex Quote();

    [GeneratedRegex(@"^ {0,3}> ?", RegexOptions.CultureInvariant)]
    private static partial Regex QuoteMarker();

    [GeneratedRegex(@"^( *)([-*+]|[0-9]{1,9}[.)]) +(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Item();

    [GeneratedRegex(@"^ *[0-9]", RegexOptions.CultureInvariant)]
    private static partial Regex StartsWithDigit();
}
