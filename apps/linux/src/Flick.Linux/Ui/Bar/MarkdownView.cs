using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace Flick.Ui.Bar;

/// <summary>
/// A Markdown answer drawn as Avalonia text, after <c>Markdown.tsx</c> and <c>markdown.css</c>: paragraphs, headings, lists, quotes, rules,
/// inline and fenced code. The tree comes from <see cref="Markdown.Parse"/>; nothing is HTML. Links are coloured text followed by their
/// address, and nothing in the answer can be clicked: model output never opens a link or runs an action.
/// </summary>
internal sealed class MarkdownView : StackPanel
{
    private readonly Look look;

    /// <summary>Draws <paramref name="text"/>, a whole answer or the part streamed so far.</summary>
    public MarkdownView(Look look, string text)
        : this(look, Markdown.Parse(text), look.Text)
    {
    }

    private MarkdownView(Look look, IReadOnlyList<MdBlock> blocks, IBrush foreground)
    {
        this.look = look;
        Spacing = Tokens.Sp4;
        foreach (var block in blocks)
        {
            Children.Add(Block(block, foreground));
        }
    }

    private Control Block(MdBlock block, IBrush foreground) => block switch
    {
        MdHeading h => Prose(h.Inlines, h.Level <= 2 ? Tokens.FsTitle : Tokens.FsBody, FontWeight.SemiBold, foreground),
        MdCodeBlock c => CodeBlock(c),
        MdList l => List(l, foreground),
        MdQuote q => new Border
        {
            BorderBrush = look.Line,
            BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(Tokens.Sp5, 0, 0, 0),
            Child = new MarkdownView(look, q.Blocks, look.Muted),
        },
        MdRule => new Border { Height = 1, Background = look.Line, Margin = new Thickness(0, Tokens.Sp4) },
        MdParagraph p => Prose(p.Inlines, Tokens.FsBody, FontWeight.Normal, foreground),
        _ => new TextBlock(),
    };

    private TextBlock Prose(IReadOnlyList<MdInline> inlines, double size, FontWeight weight, IBrush foreground)
    {
        var runs = new InlineCollection();
        Append(runs, inlines, weight, false);
        return new TextBlock
        {
            Inlines = runs,
            FontFamily = Look.Sans,
            FontSize = size,
            FontWeight = weight,
            LineHeight = size * Tokens.LhAnswer,
            Foreground = foreground,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
    }

    // Spans are flattened to runs that carry their emphasis, so no nesting of Avalonia spans is needed.
    private void Append(InlineCollection runs, IReadOnlyList<MdInline> inlines, FontWeight weight, bool italic)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case MdText t:
                    runs.Add(Plain(t.Value, weight, italic));
                    break;
                case MdStrong s:
                    Append(runs, s.Children, FontWeight.SemiBold, italic);
                    break;
                case MdEm e:
                    Append(runs, e.Children, weight, true);
                    break;
                case MdCode c:
                    var code = Plain(c.Value, weight, italic);
                    code.FontFamily = Look.Mono;
                    code.FontSize = Tokens.FsCaption;
                    code.Background = look.Surface;
                    runs.Add(code);
                    break;
                case MdLink l:
                    var start = runs.Count;
                    Append(runs, l.Children, weight, italic);
                    for (var i = start; i < runs.Count; i++)
                    {
                        runs[i].Foreground = look.AccentText;
                        runs[i].TextDecorations = TextDecorations.Underline;
                    }

                    if (l.Children is not [MdText only] || only.Value != l.Url)
                    {
                        runs.Add(new Run(" (" + l.Url + ")") { Foreground = look.Muted });
                    }

                    break;
                case MdBreak:
                    runs.Add(new LineBreak());
                    break;
            }
        }
    }

    private static Run Plain(string text, FontWeight weight, bool italic) =>
        new(text) { FontWeight = weight, FontStyle = italic ? FontStyle.Italic : FontStyle.Normal };

    private Border CodeBlock(MdCodeBlock block)
    {
        var body = new StackPanel { Spacing = Tokens.Sp2 };
        if (block.Lang.Length > 0)
        {
            body.Children.Add(Mono(block.Lang, look.Muted));
        }

        body.Children.Add(Mono(block.Text, look.Text));
        return new Border
        {
            Background = look.Surface,
            BorderBrush = look.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Tokens.RControl),
            Padding = new Thickness(Tokens.Sp6, Tokens.Sp4),
            Child = body,
        };
    }

    private static TextBlock Mono(string text, IBrush brush) => new()
    {
        Text = text,
        FontFamily = Look.Mono,
        FontSize = Tokens.FsCaption,
        Foreground = brush,
        TextWrapping = TextWrapping.Wrap,
    };

    private StackPanel List(MdList list, IBrush foreground)
    {
        var panel = new StackPanel { Spacing = Tokens.Sp2 };
        for (var i = 0; i < list.Items.Count; i++)
        {
            var item = list.Items[i];
            var marker = new TextBlock
            {
                Text = list.Ordered ? (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "." : "•",
                FontFamily = Look.Sans,
                FontSize = Tokens.FsBody,
                LineHeight = Tokens.FsBody * Tokens.LhAnswer,
                Foreground = look.Muted,
                MinWidth = Tokens.Sp8,
                Margin = new Thickness(0, 0, Tokens.Sp3, 0),
            };
            var content = new StackPanel { Spacing = Tokens.Sp2 };
            content.Children.Add(Prose(item.Inlines, Tokens.FsBody, FontWeight.Normal, foreground));
            if (item.Sub is { } sub)
            {
                content.Children.Add(List(sub, foreground));
            }

            var row = new DockPanel();
            DockPanel.SetDock(marker, Dock.Left);
            row.Children.Add(marker);
            row.Children.Add(content);
            panel.Children.Add(row);
        }

        return panel;
    }
}
