using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Flick.Ui.Snip;

/// <summary>
/// The card beside the area (<c>ResultCard.tsx</c>): a toast saying what was copied or saved, or an error with its fix. It holds no logic;
/// a pressed button goes to the overlay, and the first is Enter's.
/// </summary>
internal sealed class ResultCard : Border
{
    private readonly Look look;
    private readonly Action<SnipCardAction> act;

    /// <summary>A card drawn with <paramref name="look"/> that reports its buttons to <paramref name="act"/>.</summary>
    public ResultCard(Look look, Action<SnipCardAction> act)
    {
        this.look = look;
        this.act = act;
        Width = SnipLook.CardWidth;
        Background = look.Panel;
        BorderBrush = look.Line;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(Tokens.RWindow);
        Padding = new Thickness(Tokens.Sp8);
    }

    /// <summary>Shows the card for <paramref name="s"/>.</summary>
    public void Update(SnipState s)
    {
        var rows = new StackPanel { Spacing = Tokens.Sp6 };
        if (SnipCard.Title(s) is { } title)
        {
            rows.Children.Add(new TextBlock { Text = title, FontFamily = Look.Mono, FontSize = Tokens.FsBody, FontWeight = FontWeight.SemiBold, Foreground = look.Text });
        }

        rows.Children.Add(new SelectableTextBlock
        {
            Text = SnipCard.Body(s),
            Foreground = look.Text,
            FontFamily = Look.Sans,
            FontSize = Tokens.FsBody,
            TextWrapping = TextWrapping.Wrap,
            SelectionBrush = look.Sel,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        });
        if (s.Error is not null)
        {
            var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var action in SnipCard.Actions(s))
            {
                var button = new Button
                {
                    Content = action.Label,
                    FontFamily = Look.Mono,
                    FontSize = Tokens.FsCaption,
                    Margin = new Thickness(0, 0, Tokens.Sp4, Tokens.Sp4),
                    Foreground = buttons.Children.Count == 0 ? look.OnAccent : look.Text,
                    Background = buttons.Children.Count == 0 ? look.Accent : look.Surface,
                };
                button.Click += (_, _) => act(action);
                buttons.Children.Add(button);
            }

            rows.Children.Add(buttons);
        }

        Child = rows;
    }
}
