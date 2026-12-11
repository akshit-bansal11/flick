using Flick.Platform;

namespace Flick;

public class XTestPasteTests
{
    [Fact]
    public void APasteIsCtrlVThenOneLeftPerCaretUnit()
    {
        var events = XTestPaste.Sequence(37, 55, 113, 2);
        XTestPaste.KeyEvent[] expected =
        [
            new(37, true), new(55, true), new(55, false), new(37, false),
            new(113, true), new(113, false), new(113, true), new(113, false),
        ];
        Assert.Equal(expected, events);
    }

    [Fact]
    public void NoCaretMeansNoLeftPresses() => Assert.Equal(4, XTestPaste.Sequence(37, 55, 113, 0).Count);
}
