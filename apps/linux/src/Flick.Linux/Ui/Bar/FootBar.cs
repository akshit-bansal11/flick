using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Flick.Ui.Bar;

/// <summary>The foot line, like <c>.foot</c> in launcher.css: the brand, key hints and one notice, over a 1 px line.</summary>
internal sealed class FootBar : Border
{
    private readonly TextBlock notice;

    /// <summary>Builds the foot for <paramref name="look"/>.</summary>
    public FootBar(Look look)
    {
        notice = Label(string.Empty, look.Text, FontWeight.Normal);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Tokens.Sp8, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Label(Brand.DisplayName, look.Text, FontWeight.SemiBold));
        row.Children.Add(Label("esc close", look.Muted, FontWeight.Normal));
        row.Children.Add(notice);

        Height = Tokens.FootHeight;
        Background = look.Bg;
        BorderBrush = look.Line;
        BorderThickness = new Thickness(0, 1, 0, 0);
        Padding = new Thickness(Tokens.Sp8, 0);
        Child = row;
    }

    /// <summary>The line after the hints, for example a failed launch or "Copied"; null clears it.</summary>
    public string? Notice
    {
        get => notice.Text;
        set => notice.Text = value ?? string.Empty;
    }

    private static TextBlock Label(string text, IBrush brush, FontWeight weight) => new()
    {
        Text = text,
        FontFamily = Look.Mono,
        FontSize = Tokens.FsCaption,
        FontWeight = weight,
        Foreground = brush,
    };
}
