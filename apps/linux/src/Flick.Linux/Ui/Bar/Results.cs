using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Flick.Platform;

namespace Flick.Ui.Bar;

/// <summary>
/// The result list, drawn like <c>.row</c> in launcher.css: one <see cref="Tokens.Row"/> high row per item with its icon, the title in
/// text colour and the subtitle muted after it; the selected row sits on the selection colour. App icons are PNG files from the hicolor
/// theme or pixmaps at the size nearest the icon box; an app with none (SVG only) shows a generic glyph. The reducer decides what is
/// listed and selected; this only draws it.
/// </summary>
internal sealed class Results(Look look, IReadOnlyList<string> dataDirs) : Control
{
    private const double IconBox = 18;
    private const int IconPixels = 32;
    private const string AppGlyph = "▪";

    private readonly Dictionary<string, Bitmap?> icons = new(StringComparer.Ordinal);
    private IReadOnlyList<Item> items = [];
    private int selected;

    /// <summary>Lists <paramref name="rows"/> with row <paramref name="index"/> selected.</summary>
    public void Show(IReadOnlyList<Item> rows, int index)
    {
        items = rows;
        selected = index;
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, Math.Min(items.Count * Tokens.Row, double.IsInfinity(availableSize.Height) ? double.MaxValue : availableSize.Height));

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        for (var i = 0; i < items.Count && i * Tokens.Row < Bounds.Height; i++)
        {
            var top = i * Tokens.Row;
            var item = items[i];
            if (i == selected)
            {
                context.DrawRectangle(look.Sel, null, new Rect(0, top, Bounds.Width, Tokens.Row));
            }

            DrawIcon(context, item, new Rect(Tokens.Sp7, top + ((Tokens.Row - IconBox) / 2), IconBox, IconBox));
            var left = Tokens.Sp7 + IconBox + Tokens.Sp5;
            var title = Draw.Text(item.Title, Tokens.FsBody, FontWeight.Normal, look.Text);
            context.DrawText(title, new Point(left, top + ((Tokens.Row - title.Height) / 2)));
            if (item.Subtitle.Length > 0)
            {
                var sub = Draw.Text(item.Subtitle, Tokens.FsCaption, FontWeight.Normal, look.Muted);
                context.DrawText(sub, new Point(left + title.Width + Tokens.Sp5, top + ((Tokens.Row - sub.Height) / 2)));
            }
        }
    }

    private void DrawIcon(DrawingContext context, Item item, Rect box)
    {
        if (Icon(item.Icon) is { } bitmap)
        {
            context.DrawImage(bitmap, new Rect(bitmap.Size), box);
            return;
        }

        var glyph = Draw.Text(AppGlyph, Tokens.FsBody, FontWeight.Normal, look.Muted);
        context.DrawText(glyph, new Point(box.X + ((box.Width - glyph.Width) / 2), box.Y + ((box.Height - glyph.Height) / 2)));
    }

    private Bitmap? Icon(IconRef? icon)
    {
        if (icon is not IconRef.Named named)
        {
            return null;
        }

        if (icons.TryGetValue(named.Name, out var cached))
        {
            return cached;
        }

        Bitmap? bitmap = null;
        try
        {
            if (IconLookup.Find(named.Name, IconPixels, dataDirs) is { } file)
            {
                bitmap = new Bitmap(file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Log.Write($"Icon {named.Name} could not be read: {e.Message}");
        }

        icons[named.Name] = bitmap;
        return bitmap;
    }
}
