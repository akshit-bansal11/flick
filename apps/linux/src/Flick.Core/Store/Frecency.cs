namespace Flick;

/// <summary>
/// Frecency maths, the numbers of <c>crates/features/src/frecency/mod.rs</c>. The store keeps one aggregate score per item as of its last
/// use, where each launch adds 1 and older launches decay by <c>0.5^(age / half-life)</c>. The ranking boost is that aggregate, decayed
/// to now, squashed into a bounded nudge <c>FrecencyMax * s / (s + Soft)</c>; a remembered choice for the typed prefix adds
/// <see cref="PrefixBoost"/>, which beats any frecency nudge.
/// </summary>
internal static class Frecency
{
    /// <summary>Largest frecency boost, added to a 0..1 match score.</summary>
    public const float FrecencyMax = 0.6f;

    /// <summary>Boost for the remembered choice of the typed prefix.</summary>
    public const float PrefixBoost = 2.0f;

    /// <summary>Aggregate score at which the boost reaches half of <see cref="FrecencyMax"/>.</summary>
    public const double Soft = 3.0;

    /// <summary>Milliseconds in a day.</summary>
    public const double MsPerDay = 86_400_000.0;

    /// <summary>The half-life the store starts with, in days.</summary>
    public const int DefaultHalfLifeDays = 7;

    private static readonly string[] PrivateSources = ["windows", "snippets", "clipboard", "emoji", "devutils", "translate"];

    /// <summary>Sources whose picks are never recorded: their rows or text are private or ephemeral.</summary>
    public static bool IsPrivateSource(string source) => PrivateSources.Contains(source, StringComparer.Ordinal);

    /// <summary><paramref name="score"/> decayed from <paramref name="lastMs"/> to <paramref name="nowMs"/> with the given half-life (at least one day).</summary>
    public static double Decayed(double score, long lastMs, long nowMs, double halfLifeDays)
    {
        var age = Math.Max(nowMs - lastMs, 0) / MsPerDay;
        return score * Math.Pow(0.5, age / Math.Max(halfLifeDays, 1.0));
    }

    /// <summary>The bounded boost for a decayed aggregate <paramref name="s"/>: 0 up to <see cref="FrecencyMax"/>.</summary>
    public static float Squash(double s) => FrecencyMax * (float)(s / (s + Soft));

    /// <summary>
    /// The ranking boost for an item with the stored aggregate (<paramref name="score"/>, <paramref name="lastMs"/>), or none when
    /// <paramref name="score"/> is null, plus <see cref="PrefixBoost"/> when the typed prefix is the remembered choice for it.
    /// </summary>
    public static float Boost(double? score, long lastMs, long nowMs, double halfLifeDays, bool prefixChoice)
    {
        var boost = score is { } s ? Squash(Decayed(s, lastMs, nowMs, halfLifeDays)) : 0f;
        return prefixChoice ? boost + PrefixBoost : boost;
    }

    /// <summary>The aggregate after one more launch at <paramref name="nowMs"/>: the old one decayed to now, plus 1.</summary>
    public static double AfterLaunch(double? score, long lastMs, long nowMs, double halfLifeDays) =>
        (score is { } s ? Decayed(s, lastMs, nowMs, halfLifeDays) : 0.0) + 1.0;
}
