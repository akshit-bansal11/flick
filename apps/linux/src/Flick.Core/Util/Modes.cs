namespace Flick;

/// <summary>A prefix mode of the bar: the character that enters it and its label.</summary>
internal sealed record ModeDef(string Prefix, string Label);

/// <summary>The four prefix modes of the tab strip and the bar's hint, in hint order, with the prefixes in use now.</summary>
internal static class Modes
{
    /// <summary>Open, Commands, Calc and Ask, each with its current prefix.</summary>
    public static IReadOnlyList<ModeDef> All =>
        [.. new[] { Mode.Find, Mode.Commands, Mode.Calc, Mode.Query }.Select(m => new ModeDef(m.Prefix(), m.Label()))];
}
