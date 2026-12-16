using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Flick.Ui.Bar;

/// <summary>
/// Translate's body, after <c>TranslateView.tsx</c>: the hint before the first Enter, "Translating…" while the request runs, the error as
/// a sentence, or the result (target language, the original, Natural, Literal and the AI disclosure line). Model output is shown as
/// plain text: nothing in it is clickable.
/// </summary>
internal sealed class TranslateView : Border
{
    private readonly Look look;
    private readonly StackPanel column = new() { Spacing = Tokens.Sp4, Margin = new Thickness(Tokens.Sp9) };

    /// <summary>Builds the view for <paramref name="look"/>.</summary>
    public TranslateView(Look look)
    {
        this.look = look;
        Child = new ScrollViewer { Content = column, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    /// <summary>Draws <paramref name="t"/>.</summary>
    public void Show(TranslateState t)
    {
        column.Children.Clear();
        switch (t.Status)
        {
            case TranslateStatus.Idle:
                Note(TextTranslate.Hint);
                break;
            case TranslateStatus.Busy:
                Note(SnipTranslate.Translating);
                break;
            case TranslateStatus.Error:
                Body(t.Error ?? string.Empty);
                break;
            default:
                break;
        }

        if (t.Result is not { } r)
        {
            return;
        }

        Note("Into " + r.Target);
        Note(SnipTranslate.OriginalTitle(r));
        Body(r.Source.Length > 0 ? r.Source : SnipTranslate.ReadFromImage);
        Note("Natural");
        Body(r.Conversational);
        Note("Literal");
        Body(r.Strict);
        Note(SnipTranslate.Disclosure(r));
    }

    private void Note(string text) => column.Children.Add(new TextBlock
    {
        Text = text,
        Foreground = look.Muted,
        FontFamily = Look.Mono,
        FontSize = Tokens.FsCaption,
        TextWrapping = TextWrapping.Wrap,
    });

    // Translations can be selected and copied by hand as well as with the keys.
    private void Body(string text) => column.Children.Add(new SelectableTextBlock
    {
        Text = text,
        Foreground = look.Text,
        FontFamily = Look.Sans,
        FontSize = Tokens.FsBody,
        TextWrapping = TextWrapping.Wrap,
        SelectionBrush = look.Sel,
        HorizontalAlignment = HorizontalAlignment.Stretch,
    });
}
