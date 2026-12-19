namespace Flick;

/// <summary>
/// The rules for the symbols that enter each mode (<c>crates/launcher-core/src/prefixes.rs</c>): one or two symbols, no letters, digits or
/// spaces, and no two modes sharing one. <c>[prefixes]</c> in the config holds only the changes. This is the one place the rules live.
/// </summary>
internal static class PrefixRules
{
    private const int MaxLength = 2;

    /// <summary>The config id of a mode: its name in lower case, as on Windows (<c>find</c>, <c>query</c>...).</summary>
    public static string IdOf(Mode mode) => mode.ToString().ToLowerInvariant();

    /// <summary>
    /// Checks a full set of overrides (mode id to prefix). Blank values and values equal to the default are dropped, so the result holds
    /// real changes only. A <see cref="FeatureException"/> with the reason in plain words when one is refused.
    /// </summary>
    public static SortedDictionary<string, string> Validate(IReadOnlyDictionary<string, string> overrides)
    {
        var changes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, raw) in overrides)
        {
            if (ModeTable.All.Cast<Mode?>().FirstOrDefault(m => IdOf(m!.Value) == id) is not { } mode)
            {
                throw FeatureException.Other("unknown mode");
            }

            var prefix = raw.Trim();
            if (prefix.Length == 0 || prefix == mode.DefaultPrefix())
            {
                continue;
            }

            if (!WellFormed(prefix))
            {
                throw FeatureException.Other("use one or two symbols, not letters, numbers or spaces");
            }

            changes[id] = prefix;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mode in ModeTable.All)
        {
            if (!seen.Add(changes.TryGetValue(IdOf(mode), out var own) ? own : mode.DefaultPrefix()))
            {
                throw FeatureException.Other("another mode already uses that prefix");
            }
        }

        return changes;
    }

    /// <summary>Load-time check of a hand-edited table: one bad entry puts every prefix back to its default.</summary>
    public static SortedDictionary<string, string> Sanitize(IReadOnlyDictionary<string, string> overrides)
    {
        try
        {
            return Validate(overrides);
        }
        catch (FeatureException)
        {
            return new SortedDictionary<string, string>(StringComparer.Ordinal);
        }
    }

    /// <summary>Sets <paramref name="mode"/>'s prefix in <paramref name="config"/>; blank puts the default back. Refused with a <see cref="FeatureException"/>.</summary>
    public static void Set(AppConfig config, Mode mode, string text)
    {
        var next = new Dictionary<string, string>(config.Prefixes, StringComparer.Ordinal) { [IdOf(mode)] = text };
        config.Prefixes = Validate(next);
    }

    // ASCII punctuation, plus the symbols other keyboard layouts have keys for (§, £, €).
    private static bool IsSymbol(char c) =>
        (char.IsAscii(c) && (char.IsPunctuation(c) || char.IsSymbol(c)))
        || c == '€'
        || (c is >= '\u00a1' and <= '\u00bf' && !char.IsLetter(c) && !char.IsNumber(c) && c != '\u00ad');

    private static bool WellFormed(string prefix) =>
        prefix.EnumerateRunes().Count() is >= 1 and <= MaxLength && prefix.All(IsSymbol);
}
