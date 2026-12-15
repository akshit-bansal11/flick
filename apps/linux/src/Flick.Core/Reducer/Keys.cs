namespace Flick;

/// <summary>
/// A key press as the pure reducer sees it. <see cref="Key"/> is a normalized name: a single uppercase character, or one of
/// <c>Enter</c>, <c>Esc</c>, <c>Tab</c>, <c>Up</c>, <c>Down</c>, <c>Left</c>, <c>Right</c>, <c>Backspace</c>, <c>Delete</c>, <c>Space</c>, <c>F1</c> to <c>F12</c>.
/// </summary>
internal sealed record KeyInput(string Key, bool Ctrl = false, bool Alt = false, bool Shift = false)
{
    /// <summary>The normalized chord, modifiers in the order Ctrl, Alt, Shift, then the key: <c>Ctrl+Shift+C</c>.</summary>
    public string Chord => (Ctrl ? "Ctrl+" : string.Empty) + (Alt ? "Alt+" : string.Empty) + (Shift ? "Shift+" : string.Empty) + Key;

    private static readonly HashSet<string> KeyNames = new(StringComparer.Ordinal)
    {
        "Enter", "Esc", "Tab", "Up", "Down", "Left", "Right", "Backspace", "Delete", "Space", ",", "/",
        "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
        "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "N", "O", "P", "Q", "R", "S", "T", "U", "V", "W", "X", "Y", "Z",
        "0", "1", "2", "3", "4", "5", "6", "7", "8", "9",
    };

    /// <summary>The key press that <paramref name="chord"/> names, or null when it is not a normalized chord (modifiers in the order Ctrl, Alt, Shift; a key the bar can receive).</summary>
    public static KeyInput? Parse(string chord)
    {
        bool ctrl = false, alt = false, shift = false;
        var rest = chord;
        while (true)
        {
            if (rest.StartsWith("Ctrl+", StringComparison.Ordinal) && rest.Length > 5)
            {
                (ctrl, rest) = (true, rest[5..]);
            }
            else if (rest.StartsWith("Alt+", StringComparison.Ordinal) && rest.Length > 4)
            {
                (alt, rest) = (true, rest[4..]);
            }
            else if (rest.StartsWith("Shift+", StringComparison.Ordinal) && rest.Length > 6)
            {
                (shift, rest) = (true, rest[6..]);
            }
            else
            {
                break;
            }
        }

        var input = new KeyInput(rest, ctrl, alt, shift);
        return KeyNames.Contains(rest) && input.Chord == chord ? input : null;
    }
}

/// <summary>A runtime fact a shortcut can depend on; the footer hides the hint without it.</summary>
internal enum Condition
{
    /// <summary>After arrowing to a process.</summary>
    ArmedProcess,

    /// <summary>The result has a value.</summary>
    CopyValue,

    /// <summary>Text is attached.</summary>
    Attachment,

    /// <summary>An answer is shown.</summary>
    Answer,

    /// <summary>The result is a file or folder.</summary>
    PathItem,

    /// <summary>The result has a location.</summary>
    Revealable,

    /// <summary>The result is an app, file or folder.</summary>
    Pinnable,

    /// <summary>The result is a window.</summary>
    WindowRow,

    /// <summary>After arrowing to a clip.</summary>
    ArmedClip,
}

/// <summary>One entry of the shortcut table.</summary>
/// <param name="Id">Id the reducer switches on.</param>
/// <param name="Keys">Normalized chord; the user's own when the entry is rebindable and the config sets one.</param>
/// <param name="Label">Label for the shortcut sheet.</param>
/// <param name="Scopes"><c>launcher</c> (every mode), <c>none</c> (the all tab) or a mode id.</param>
/// <param name="When">Fact that must hold for the footer to show the hint.</param>
/// <param name="Foot">Short footer label; null means the footer does not show it.</param>
internal sealed record Shortcut(string Id, string Keys, string Label, IReadOnlyList<string> Scopes, Condition? When = null, string? Foot = null);

/// <summary>
/// The shortcut table, the Windows one of <c>apps/desktop/src/shortcuts.ts</c> with Ctrl for the modifier, without Run as admin and without
/// the theme-slot entry (the theme quick pick comes with the Commands milestone). Reducer, footer and sheet read it; no chord string lives
/// anywhere else.
/// </summary>
internal static class Shortcuts
{
    private static readonly string[] ListScopes = ["none", "find", "commands", "calc"];
    private static readonly string[] Launcher = ["launcher"];

    /// <summary>The ids the user may rebind (Settings > Models > Ask keys): the next model, the next effort and the previous mode tab.</summary>
    public static IReadOnlyList<string> Rebindable { get; } = ["model", "effort", "tabPrev"];

    /// <summary>The shortcut table with the user's key overrides applied, in sheet order.</summary>
    public static IReadOnlyList<Shortcut> Table => Volatile.Read(ref resolved);

    /// <summary>The entries of the built-in table with <paramref name="overrides"/> (id to chord) applied; ids that are not rebindable and empty chords are ignored.</summary>
    public static IReadOnlyList<Shortcut> Resolve(IReadOnlyDictionary<string, string> overrides) =>
    [
        .. Defaults.Select(s => Rebindable.Contains(s.Id) && overrides.TryGetValue(s.Id, out var chord) && chord.Length > 0 ? s with { Keys = chord } : s),
    ];

    /// <summary>Replaces the user's key overrides (<c>[keys]</c> in the config).</summary>
    public static void SetBindings(IReadOnlyDictionary<string, string> overrides) => Volatile.Write(ref resolved, Resolve(overrides));

    /// <summary>The chord now bound to <paramref name="id"/>; null for an unknown id.</summary>
    public static string? KeysOf(string id) => Table.FirstOrDefault(s => s.Id == id)?.Keys;

    /// <summary>The built-in chord of <paramref name="id"/>, whatever the user has set; null for an unknown id.</summary>
    public static string? DefaultKeys(string id) => Defaults.FirstOrDefault(s => s.Id == id)?.Keys;

    /// <summary>Every built-in entry, in sheet order.</summary>
    private static readonly Shortcut[] Defaults =
    [
        new("kill", "Delete", "End process", ["none", "commands"], Condition.ArmedProcess, "kill"),
        new("open", "Enter", "Open", ListScopes, null, "open"),
        new("location", "Ctrl+Enter", "Show location", ["none", "find"], Condition.Revealable, "location"),
        new("copyPath", "Ctrl+Shift+C", "Copy path", ["find"], Condition.PathItem, "copy path"),
        new("ask", "Enter", "Ask", ["query"], null, "ask"),
        new("copyAnswer", "Ctrl+Shift+C", "Copy answer", ["query"], Condition.Answer, "copy answer"),
        new("focus", "Enter", "Focus window", ["windows"], null, "focus"),
        new("closeWindow", "Ctrl+W", "Close window", ["windows"], Condition.WindowRow, "close"),
        new("paste", "Enter", "Paste", ["snippets", "clipboard", "emoji"], null, "paste"),
        new("forgetClip", "Delete", "Remove from history", ["clipboard"], Condition.ArmedClip, "remove"),
        new("translate", "Enter", "Translate", ["translate"], null, "translate"),
        new("copyAlt", "Ctrl+Shift+C", "Copy without pasting", ["clipboard", "emoji", "snippets", "translate"], Condition.CopyValue, "copy"),
        new("model", "Ctrl+T", "Next model", ["query"], null, "model"),
        new("effort", "Shift+Tab", "Next effort", ["query"], null, "effort"),
        new("removeAttachment", "Ctrl+Shift+X", "Remove attached text", ["query"], Condition.Attachment, "remove text"),
        new("up", "Up", "Previous result", Launcher),
        new("down", "Down", "Next result", Launcher),
        .. ModeTable.All.Select((mode, offset) => new Shortcut($"go:{GoId(mode)}", $"Ctrl+{offset + 1}", $"Go to {mode.Label()}", Launcher)),
        new("tabNext", "Ctrl+Tab", "Next mode tab", Launcher),
        new("tabPrev", "Ctrl+Shift+Tab", "Previous mode tab", Launcher),
        new("leave", "Backspace", "Leave mode (empty input)", Launcher),
        new("back", "Esc", "Close, clear or hide", Launcher),
        new("pin", "Ctrl+P", "Pin or unpin", ["none", "find"], Condition.Pinnable, "pin"),
        new("openSettings", "Ctrl+,", "Open Settings", Launcher),
        new("sheet", "F1", "Shortcut list", Launcher, null, "shortcuts"),
        new("sheetAlt", "Ctrl+/", "Shortcut list", Launcher),
    ];

    // The table with the user's overrides applied; swapped whole, so a reader never sees half of one.
    private static IReadOnlyList<Shortcut> resolved = Defaults;

    /// <summary>The id of a mode as scopes and shortcut ids write it: its name in lower case.</summary>
    public static string GoId(Mode mode) => mode.ToString().ToLowerInvariant();

    /// <summary>Entries declared for exactly this scope.</summary>
    public static IEnumerable<Shortcut> InScope(string scope) => Table.Where(s => s.Scopes.Contains(scope));

    /// <summary>The id of the shortcut a key press triggers in a mode (mode entries first, then launcher-wide); null mode is the all tab.</summary>
    public static string? IdFor(Mode? mode, KeyInput key)
    {
        var chord = key.Chord;
        foreach (var scope in new[] { mode is { } m ? GoId(m) : "none", "launcher" })
        {
            if (InScope(scope).FirstOrDefault(s => s.Keys == chord) is { } hit)
            {
                return hit.Id;
            }
        }

        return null;
    }
}
