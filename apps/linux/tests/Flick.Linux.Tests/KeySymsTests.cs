using Flick.Platform;

namespace Flick;

public class KeySymsTests
{
    [Fact]
    public void TheDefaultHotkeyIsCtrlAltSpace()
    {
        var chord = Hotkeys.Parse(Hotkeys.LinuxDefault) ?? throw new InvalidOperationException("default does not parse");

        Assert.Equal(KeySyms.ControlMask | KeySyms.Mod1Mask, KeySyms.Mask(chord.Modifiers));
        Assert.Equal("space", KeySyms.Name(chord.Key));
    }

    [Fact]
    public void AllFourModifiersMapToTheirMasks() =>
        Assert.Equal(
            KeySyms.ControlMask | KeySyms.Mod1Mask | KeySyms.ShiftMask | KeySyms.Mod4Mask,
            KeySyms.Mask(Modifiers.Ctrl | Modifiers.Alt | Modifiers.Shift | Modifiers.Super));

    [Fact]
    public void NoModifiersIsMaskZero() => Assert.Equal(0u, KeySyms.Mask(Modifiers.None));

    [Fact]
    public void LockVariantsCoverNumLockAndCapsLock() =>
        Assert.Equal(
            [0x4u, 0x4u | 0x2, 0x4u | 0x10, 0x4u | 0x2 | 0x10],
            KeySyms.LockVariants(KeySyms.ControlMask));

    [Theory]
    [InlineData("SPACE", "space")]
    [InlineData("ENTER", "Return")]
    [InlineData("ESC", "Escape")]
    [InlineData("A", "a")]
    [InlineData("7", "7")]
    [InlineData("F5", "F5")]
    [InlineData("F12", "F12")]
    [InlineData(",", "comma")]
    [InlineData("PAGEUP", "Prior")]
    public void KeyNamesAreXlibsKeysymNames(string key, string name) => Assert.Equal(name, KeySyms.Name(key));
}
