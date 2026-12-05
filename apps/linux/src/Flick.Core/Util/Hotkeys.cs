namespace Flick;

/// <summary>The modifier keys of an accelerator.</summary>
[Flags]
internal enum Modifiers
{
    /// <summary>No modifier.</summary>
    None = 0,

    /// <summary>Control.</summary>
    Ctrl = 1,

    /// <summary>Alt (Option).</summary>
    Alt = 2,

    /// <summary>Shift.</summary>
    Shift = 4,

    /// <summary>Super (Windows key, Meta).</summary>
    Super = 8,
}

/// <summary>A parsed accelerator: its modifiers and its key, the key upper-cased as <see cref="Hotkeys.Normalize"/> writes it.</summary>
internal sealed record Chord(Modifiers Modifiers, string Key);

/// <summary>A pair of bindings that share one accelerator.</summary>
internal sealed record HotkeyConflict(string First, string Second, string Accelerator);

/// <summary>Pure hotkey checks: one spelling per accelerator, and clashes between bindings. Port of <c>crates/launcher-core/src/hotkeys.rs</c>.</summary>
internal static class Hotkeys
{
    /// <summary>The Linux default hotkey: Windows' Alt+Space is the window menu on common Linux desktops.</summary>
    public const string LinuxDefault = "Ctrl+Alt+Space";

    private static readonly (string Name, Modifiers Value)[] Order =
    [
        ("Ctrl", Modifiers.Ctrl),
        ("Alt", Modifiers.Alt),
        ("Shift", Modifiers.Shift),
        ("Super", Modifiers.Super),
    ];

    private static readonly (string[] Names, Modifiers Value)[] Aliases =
    [
        (["ctrl", "control", "commandorcontrol", "cmdorctrl"], Modifiers.Ctrl),
        (["alt", "option"], Modifiers.Alt),
        (["shift"], Modifiers.Shift),
        (["super", "win", "meta", "cmd", "command"], Modifiers.Super),
    ];

    /// <summary>
    /// One spelling of <paramref name="accelerator"/>: case-insensitive, <c>Control</c> = <c>Ctrl</c>, <c>Win</c>/<c>Super</c>/<c>Meta</c> =
    /// <c>Super</c>, <c>Option</c> = <c>Alt</c>, modifiers ordered Ctrl, Alt, Shift, Super, key upper-cased. Null when empty or
    /// malformed (an empty part or an unknown modifier).
    /// </summary>
    public static string? Normalize(string accelerator) => Parse(accelerator) is { } chord ? Spell(chord) : null;

    /// <summary>The modifiers and key of <paramref name="accelerator"/>, or null when it is empty or malformed.</summary>
    public static Chord? Parse(string accelerator)
    {
        var parts = accelerator.Split('+').Select(p => p.Trim()).ToArray();
        var key = parts[^1];
        if (key.Length == 0)
        {
            return null;
        }

        var modifiers = Modifiers.None;
        foreach (var name in parts[..^1])
        {
            if (Modifier(name) is not { } value)
            {
                return null;
            }

            modifiers |= value;
        }

        return new Chord(modifiers, key.ToUpperInvariant());
    }

    /// <summary>Every pair of <c>(label, accelerator)</c> bindings that share one non-empty accelerator, in input order.</summary>
    public static IReadOnlyList<HotkeyConflict> Conflicts(IReadOnlyList<(string Label, string Accelerator)> bindings)
    {
        var normalized = bindings.Select(b => (b.Label, Accelerator: Normalize(b.Accelerator))).ToArray();
        var found = new List<HotkeyConflict>();
        for (var i = 0; i < normalized.Length; i++)
        {
            if (normalized[i].Accelerator is not { } first)
            {
                continue;
            }

            for (var j = i + 1; j < normalized.Length; j++)
            {
                if (string.Equals(normalized[j].Accelerator, first, StringComparison.Ordinal))
                {
                    found.Add(new HotkeyConflict(normalized[i].Label, normalized[j].Label, first));
                }
            }
        }

        return found;
    }

    private static string Spell(Chord chord)
    {
        var names = Order.Where(o => chord.Modifiers.HasFlag(o.Value)).Select(o => o.Name);
        return string.Join('+', names.Append(chord.Key));
    }

    private static Modifiers? Modifier(string name)
    {
        foreach (var (names, value) in Aliases)
        {
            if (names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            {
                return value;
            }
        }

        return null;
    }
}
