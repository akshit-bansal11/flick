using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Flick.Ui.Bar;

namespace Flick.Ui.Snip;

/// <summary>
/// The overlay's veil over the frozen capture: dimmed outside the selection or the window under the pointer (more while a card shows),
/// its outline, and the function and hint line at the top while an area or a pixel is being chosen.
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
        var colour = state.Fn == SnipFn.Colour;
        SnipRect? shown = state.Area == SnipArea.Window && state.Picking && state.Hover is { } hover && hover < state.Windows.Count ? state.Windows[hover] : state.Rect;
        using (context.PushOpacity(state.ShowsCard ? SnipLook.Scrim + SnipLook.ScrimCard : SnipLook.Scrim))
        {
            if (shown is { } r && !colour)
            {
                var hole = new Rect(r.X, r.Y, r.W, r.H);
                context.FillRectangle(look.Bg, new Rect(0, 0, all.Width, hole.Top));
                context.FillRectangle(look.Bg, new Rect(0, hole.Bottom, all.Width, Math.Max(0, all.Height - hole.Bottom)));
                context.FillRectangle(look.Bg, new Rect(0, hole.Top, hole.Left, hole.Height));
                context.FillRectangle(look.Bg, new Rect(hole.Right, hole.Top, Math.Max(0, all.Width - hole.Right), hole.Height));
            }
            else if (!colour)
            {
                context.FillRectangle(look.Bg, all);
            }
        }

        if (shown is { } outline && !colour)
        {
            context.DrawRectangle(null, new Pen(look.Accent, state.Phase == SnipPhase.Selecting ? SnipLook.MidOutline : SnipLook.Outline), new Rect(outline.X, outline.Y, outline.W, outline.H));
        }

        if (state.Picking)
        {
            var line = Draw.Text(state.Fn.Label() + "  ·  " + SnipCard.Hint(state.Fn, state.Area, state.Windows.Count > 0), Tokens.FsCaption, FontWeight.Medium, look.Text);
            var box = new Rect(((all.Width - line.Width) / 2) - Tokens.Sp6, Tokens.Sp8, line.Width + (Tokens.Sp6 * 2), line.Height + (Tokens.Sp4 * 2));
            context.DrawRectangle(look.Panel, new Pen(look.Line, 1), box, Tokens.RControl, Tokens.RControl);
            context.DrawText(line, new Point(box.X + Tokens.Sp6, box.Y + Tokens.Sp4));
        }
    }
}
