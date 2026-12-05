namespace Flick;

/// <summary>A prefix mode of the bar: the character that enters it and its label.</summary>
internal sealed record ModeDef(string Prefix, string Label);

/// <summary>
/// The four prefix modes of the bar, in hint order (<c>MODES</c> in <c>apps/desktop/src/launcher/reducer.ts</c>). The reducer
/// (milestone 2.4) takes this list over with the rest of the mode logic.
/// </summary>
internal static class Modes
{
    /// <summary>Open (<c>/</c>), Commands (<c>&gt;</c>), Calc (<c>=</c>) and Ask (<c>?</c>).</summary>
    public static IReadOnlyList<ModeDef> All { get; } =
    [
        new("/", "Open"),
        new(">", "Commands"),
        new("=", "Calc"),
        new("?", "Ask"),
    ];

    /// <summary>The input placeholder with no mode entered: <c>Search apps and commands, or type / &gt; = ?</c>.</summary>
    public static string Placeholder { get; } = "Search apps and commands, or type " + string.Join(' ', All.Select(m => m.Prefix));
}
