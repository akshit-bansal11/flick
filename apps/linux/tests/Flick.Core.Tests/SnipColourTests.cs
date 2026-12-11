namespace Flick;

/// <summary><c>apps/desktop/src/snip/colour.test.ts</c> and the imaging checks of <c>crates/snip/src/imaging.rs</c>, ported.</summary>
public class SnipColourTests
{
    private static byte[] Pixels(int count, byte r, byte g, byte b) => [.. Enumerable.Range(0, count).SelectMany(_ => new[] { r, g, b, (byte)255 })];

    [Fact]
    public void WritesHexAndRgb()
    {
        var colour = new SnipColour(12, 34, 255);
        Assert.Equal("#0C22FF", colour.Hex);
        Assert.Equal("rgb(12, 34, 255)", colour.RgbText);
    }

    [Fact]
    public void BlackAndWhiteAreTheLightnessEndsWithNoHue()
    {
        Assert.Equal("oklch(0 0 0)", new SnipColour(0, 0, 0).OklchText);
        Assert.Equal("oklch(1 0 0)", new SnipColour(255, 255, 255).OklchText);
    }

    [Fact]
    public void MatchesThePublishedOklchOfSrgbRed() => Assert.Equal("oklch(0.628 0.258 29.2)", new SnipColour(255, 0, 0).OklchText);

    [Fact]
    public void AllBlackIsBlank() => Assert.True(SnipPixels.IsMostlyBlack(Pixels(400, 0, 0, 0)));

    [Fact]
    public void BlackWithAVisibleTextAreaIsNotBlank() => Assert.False(SnipPixels.IsMostlyBlack([.. Pixels(20, 255, 255, 255), .. Pixels(80, 0, 0, 0)]));

    [Fact]
    public void ADarkThemeIsNotBlank()
    {
        Assert.False(SnipPixels.IsMostlyBlack(Pixels(400, 30, 30, 30)));
        Assert.False(SnipPixels.IsMostlyBlack([]));
    }

    [Fact]
    public void TheLongEdgeIsScaledDownForTheApi()
    {
        Assert.Equal((1568, 523), SnipPixels.FitLongEdge(3000, 1000, SnipPixels.ApiMaxEdge));
        Assert.Equal((300, 120), SnipPixels.FitLongEdge(300, 120, SnipPixels.ApiMaxEdge));
    }

    [Fact]
    public void ReadsOnePixel() => Assert.Equal("#FA8000", SnipPixels.At([1, 2, 3, 255, 250, 128, 0, 255], 1).Hex);
}
