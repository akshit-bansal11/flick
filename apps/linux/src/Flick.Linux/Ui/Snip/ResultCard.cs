using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Flick.Ui.Snip;

/// <summary>
/// The card beside the area (<c>ResultCard.tsx</c>): a toast saying what was copied or saved, an error with its fix, or an AI card with
/// the original on the left and the model's answer on the right (<c>AiBody</c>). It holds no logic; a pressed button goes to the overlay,
/// and the first is Enter's.
/// </summary>
internal sealed class ResultCard : Border
{
    private readonly Look look;
    private readonly Action<SnipCardAction> act;
    private (byte[] Png, Bitmap Image)? thumbnail;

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
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        DetachedFromVisualTree += (_, _) =>
        {
            thumbnail?.Image.Dispose();
            thumbnail = null;
        };
    }

    /// <summary>Shows the card for <paramref name="s"/>.</summary>
    public void Update(SnipState s)
    {
        var ai = SnipCard.IsAi(s);
        AutomationProperties.SetLiveSetting(this, s.Error is not null ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        Width = ai ? SnipLook.AiCardWidth : SnipLook.CardWidth;
        var rows = new StackPanel { Spacing = Tokens.Sp6 };
        if (SnipCard.Title(s) is { } title)
        {
            rows.Children.Add(Label(title, look.Text, Tokens.FsBody, FontWeight.SemiBold));
        }

        if (ai)
        {
            rows.Children.Add(AiBody(s));
            if (s.Result is SnipResult.Ai { Answer: var answer })
            {
                rows.Children.Add(Label(answer.Disclosure, look.Muted, Tokens.FsCaption));
            }
        }
        else
        {
            rows.Children.Add(Text(SnipCard.Body(s)));
        }

        if (s.Error is not null || ai)
        {
            rows.Children.Add(Buttons(s));
        }

        Child = rows;
    }

    // The original on the left, the answer on the right; each says what is happening while the model works.
    private Grid AiBody(SnipState s)
    {
        var answer = (s.Result as SnipResult.Ai)?.Answer;
        Control original;
        if (s.Video is { } video)
        {
            var facts = new StackPanel { Spacing = Tokens.Sp2 };
            facts.Children.Add(Text(video.Name));
            facts.Children.Add(Label(SnipAi.VideoFacts(video), look.Muted, Tokens.FsCaption));
            facts.Children.Add(Label(video.Path, look.Muted, Tokens.FsCaption));
            original = facts;
        }
        else if (answer is null)
        {
            original = Label(SnipCard.Doing(s.Fn), look.Muted, Tokens.FsCaption);
        }
        else if (answer.Thumbnail is { } png)
        {
            // Decoded once per answer; the card redraws on every pointer move.
            if (thumbnail is not { } shown || shown.Png != png)
            {
                thumbnail?.Image.Dispose();
                using var stream = new MemoryStream(png);
                shown = (png, new Bitmap(stream));
                thumbnail = shown;
            }

            original = new Image { Source = shown.Image, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(original, "The area that was sent");
        }
        else
        {
            original = Text(answer.Original);
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = Tokens.Sp8 };
        grid.Children.Add(Column("Original", original, 0));
        grid.Children.Add(Column("Result", answer is null ? Label(SnipCard.Waiting(s.Stage), look.Muted, Tokens.FsCaption) : Text(answer.Result), 1));
        return grid;
    }

    private StackPanel Column(string heading, Control body, int column)
    {
        var panel = new StackPanel { Spacing = Tokens.Sp3, VerticalAlignment = VerticalAlignment.Top };
        panel.Children.Add(Label(heading, look.Muted, Tokens.FsCaption, FontWeight.SemiBold));
        panel.Children.Add(body);
        Grid.SetColumn(panel, column);
        return panel;
    }

    private WrapPanel Buttons(SnipState s)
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

        return buttons;
    }

    private static TextBlock Label(string text, IBrush brush, double size, FontWeight? weight = null) =>
        new() { Text = text, FontFamily = Look.Mono, FontSize = size, FontWeight = weight ?? FontWeight.Normal, Foreground = brush, TextWrapping = TextWrapping.Wrap };

    // Untrusted text (OCR or model output) is only shown and selected, never acted on.
    private SelectableTextBlock Text(string text) => new()
    {
        Text = text,
        Foreground = look.Text,
        FontFamily = Look.Sans,
        FontSize = Tokens.FsBody,
        TextWrapping = TextWrapping.Wrap,
        SelectionBrush = look.Sel,
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };
}
