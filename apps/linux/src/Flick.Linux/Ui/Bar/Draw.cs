using System.Globalization;
using Avalonia.Media;

namespace Flick.Ui.Bar;

/// <summary>Text for the custom-drawn controls.</summary>
internal static class Draw
{
    /// <summary>A line of text in the app chrome face (<see cref="Look.Mono"/>), ready for <c>DrawingContext.DrawText</c>.</summary>
    public static FormattedText Text(string text, double size, FontWeight weight, IBrush brush) =>
        new(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(Look.Mono, FontStyle.Normal, weight),
            size,
            brush);
}
