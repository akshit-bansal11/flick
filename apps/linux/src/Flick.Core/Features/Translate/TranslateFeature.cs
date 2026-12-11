using System.Globalization;

namespace Flick;

/// <summary>
/// Translate (<c>?=</c>), as <c>crates/features/src/translate.rs</c>: typed text goes to the user's AI providers on Enter and comes back
/// as a natural and a literal translation. The feature holds no rows; it only gates the bar's translation, which runs while it is on.
/// </summary>
internal sealed class TranslateFeature : IFeature
{
    private volatile bool running;

    /// <inheritdoc />
    public string Id => "translate";

    /// <inheritdoc />
    public string Title => "Translate";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Type `?=` and some text, then press Enter to translate it with your AI provider. Nothing is sent while you type.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <summary>True between <see cref="Start"/> and <see cref="Stop"/>; the bar translates only then.</summary>
    public bool IsRunning => running;

    /// <inheritdoc />
    public void Start(FeatureCtx ctx) => running = true;

    /// <inheritdoc />
    public void Stop() => running = false;

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input) => [];

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken) => throw FeatureException.Other("unsupported action");
}

/// <summary>
/// The typed translation of the bar (<c>translate_text</c> of the Windows shell): the checks that run before any provider is looked at,
/// the request (the Snip prompt with the text in the user turn and no image), and the reply. The text is never logged.
/// </summary>
internal static class TextTranslate
{
    /// <summary>Longest text sent, in characters.</summary>
    public const int MaxChars = 4000;

    /// <summary>What the view says before the first Enter (<c>TRANSLATE_HINT</c>).</summary>
    public const string Hint = "Press Enter to translate. Nothing is sent while you type.";

    /// <summary>Translate is off.</summary>
    public static SnipError Disabled { get; } = new("mode_disabled", "Translate is off. Turn it on in Settings, Prefixes.");

    /// <summary>The trimmed text, or why it must not be sent: <c>empty</c>, <c>too_long</c> or <c>secret_blocked</c>. The message never quotes the text.</summary>
    public static SnipError? Check(string text, out string trimmed)
    {
        trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return new SnipError("empty", "Type some text to translate.");
        }

        if (trimmed.EnumerateRunes().Count() > MaxChars)
        {
            return new SnipError("too_long", string.Create(CultureInfo.InvariantCulture, $"The text is longer than {MaxChars:N0} characters. Translate a shorter part."));
        }

        return SecretDetector.Find(trimmed) is null ? null : new SnipError("secret_blocked", "The text looks like a secret or API key, so it was not sent.");
    }

    /// <summary>The request: the translation instructions into <paramref name="lang"/> as the system prompt and the text in one user turn.</summary>
    public static ChatRequest Request(string text, string lang) =>
        new([ChatMessage.User(SnipTranslate.Block(text))], null, SnipTranslate.MaxTokens, SnipTranslate.Instructions(lang));

    /// <summary>
    /// One typed translation, as <c>translate_text</c>: the text checks first (empty, too long, a secret), then the gate, and only then
    /// <paramref name="send"/> (the hub, which reports no provider as an error event). Returns the event for the reducer under
    /// <paramref name="token"/>. Throws <see cref="OperationCanceledException"/> when cancelled.
    /// </summary>
    public static async Task<LauncherEvent> Run(
        int token,
        string text,
        bool running,
        string target,
        Func<ChatRequest, Action<HubEvent>, CancellationToken, Task> send,
        CancellationToken cancellationToken)
    {
        var refused = Check(text, out var trimmed) ?? (running ? null : Disabled);
        if (refused is not null)
        {
            return new LauncherEvent.TranslateFailed(token, refused.Code, refused.Message);
        }

        var events = new List<HubEvent>();
        await send(Request(trimmed, target), ev =>
        {
            lock (events)
            {
                events.Add(ev);
            }
        }, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        lock (events)
        {
            var error = Finish(events, trimmed, target, out var result);
            return error is null && result is not null
                ? new LauncherEvent.Translated(token, result)
                : new LauncherEvent.TranslateFailed(token, (error ?? SnipError.Unknown).Code, (error ?? SnipError.Unknown).Message);
        }
    }

    /// <summary>The result of one request's hub events, or the error to show; offline is worded for typed text.</summary>
    public static SnipError? Finish(IReadOnlyList<HubEvent> events, string text, string target, out SnipTranslated? result)
    {
        var error = SnipTranslate.Finish(events, target, out result, text);
        return error?.Code == "offline" ? new SnipError("offline", "You're offline. The text was not sent.") : error;
    }
}
