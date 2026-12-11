using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Flick.Ui.Bar;

namespace Flick.Ui.Snip;

/// <summary>Colour mode's loupe: the 9 by 9 pixels around the point, magnified, the centre one outlined, and its hex below.</summary>
internal sealed class Loupe : Control
{
    private readonly Look look;
    private SnipColour?[] cells = [];

    /// <summary>A loupe drawn with <paramref name="look"/>.</summary>
    public Loupe(Look look)
    {
        this.look = look;
        Width = SnipLook.LoupeWidth;
        Height = SnipLook.LoupeHeight;
        IsHitTestVisible = false;
    }

    /// <summary>Shows the pixels of <paramref name="shot"/> around <paramref name="point"/>.</summary>
    public void Update(SnipShot shot, SnipPoint point)
    {
        cells = shot.Loupe(point);
        InvalidateVisual();
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(look.Panel, new Pen(look.Line, 1), new Rect(Bounds.Size), Tokens.RWindow, Tokens.RWindow);
        var grid = SnipLook.LoupeCells * SnipLook.LoupeCell;
        var left = (SnipLook.LoupeWidth - grid) / 2;
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i] is { } c)
            {
                var cell = new Rect(left + ((i % SnipLook.LoupeCells) * SnipLook.LoupeCell), left + ((i / SnipLook.LoupeCells) * SnipLook.LoupeCell), SnipLook.LoupeCell, SnipLook.LoupeCell);
                context.FillRectangle(new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)), cell);
            }
        }

        var middle = (SnipLook.LoupeCells / 2) * SnipLook.LoupeCell;
        context.DrawRectangle(null, new Pen(look.Accent, SnipLook.MidOutline), new Rect(left + middle, left + middle, SnipLook.LoupeCell, SnipLook.LoupeCell));
        if (cells.Length > 0 && cells[cells.Length / 2] is { } centre)
        {
            var hex = Draw.Text(centre.Hex, Tokens.FsBody, FontWeight.Medium, look.Text);
            context.DrawText(hex, new Point((SnipLook.LoupeWidth - hex.Width) / 2, left + grid + Tokens.Sp3));
        }
    }
}
