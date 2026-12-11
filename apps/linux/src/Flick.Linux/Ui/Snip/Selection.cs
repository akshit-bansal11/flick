using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Flick.Ui.Bar;

namespace Flick.Ui.Snip;

/// <summary>
/// The overlay's veil over the frozen capture: dimmed outside the selection (more while a card shows), the selection's outline, and
/// the mode and hint line at the top while an area or a pixel is being chosen.
/// </summary>
internal sealed class Selection(Look look) : Control
{
    private SnipState state = new();

    /// <summary>Draws <paramref name="next"/>.</summary>
    public void Update(SnipState next)
    {
        state = next;
        InvalidateVisual();
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        using (context.PushOpacity(state.ShowsCard ? SnipLook.Scrim + SnipLook.ScrimCard : SnipLook.Scrim))
        {
            if (state.Rect is { } r && state.Mode != SnipMode.Colour)
            {
                var hole = new Rect(r.X, r.Y, r.W, r.H);
                context.FillRectangle(look.Bg, new Rect(0, 0, all.Width, hole.Top));
                context.FillRectangle(look.Bg, new Rect(0, hole.Bottom, all.Width, Math.Max(0, all.Height - hole.Bottom)));
                context.FillRectangle(look.Bg, new Rect(0, hole.Top, hole.Left, hole.Height));
                context.FillRectangle(look.Bg, new Rect(hole.Right, hole.Top, Math.Max(0, all.Width - hole.Right), hole.Height));
            }
            else if (state.Mode != SnipMode.Colour)
            {
                context.FillRectangle(look.Bg, all);
            }
        }

        if (state.Rect is { } outline && state.Mode != SnipMode.Colour)
        {
            context.DrawRectangle(null, new Pen(look.Accent, state.Phase == SnipPhase.Selecting ? SnipLook.MidOutline : SnipLook.Outline), new Rect(outline.X, outline.Y, outline.W, outline.H));
        }

        if (state.Picking)
        {
            var line = Draw.Text(state.Mode.OverlayLabel() + "  ·  " + (state.Mode == SnipMode.Colour ? SnipCard.ColourHint : SnipCard.AreaHint), Tokens.FsCaption, FontWeight.Medium, look.Text);
            var box = new Rect(((all.Width - line.Width) / 2) - Tokens.Sp6, Tokens.Sp8, line.Width + (Tokens.Sp6 * 2), line.Height + (Tokens.Sp4 * 2));
            context.DrawRectangle(look.Panel, new Pen(look.Line, 1), box, Tokens.RControl, Tokens.RControl);
            context.DrawText(line, new Point(box.X + Tokens.Sp6, box.Y + Tokens.Sp4));
        }
    }
}
