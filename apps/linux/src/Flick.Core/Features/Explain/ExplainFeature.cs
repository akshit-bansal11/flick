namespace Flick;

/// <summary>
/// Text captured by Explain this, shown in Ask before anything is sent (<c>Captured</c> in <c>crates/features/src/explain.rs</c>).
/// </summary>
/// <param name="Preview">The text the user sees, at most <see cref="ExplainFeature.PreviewChars"/> characters; empty when blocked.</param>
/// <param name="Length">Length of the whole selection in characters.</param>
/// <param name="SourceApp">Name of the app the text came from; empty when unknown.</param>
/// <param name="Blocked">True when the text must not be sent.</param>
/// <param name="Reason">Why it is blocked.</param>
internal sealed record ExplainCapture(string Preview, int Length, string SourceApp, bool Blocked, string? Reason)
{
    /// <summary>A snip sent with the question (Ask about this snip); then <see cref="SourceApp"/> names it and <see cref="Preview"/> is empty.</summary>
    public PngImage? Image { get; init; }
}

/// <summary>
/// Explain this (<c>explain.rs</c>): a second hotkey reads the selected text and opens Ask with it attached. The feature holds no rows;
/// it gates the hotkey (the shell acts on it only while this runs) and analyses the capture so it is shown before anything is sent.
/// Secret-looking text is blocked and never put in the preview.
/// </summary>
/// <param name="availability">Whether this session can read the selection; Wayland cannot.</param>
internal sealed class ExplainFeature(Availability availability) : IFeature
{
    /// <summary>Characters of the captured text shown in the preview (and sent, if the user presses Enter).</summary>
    public const int PreviewChars = 2000;

    /// <summary>Why Explain this is not available on Wayland.</summary>
    public const string WaylandReason = "Explain this cannot read selected text on Wayland";

    /// <summary>The blocked text's reason.</summary>
    public const string SecretReason = "The text looks like a secret or API key, so it was not captured.";

    /// <inheritdoc />
    public string Id => "explain";

    /// <inheritdoc />
    public string Title => "Explain this";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "A second hotkey sends the selected text to Ask (`?`). You see it before anything is sent.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <inheritdoc />
    public Availability Availability => availability;

    /// <summary>The capture to show for <paramref name="text"/> (null when nothing was selected). The secret check runs on the whole selection.</summary>
    public static ExplainCapture Analyze(string? text, string sourceApp)
    {
        text ??= string.Empty;
        var secret = SecretDetector.Find(text) is not null;
        var length = text.EnumerateRunes().Count();
        var preview = secret ? string.Empty : string.Concat(text.EnumerateRunes().Take(PreviewChars).Select(rune => rune.ToString()));
        return new ExplainCapture(preview, length, sourceApp, secret, secret ? SecretReason : null);
    }

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
    }

    /// <inheritdoc />
    public void Stop()
    {
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input) => [];

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken) => throw FeatureException.Other("unsupported action");
}
