using Avalonia.Input;
using Flick.Ui.Bar;

namespace Flick;

public class KeyMapTests
{
    [Theory]
    [InlineData(Key.A, KeyModifiers.None, "A")]
    [InlineData(Key.Z, KeyModifiers.Control, "Ctrl+Z")]
    [InlineData(Key.D3, KeyModifiers.Control, "Ctrl+3")]
    [InlineData(Key.Enter, KeyModifiers.Control, "Ctrl+Enter")]
    [InlineData(Key.Escape, KeyModifiers.None, "Esc")]
    [InlineData(Key.Back, KeyModifiers.None, "Backspace")]
    [InlineData(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+Tab")]
    [InlineData(Key.C, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+C")]
    [InlineData(Key.OemComma, KeyModifiers.Control, "Ctrl+,")]
    [InlineData(Key.OemQuestion, KeyModifiers.Control, "Ctrl+/")]
    [InlineData(Key.F1, KeyModifiers.None, "F1")]
    [InlineData(Key.F12, KeyModifiers.None, "F12")]
    public void KeysAreNamedAsTheShortcutTableWritesThem(Key key, KeyModifiers modifiers, string chord) =>
        Assert.Equal(chord, KeyMap.From(key, modifiers)?.Chord);

    [Fact]
    public void ModifiersAloneAreNoKey()
    {
        Assert.Null(KeyMap.From(Key.LeftCtrl, KeyModifiers.Control));
        Assert.Null(KeyMap.From(Key.LeftShift, KeyModifiers.Shift));
    }
}
