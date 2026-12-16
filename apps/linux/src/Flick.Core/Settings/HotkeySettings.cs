using Tomlyn.Model;

namespace Flick;

/// <summary>One global hotkey the Settings window edits.</summary>
/// <param name="Id"><c>hotkey</c>, <c>explain_hotkey</c> or a <c>[features.snip]</c> hotkey key.</param>
/// <param name="Label">What it does, for a clash message.</param>
/// <param name="Accelerator">The accelerator; empty when unset.</param>
internal sealed record HotkeyBinding(string Id, string Label, string Accelerator);

/// <summary>
/// The checks a recorded hotkey goes through before it is saved (<c>hotkeyRules.ts</c> and <c>check_clashes</c> on Windows), with the
/// shortcuts Linux desktops keep for themselves. Clashes come from <see cref="Hotkeys.Conflicts"/>.
/// </summary>
internal static class HotkeySettings
{
    /// <summary>A combination without a modifier.</summary>
    public const string NoModifier = "Add Ctrl, Alt, Shift or Super.";

    /// <summary>A combination the desktop handles before any app.</summary>
    public const string Reserved = "Your desktop keeps this shortcut.";

    /// <summary>The launcher hotkey's id.</summary>
    public const string Launcher = "hotkey";

    /// <summary>The Explain this hotkey's id.</summary>
    public const string Explain = "explain_hotkey";

    // Switch windows, close a window, the log-out dialog, lock the screen.
    private static readonly string[] ReservedCombos = ["Alt+Tab", "Alt+F4", "Ctrl+Alt+Delete", "Super+L"];

    /// <summary>The bindings <paramref name="config"/> holds: the launcher, Explain this and the hotkeys of the Snip functions Linux has.</summary>
    public static IReadOnlyList<HotkeyBinding> Bindings(AppConfig config)
    {
        var snip = SnipOptions.From(config.Features.TryGetValue("snip", out var table) ? table : new TomlTable());
        List<HotkeyBinding> all =
        [
            new(Launcher, "the launcher", config.General.Hotkey),
            new(Explain, "Explain this", config.General.ExplainHotkey),
        ];
        all.AddRange(SnipFeature.Linux.Select(fn => new HotkeyBinding(SnipKey(fn), "Snip " + fn.Label(), snip.Hotkey(fn))));

        return all;
    }

    /// <summary>Why <paramref name="combo"/> cannot be bound to <paramref name="id"/>, or null when it may be tried. A clash names the binding it hits.</summary>
    public static string? Validate(string combo, string id, AppConfig config)
    {
        if (Hotkeys.Parse(combo) is not { } chord || chord.Modifiers == Modifiers.None)
        {
            return NoModifier;
        }

        var normal = Hotkeys.Normalize(combo);
        if (ReservedCombos.Any(reserved => Hotkeys.Normalize(reserved) == normal))
        {
            return Reserved;
        }

        var bindings = Bindings(config);
        var clash = Hotkeys.Conflicts([.. bindings.Select(b => (b.Id, b.Id == id ? combo : b.Accelerator))])
            .FirstOrDefault(c => c.First == id || c.Second == id);
        if (clash is null)
        {
            return null;
        }

        var other = clash.First == id ? clash.Second : clash.First;
        return $"This shortcut is used for {bindings.First(b => b.Id == other).Label}.";
    }

    /// <summary>Stores <paramref name="combo"/> as binding <paramref name="id"/>. Snip hotkeys may be cleared with an empty combo; the others may not.</summary>
    public static void Set(string combo, string id, AppConfig config)
    {
        var clearing = combo.Length == 0 && id is not (Launcher or Explain);
        if (!clearing && Validate(combo, id, config) is { } why)
        {
            throw FeatureException.Other(why);
        }

        switch (id)
        {
            case Launcher:
                config.General.Hotkey = combo;
                break;
            case Explain:
                config.General.ExplainHotkey = combo;
                break;
            default:
                if (!SnipFeature.Linux.Any(fn => SnipKey(fn) == id))
                {
                    throw FeatureException.Other("no such hotkey");
                }

                var table = config.Features.TryGetValue("snip", out var existing) ? existing : new TomlTable();
                table[id] = combo;
                config.Features["snip"] = table;
                break;
        }
    }

    /// <summary>The <c>[features.snip]</c> key of <paramref name="fn"/>'s hotkey, such as <c>shot_hotkey</c>.</summary>
    public static string SnipKey(SnipFn fn) => fn.Id() + "_hotkey";

    /// <summary>The combo a key press spells (<c>Ctrl+Alt+K</c>), or null for Escape, which cancels recording.</summary>
    public static string? Combo(KeyInput key) => key.Key == "Esc" ? null : key.Chord;

    /// <summary>The combo as people read it: <c>Ctrl+Alt+Space</c>, not <c>Ctrl+Alt+SPACE</c>. Text that does not parse is returned as it is.</summary>
    public static string Display(string combo)
    {
        if (Hotkeys.Parse(combo) is not { } chord)
        {
            return combo;
        }

        var key = chord.Key.Length > 1 ? chord.Key[..1] + chord.Key[1..].ToLowerInvariant() : chord.Key;
        return Hotkeys.Normalize(combo) is { } normal ? normal[..^chord.Key.Length] + key : combo;
    }
}
