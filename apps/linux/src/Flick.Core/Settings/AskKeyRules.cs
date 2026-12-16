namespace Flick;

/// <summary>The Ask keys Settings lets the user rebind and what a new chord must satisfy (<c>validateBinding</c> in <c>shortcuts.ts</c>).</summary>
internal static class AskKeyRules
{
    /// <summary>Chords a text box or the window system already uses: no entry may take one.</summary>
    public static readonly IReadOnlyList<string> Reserved =
    [
        "Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Z", "Ctrl+Y", "Ctrl+Shift+Z",
        "Ctrl+Backspace", "Ctrl+Delete", "Ctrl+Left", "Ctrl+Right", "Ctrl+Shift+Left", "Ctrl+Shift+Right",
        "Shift+Left", "Shift+Right", "Shift+Up", "Shift+Down", "Shift+Delete", "Alt+Backspace",
        "Alt+F4", "Alt+Tab", "Alt+Esc", "Ctrl+Alt+Delete",
    ];

    /// <summary>The rows of the Ask keys section, in order: the shortcut id and the label Settings shows.</summary>
    public static IReadOnlyList<(string Id, string Label)> Rows { get; } =
    [
        ("model", "Next model"),
        ("effort", "Next effort"),
        ("tabPrev", "Previous mode tab"),
    ];

    /// <summary>The plain-words reason <paramref name="chord"/> cannot be bound to <paramref name="id"/>, or null when it can. <paramref name="table"/> is the table as it stands now.</summary>
    public static string? Validate(IReadOnlyList<Shortcut> table, string id, string chord)
    {
        if (table.FirstOrDefault(s => s.Id == id) is not { } own || !Shortcuts.Rebindable.Contains(id))
        {
            return "That key cannot be changed.";
        }

        if (chord.Length == 0)
        {
            return "Press a key combination.";
        }

        if (KeyInput.Parse(chord) is null)
        {
            return "That is not a valid key combination.";
        }

        if (Reserved.Contains(chord))
        {
            return "The window system or the text box already uses that combination.";
        }

        return table.FirstOrDefault(s => s.Id != id && s.Keys == chord && Overlap(own.Scopes, s.Scopes)) is { } clash
            ? $"That combination already does “{clash.Label}”."
            : null;
    }

    /// <summary>
    /// Binds <paramref name="chord"/> to <paramref name="id"/> in <paramref name="config"/> (<c>[keys]</c>); an empty chord resets the key to its default.
    /// A chord <see cref="Validate"/> refuses is a <see cref="FeatureException"/> with its plain-words reason.
    /// </summary>
    public static void Set(AppConfig config, string id, string chord)
    {
        if (chord.Length == 0)
        {
            config.Keys.Remove(id);
            return;
        }

        if (Validate(Shortcuts.Resolve(config.Keys), id, chord) is { } reason)
        {
            throw FeatureException.Other(reason);
        }

        config.Keys[id] = chord;
    }

    // A launcher-wide entry fires in every mode, so it meets any scope; otherwise two entries meet when they share one.
    private static bool Overlap(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.Contains("launcher") || b.Contains("launcher") || a.Any(x => b.Contains(x));
}
