namespace Flick;

public class MarkdownTests
{
    // A compact text form of the tree, so a test reads as one string: p[...], h2[...], code(lang)"...", ul/ol{...}, quote{...}, hr.
    private static string Dump(IReadOnlyList<MdBlock> blocks) => string.Join(" ", blocks.Select(Dump));

    private static string Dump(MdBlock block) => block switch
    {
        MdParagraph p => "p[" + Dump(p.Inlines) + "]",
        MdHeading h => "h" + h.Level.ToString(System.Globalization.CultureInfo.InvariantCulture) + "[" + Dump(h.Inlines) + "]",
        MdCodeBlock c => "code(" + c.Lang + ")\"" + c.Text + "\"",
        MdList l => (l.Ordered ? "ol{" : "ul{") + string.Join(";", l.Items.Select(it => Dump(it.Inlines) + (it.Sub is null ? string.Empty : Dump(it.Sub)))) + "}",
        MdQuote q => "quote{" + Dump(q.Blocks) + "}",
        MdRule => "hr",
        _ => "?",
    };

    private static string Dump(IReadOnlyList<MdInline> inlines) => string.Concat(inlines.Select(Dump));

    private static string Dump(MdInline inline) => inline switch
    {
        MdText t => t.Value,
        MdStrong s => "<b>" + Dump(s.Children) + "</b>",
        MdEm e => "<i>" + Dump(e.Children) + "</i>",
        MdCode c => "<c>" + c.Value + "</c>",
        MdLink l => "<a " + l.Url + ">" + Dump(l.Children) + "</a>",
        MdBreak => "<br>",
        _ => "?",
    };

    private static string Md(string text) => Dump(Markdown.Parse(text));

    [Fact]
    public void ParsesTheWindowsBlocks()
    {
        Assert.Equal(
            "h1[T] p[para <b>b</b> <i>i</i> <c>c</c>] ul{aol{x};b} quote{p[q]} hr code(rs)\"fn x() {}\"",
            Md("# T\n\npara **b** *i* `c`\n\n- a\n  1. x\n- b\n\n> q\n\n---\n\n```rs\nfn x() {}\n```"));
    }

    [Fact]
    public void HeadingsListsAndParagraphs()
    {
        Assert.Equal("h2[Two] h3[Three] p[#### four]", Md("## Two\n### Three\n#### four"));
        Assert.Equal("ol{one;two} p[after]", Md("1. one\n2) two\n\nafter"));
        Assert.Equal("p[line one<br>line two] ul{x}", Md("line one\nline two\n- x"));
        Assert.Equal("p[a<br>b]", Md("a\r\nb"));
    }

    [Fact]
    public void AnOpenFenceRunsToTheEndAndHalfTypedMarkersStayText()
    {
        Assert.Equal("code(js)\"let a\"", Md("```js\nlet a"));
        Assert.Equal("p[hi **bold]", Md("hi **bold"));
        Assert.Equal("p[hi <b>bold</b>]", Md("hi **bold**"));
        Assert.Equal("p[run `code]", Md("run `code"));
        Assert.Equal("p[[label](htt]", Md("[label](htt"));
    }

    [Fact]
    public void StreamingPrefixesGrowIntoTheFinalTree()
    {
        const string Full = "Use **care**:\n\n```sh\nls\n```\n- done";
        for (var n = 0; n <= Full.Length; n++)
        {
            _ = Markdown.Parse(Full[..n]);
        }

        Assert.Equal("p[Use <b>care</b>:] code(sh)\"ls\" ul{done}", Md(Full));
    }

    [Fact]
    public void OnlyHttpLinksSurvive()
    {
        Assert.False(Markdown.IsSafeUrl("javascript:alert(1)"));
        Assert.False(Markdown.IsSafeUrl("data:text/html,x"));
        Assert.False(Markdown.IsSafeUrl("file:///etc/passwd"));
        Assert.False(Markdown.IsSafeUrl("/rel"));
        Assert.True(Markdown.IsSafeUrl("https://a.b/c"));
        Assert.Equal("p[see <a https://a.b/c>https://a.b/c</a>.]", Md("see https://a.b/c."));
        Assert.Equal("p[<a https://x.y>docs</a> and evil)]", Md("[docs](https://x.y) and [evil](javascript:alert(1))"));
        Assert.Equal("p[alt text]", Md("![alt text](https://img.example/x.png)"));
    }

    [Fact]
    public void RawHtmlIsText()
    {
        Assert.Equal("p[<script>alert(1)</script>]", Md("<script>alert(1)</script>"));
    }

    [Fact]
    public void LongInputIsCut()
    {
        var blocks = Markdown.Parse(new string('a', Markdown.MaxInput + 10));
        Assert.Equal("p[… (truncated)]", Dump(blocks[^1]));
    }
}
