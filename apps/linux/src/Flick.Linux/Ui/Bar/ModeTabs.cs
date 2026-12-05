using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Flick.Ui.Bar;

/// <summary>
/// The mode tab strip, drawn like <c>.tabs</c> in launcher.css: an "all" tab and one per mode, the prefix in accent text and the
/// label lower-case; the selected tab sits on the panel colour with a 2 px accent underline. Selection arrives with the reducer
/// (milestone 2.4); until then "all" is selected.
/// </summary>
internal sealed class ModeTabs(Look look) : Control
{
    /// <summary>The strip's height: the tab plus the 1 px line under it.</summary>
    public const double StripHeight = Tokens.TabHeight + 1;

    private const double TabPadding = Tokens.Sp5;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, StripHeight);

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(look.Bg, null, new Rect(Bounds.Size));
        context.DrawRectangle(look.Line, null, new Rect(0, Tokens.TabHeight, Bounds.Width, 1));

        var x = TabPadding;
        var selected = true;
        foreach (var (prefix, name) in Tabs())
        {
            var bold = prefix.Length == 0 ? null : Draw.Text(prefix, Tokens.FsCaption, FontWeight.Medium, look.AccentText);
            var label = Draw.Text(name, Tokens.FsCaption, FontWeight.Normal, selected ? look.Text : look.Muted);
            var width = (bold?.Width ?? 0) + label.Width + (2 * TabPadding);
            if (selected)
            {
                context.DrawRectangle(look.Panel, null, new Rect(x, 0, width, Tokens.TabHeight));
                context.DrawRectangle(look.Accent, null, new Rect(x, Tokens.TabHeight - Tokens.Sp1 + 1, width, Tokens.Sp1));
            }

            var top = (Tokens.TabHeight - label.Height) / 2;
            if (bold is not null)
            {
                context.DrawText(bold, new Point(x + TabPadding, top));
            }

            context.DrawText(label, new Point(x + TabPadding + (bold?.Width ?? 0), top));
            x += width + Tokens.Sp1;
            selected = false;
        }
    }

    private static IEnumerable<(string Prefix, string Name)> Tabs() =>
        new[] { (string.Empty, "all") }.Concat(Modes.All.Select(m => (m.Prefix, m.Label.ToLowerInvariant())));
}
