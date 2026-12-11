namespace Flick;

/// <summary>
/// Whether a feature works on this session. A feature that is not available stays visible in Settings with its reason and is
/// absent from the bar and the tabs.
/// </summary>
internal sealed record Availability(bool IsAvailable, string? Reason)
{
    /// <summary>The feature works.</summary>
    public static Availability Yes { get; } = new(true, null);

    /// <summary>The feature does not work here, for <paramref name="reason"/>, a sentence meant for the user.</summary>
    public static Availability No(string reason) => new(false, reason);
}
