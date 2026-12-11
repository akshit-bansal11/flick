using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Flick.Ui.Snip;

/// <summary>The result card's body (<c>CardBody.tsx</c>): the skeleton while translating, the translation, the picked colour, the toast or the error.</summary>
internal static class CardBody
{
    /// <summary>The body for <paramref name="s"/>, drawn with <paramref name="look"/>.</summary>
    public static Control For(SnipState s, Look look)
    {
        var body = new StackPanel { Spacing = Tokens.Sp4 };
        if (s.Error is { } error)
        {
            body.Children.Add(Line(error.Message, look.Text));
        }
        else if (s.Phase == SnipPhase.Working)
        {
            body.Children.Add(Line(SnipCard.Translating, look.Muted));
            for (var i = 0; i < SnipLook.SkeletonLines; i++)
            {
                body.Children.Add(new Border { Height = Tokens.Sp5, Background = look.Surface, CornerRadius = new CornerRadius(Tokens.RControl) });
            }
        }
        else if (SnipCard.Toast(s) is { } toast)
        {
            body.Children.Add(Line(toast, look.Text));
        }
        else if (s.Result is SnipResult.Picked picked)
        {
            var c = picked.Colour;
            body.Children.Add(new Border
            {
                Height = Tokens.Row,
                Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)),
                BorderBrush = look.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(Tokens.RControl),
            });
            body.Children.Add(Text(c.Hex + "\n" + c.RgbText + "\n" + c.OklchText, look.Text, look));
        }
        else if (s.Result is SnipResult.Translated { Value: var t })
        {
            if (t.Strict == t.Conversational)
            {
                Section(body, "Translation", t.Conversational, look);
            }
            else
            {
                Section(body, "Natural", t.Conversational, look);
                Section(body, "Literal", t.Strict, look);
            }

            Section(body, SnipCard.OriginalTitle(t), t.Source.Length > 0 ? t.Source : SnipCard.ReadFromImage, look);
            body.Children.Add(Line(SnipCard.Disclosure(t), look.Muted));
        }

        return body;
    }

    private static void Section(StackPanel body, string title, string text, Look look)
    {
        body.Children.Add(Line(title, look.Muted));
        body.Children.Add(Text(text, look.Text, look));
    }

    private static TextBlock Line(string text, IBrush brush) => new()
    {
        Text = text,
        Foreground = brush,
        FontFamily = Look.Mono,
        FontSize = Tokens.FsCaption,
        TextWrapping = TextWrapping.Wrap,
    };

    // Translations and colour values can be selected and copied by hand as well as with the buttons.
    private static SelectableTextBlock Text(string text, IBrush brush, Look look) => new()
    {
        Text = text,
        Foreground = brush,
        FontFamily = Look.Sans,
        FontSize = Tokens.FsBody,
        TextWrapping = TextWrapping.Wrap,
        SelectionBrush = look.Sel,
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };
}
