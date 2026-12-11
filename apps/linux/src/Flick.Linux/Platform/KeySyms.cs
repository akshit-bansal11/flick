namespace Flick.Platform;

/// <summary>Pure mapping from a normalized accelerator (<see cref="Hotkeys.Normalize"/>) to X11 modifier masks and keysym names.</summary>
internal static class KeySyms
{
    /// <summary>X11's <c>ShiftMask</c>.</summary>
    public const uint ShiftMask = 0x1;

    /// <summary>X11's <c>LockMask</c> (Caps Lock).</summary>
    public const uint LockMask = 0x2;

    /// <summary>X11's <c>ControlMask</c>.</summary>
    public const uint ControlMask = 0x4;

    /// <summary>X11's <c>Mod1Mask</c>, Alt on every common keymap.</summary>
    public const uint Mod1Mask = 0x8;

    /// <summary>X11's <c>Mod2Mask</c>, Num Lock on every common keymap.</summary>
    public const uint Mod2Mask = 0x10;

    /// <summary>X11's <c>Mod4Mask</c>, Super on every common keymap.</summary>
    public const uint Mod4Mask = 0x40;

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["SPACE"] = "space",
        ["ENTER"] = "Return",
        ["RETURN"] = "Return",
        ["TAB"] = "Tab",
        ["ESC"] = "Escape",
        ["ESCAPE"] = "Escape",
        ["BACKSPACE"] = "BackSpace",
        ["DELETE"] = "Delete",
        ["INSERT"] = "Insert",
        ["HOME"] = "Home",
        ["END"] = "End",
        ["PAGEUP"] = "Prior",
        ["PAGEDOWN"] = "Next",
        ["UP"] = "Up",
        ["DOWN"] = "Down",
        ["LEFT"] = "Left",
        ["RIGHT"] = "Right",
        [","] = "comma",
        ["."] = "period",
        ["/"] = "slash",
        [";"] = "semicolon",
        ["-"] = "minus",
        ["="] = "equal",
        ["`"] = "grave",
        ["["] = "bracketleft",
        ["]"] = "bracketright",
        ["\\"] = "backslash",
        ["'"] = "apostrophe",
    };

    /// <summary>The modifier mask of <paramref name="modifiers"/>, without the lock bits.</summary>
    public static uint Mask(Modifiers modifiers) =>
        (modifiers.HasFlag(Modifiers.Ctrl) ? ControlMask : 0)
        | (modifiers.HasFlag(Modifiers.Alt) ? Mod1Mask : 0)
        | (modifiers.HasFlag(Modifiers.Shift) ? ShiftMask : 0)
        | (modifiers.HasFlag(Modifiers.Super) ? Mod4Mask : 0);

    /// <summary>
    /// The four masks a grab needs so the hotkey works whatever Num Lock and Caps Lock are doing: X11 treats each lock as part of the
    /// modifier state, so one grab covers one combination.
    /// </summary>
    public static IReadOnlyList<uint> LockVariants(uint mask) => [mask, mask | LockMask, mask | Mod2Mask, mask | LockMask | Mod2Mask];

    /// <summary>The keysym name Xlib's XStringToKeysym wants for a normalized (upper-case) key such as <c>SPACE</c>, <c>A</c> or <c>F5</c>.</summary>
    public static string Name(string key)
    {
        if (Names.TryGetValue(key, out var named))
        {
            return named;
        }

        // F1..F35 keep their capital F; one letter is lower-case; digits are their own name.
        if (key.Length >= 2 && key[0] == 'F' && key.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0)
        {
            return key;
        }

        return key.Length == 1 && char.IsAsciiLetter(key[0]) ? key.ToLowerInvariant() : key;
    }
}
