using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Flick.Ui.Bar;

/// <summary>
/// The Ask body, after <c>QueryView.tsx</c> and <c>Attachment.tsx</c>: the attached text, the models in fallback order, the effort, the
/// question, the AI disclosure line, then the answer. Everything shown comes from an <see cref="AskDisplay"/>. The answer is model output,
/// drawn as Markdown by <see cref="MarkdownView"/>, which makes nothing clickable: nothing in it can open a link or run an action.
/// </summary>
internal sealed class AskView : Border
{
    private readonly Look look;
    private readonly StackPanel column = new() { Spacing = Tokens.Sp5, Margin = new Thickness(Tokens.Sp9) };

    /// <summary>Builds the view for <paramref name="look"/>.</summary>
    public AskView(Look look)
    {
        this.look = look;
        Child = new ScrollViewer { Content = column, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    /// <summary>Draws <paramref name="display"/>.</summary>
    public void Show(AskDisplay display)
    {
        column.Children.Clear();
        if (display.AttachmentHead is { } head)
        {
            Add(head + "    remove: Ctrl+Shift+X", Tokens.FsCaption, look.Muted, FontWeight.Medium, Look.Mono);
            if (display.AttachmentBody is { Length: > 0 } body)
            {
                Add(body, Tokens.FsCaption, display.AttachmentBlocked ? look.AccentText : look.Text, FontWeight.Normal, Look.Mono);
            }
        }

        if (display.NoProvider)
        {
            Add(AskDisplay.EmptyTitle, Tokens.FsBody, look.Text, FontWeight.SemiBold, Look.Sans);
            Add(AskDisplay.EmptyBody, Tokens.FsBody, look.Muted, FontWeight.Normal, Look.Sans);
            return;
        }

        if (display.Models.Count > 0)
        {
            Add("# models, fallback order", Tokens.FsCaption, look.Muted, FontWeight.Normal, Look.Mono);
            for (var i = 0; i < display.Models.Count; i++)
            {
                Add((i == display.SelectedModel ? "› " : "  ") + display.Models[i], Tokens.FsBody, look.Text, FontWeight.Normal, Look.Mono);
            }
        }

        if (display.Effort is { } effort)
        {
            Add("# effort  " + effort + "  (Shift+Tab)", Tokens.FsCaption, look.Muted, FontWeight.Normal, Look.Mono);
        }

        if (display.Question is { } question)
        {
            Add(question, Tokens.FsBody, look.Text, FontWeight.SemiBold, Look.Sans);
        }

        if (display.Marker is { } marker)
        {
            Add(marker, Tokens.FsCaption, look.Muted, FontWeight.Normal, Look.Sans);
        }

        if (display.Thinking)
        {
            Add("thinking…", Tokens.FsCaption, look.Muted, FontWeight.Medium, Look.Mono);
        }

        if (display.Answer.Length > 0)
        {
            column.Children.Add(new MarkdownView(look, display.Answer));
        }

        if (display.Error is { } error)
        {
            Add(error, Tokens.FsBody, look.AccentText, FontWeight.Normal, Look.Sans);
        }
    }

    private void Add(string text, double size, IBrush brush, FontWeight weight, FontFamily face) =>
        column.Children.Add(new TextBlock
        {
            Text = text,
            FontFamily = face,
            FontSize = size,
            FontWeight = weight,
            Foreground = brush,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        });
}
