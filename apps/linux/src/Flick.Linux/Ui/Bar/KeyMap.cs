using System.Globalization;
using Avalonia.Input;

namespace Flick.Ui.Bar;

/// <summary>Turns an Avalonia key press into the normalized <see cref="KeyInput"/> the reducer's shortcut table is written in.</summary>
internal static class KeyMap
{
    /// <summary>The key press as the reducer sees it, or null for a key the table has no name for (a modifier alone, a media key).</summary>
    public static KeyInput? From(Key key, KeyModifiers modifiers)
    {
        var name = Name(key);
        return name is null
            ? null
            : new KeyInput(name, modifiers.HasFlag(KeyModifiers.Control), modifiers.HasFlag(KeyModifiers.Alt), modifiers.HasFlag(KeyModifiers.Shift));
    }

    private static string? Name(Key key)
    {
        if (key is >= Key.A and <= Key.Z)
        {
            return new string((char)('A' + (key - Key.A)), 1);
        }

        if (key is >= Key.D0 and <= Key.D9)
        {
            return new string((char)('0' + (key - Key.D0)), 1);
        }

        if (key is >= Key.F1 and <= Key.F12)
        {
            return string.Create(CultureInfo.InvariantCulture, $"F{1 + (key - Key.F1)}");
        }

        return key switch
        {
            Key.Enter => "Enter",
            Key.Escape => "Esc",
            Key.Tab => "Tab",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            Key.Back => "Backspace",
            Key.Delete => "Delete",
            Key.Space => "Space",
            Key.OemComma => ",",
            Key.OemQuestion => "/",
            _ => null,
        };
    }
}
