namespace Flick;

/// <summary>The capture seam with a fake image: crops, the loupe, the protected-video sample, the PNG codec and the HiDPI scale.</summary>
public class SnipShotTests
{
    // A 4 by 3 image whose pixel (x, y) is (x*10, y*10, x+y), at 2 physical pixels per logical one.
    private sealed class FakeCapture : ISnipCapture
    {
        public Task<SnipShot> Capture(CancellationToken cancellationToken)
        {
            var rgba = new byte[4 * 3 * 4];
            for (var y = 0; y < 3; y++)
            {
                for (var x = 0; x < 4; x++)
                {
                    var at = ((y * 4) + x) * 4;
                    (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]) = ((byte)(x * 10), (byte)(y * 10), (byte)(x + y), 255);
                }
            }

            return Task.FromResult(new SnipShot(rgba, 4, 3, 2));
        }
    }

    private sealed class DeniedCapture : ISnipCapture
    {
        public Task<SnipShot> Capture(CancellationToken cancellationToken) => throw new SnipCaptureException(SnipError.Permission);
    }

    private static Task<SnipShot> Shot() => new FakeCapture().Capture(TestContext.Current.CancellationToken);

    [Fact]
    public async Task TheShotReadsPixelsUnderLogicalPoints()
    {
        var shot = await Shot();
        Assert.Equal(new SnipSize(2, 1.5), shot.Logical);
        Assert.Equal(new SnipColour(30, 20, 5), shot.ColourAt(new SnipPoint(1.6, 1.2)));
        Assert.Null(shot.ColourAt(new SnipPoint(2, 0)));
        Assert.Null(shot.ColourAt(new SnipPoint(-0.1, 0)));
    }

    [Fact]
    public async Task TheLoupeIsNineByNineWithEmptyCellsOffTheImage()
    {
        var shot = await Shot();
        var cells = shot.Loupe(new SnipPoint(0, 0));
        Assert.Equal(81, cells.Length);
        Assert.Equal(new SnipColour(0, 0, 0), cells[40]);
        Assert.Equal(new SnipColour(10, 10, 2), cells[50]);
        Assert.Null(cells[0]);
    }

    [Fact]
    public async Task ACropCopiesTheRowsOfTheRectangle()
    {
        var shot = await Shot();
        var crop = shot.Crop(new SnipPixelRect(1, 1, 2, 2));
        Assert.Equal(16, crop.Length);
        Assert.Equal(new SnipColour(10, 10, 2), SnipPixels.At(crop, 0));
        Assert.Equal(new SnipColour(20, 20, 4), SnipPixels.At(crop, 3));
    }

    [Fact]
    public void ABlackAreaIsCaughtFromItsSample()
    {
        var shot = new SnipShot(new byte[300 * 200 * 4], 300, 200, 1);
        var sample = shot.Sample(new SnipPixelRect(0, 0, 300, 200));
        Assert.Equal(SnipShot.SampleSide * SnipShot.SampleSide * 4, sample.Length);
        Assert.True(SnipPixels.IsMostlyBlack(sample));
    }

    [Fact]
    public async Task ARefusedCaptureCarriesTheCardMessage()
    {
        var error = await Assert.ThrowsAsync<SnipCaptureException>(() => new DeniedCapture().Capture(TestContext.Current.CancellationToken));
        Assert.Equal(SnipError.Permission, error.Error);
    }

    [Fact]
    public async Task APngRoundTripsAndIsOpaque()
    {
        var shot = await Shot();
        var rgba = shot.Rgba.ToArray();
        rgba[3] = 7;
        var (back, width, height) = SnipPng.Decode(SnipPng.Encode(rgba, 4, 3));
        Assert.Equal((4, 3), (width, height));
        rgba[3] = 255;
        Assert.Equal(rgba, back);
    }

    [Fact]
    public void ADamagedPngIsRefused()
    {
        Assert.Throws<InvalidDataException>(() => SnipPng.Decode([1, 2, 3]));
        var png = SnipPng.Encode(new byte[16], 2, 2);
        Assert.Throws<InvalidDataException>(() => SnipPng.Decode(png.AsSpan(0, png.Length - 20)));
    }

    [Fact]
    public void ABigImageIsAveragedDownToTheApiEdge()
    {
        var (rgba, width, height) = SnipPng.FitLongEdge(new byte[3136 * 10 * 4], 3136, 10, SnipPixels.ApiMaxEdge);
        Assert.Equal((1568, 5), (width, height));
        Assert.Equal(1568 * 5 * 4, rgba.Length);
    }

    [Theory]
    [InlineData("Xft.dpi:\t192\nXft.antialias:\t1", null, 2.0)]
    [InlineData("Xft.antialias:\t1", null, 1.0)]
    [InlineData("Xft.dpi:\t144", "2", 2.0)]
    [InlineData(null, "x", 1.0)]
    [InlineData("Xft.dpi: 120", "0", 1.25)]
    public void TheScaleComesFromGdkScaleThenXftDpi(string? resources, string? gdkScale, double scale) =>
        Assert.Equal(scale, SnipScale.From(resources, gdkScale));
}
