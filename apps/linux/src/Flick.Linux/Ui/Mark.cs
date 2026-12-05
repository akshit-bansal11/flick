using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Flick.Ui;

/// <summary>
/// The tray mark, drawn rather than shipped: an accent tile with the brand's first letter in the on-accent colour. The icon
/// pipeline (icons.yml) will replace it with the real mark once the artwork is rendered on GitHub.
/// </summary>
internal sealed class Mark(Look look) : Control
{
    private const int Pixels = 64;

    /// <summary>The mark as a PNG stream positioned at its start, for <see cref="WindowIcon"/>.</summary>
    public static MemoryStream Png(Look look)
    {
        var mark = new Mark(look);
        var size = new Size(Pixels, Pixels);
        mark.Measure(size);
        mark.Arrange(new Rect(size));
        using var bitmap = new RenderTargetBitmap(new PixelSize(Pixels, Pixels));
        bitmap.Render(mark);
        var stream = new MemoryStream();
        bitmap.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        return stream;
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) => new(Pixels, Pixels);

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(look.Accent, null, new Rect(0, 0, Pixels, Pixels), Pixels * 0.22, Pixels * 0.22);
        var letter = Bar.Draw.Text(Brand.DisplayName[..1].ToLowerInvariant(), Pixels * 0.7, FontWeight.SemiBold, look.OnAccent);
        context.DrawText(letter, new Point((Pixels - letter.Width) / 2, (Pixels - letter.Height) / 2));
    }
}
