using Flick.Platform;

namespace Flick;

/// <summary>The pure parts of the X11 and portal captures: the monitor under the pointer, pixel conversion and the portal request path.</summary>
public class SnipCaptureTests
{
    [Fact]
    public void TheMonitorUnderThePointerIsChosenElseTheFirst()
    {
        List<(int X, int Y, int W, int H)> monitors = [(0, 0, 1920, 1080), (1920, 0, 2560, 1440)];
        Assert.Equal((1920, 0, 2560, 1440), X11Capture.Under(monitors, 2000, 500));
        Assert.Equal((0, 0, 1920, 1080), X11Capture.Under(monitors, 100, 100));
        Assert.Equal((0, 0, 1920, 1080), X11Capture.Under(monitors, -5, 5000));
        Assert.Null(X11Capture.Under([], 0, 0));
    }

    [Fact]
    public void A32BitPixmapBecomesRgbaThroughItsMasks()
    {
        // Two pixels a line, one padding word, little-endian BGRX as a 24-bit TrueColor visual stores them.
        byte[] data = [0x30, 0x20, 0x10, 0x00, 0xFF, 0x80, 0x00, 0x00, 9, 9, 9, 9];
        var rgba = X11Capture.ToRgba(data, 2, 1, 12, 32, false, 0xFF0000, 0x00FF00, 0x0000FF);
        byte[] expected = [0x10, 0x20, 0x30, 255, 0x00, 0x80, 0xFF, 255];
        Assert.Equal(expected, rgba);
    }

    [Fact]
    public void ABigEndianPixmapReadsTheSameColour()
    {
        byte[] data = [0x00, 0x10, 0x20, 0x30];
        byte[] expected = [0x10, 0x20, 0x30, 255];
        Assert.Equal(expected, X11Capture.ToRgba(data, 1, 1, 4, 32, true, 0xFF0000, 0x00FF00, 0x0000FF));
    }

    [Fact]
    public void AnotherDepthIsRefusedWithACardMessage()
    {
        var error = Assert.Throws<SnipCaptureException>(() => X11Capture.ToRgba(new byte[8], 2, 1, 4, 16, false, 0xF800, 0x07E0, 0x001F));
        Assert.Equal("capture", error.Error.Code);
    }

    [Fact]
    public void ThePortalRequestPathFollowsTheConnectionName() =>
        Assert.Equal("/org/freedesktop/portal/desktop/request/1_42/flickabc", PortalScreenshot.RequestPath(":1.42", "flickabc"));
}
