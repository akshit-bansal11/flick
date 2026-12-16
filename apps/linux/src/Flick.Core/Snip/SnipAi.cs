using System.Text;

namespace Flick;

/// <summary>
/// What a Snip AI function shows: the original next to the model's answer (<c>AiResult</c> of <c>snip_ai.rs</c>).
/// </summary>
/// <param name="Original">The text read from the area (Text to AI); empty otherwise.</param>
/// <param name="Thumbnail">A PNG of the area, at most <see cref="SnipAi.ThumbEdge"/> pixels long (Screenshot to AI); null otherwise.</param>
/// <param name="Result">The model's answer: untrusted text, shown and copied, never acted on.</param>
/// <param name="Provider">The provider that answered.</param>
/// <param name="Model">The model that answered; empty after a fallback.</param>
/// <param name="Auto">True when the model was the cheapest capable one, false for the user's pick.</param>
internal sealed record SnipAiResult(string Original, byte[]? Thumbnail, string Result, string Provider, string Model, bool Auto)
{
    /// <summary>The disclosure under the answer (UX-09): AI generated, the provider and the model.</summary>
    public string Disclosure => Model.Length == 0 ? "AI generated · " + Provider : "AI generated · " + Provider + " · " + Model;
}

/// <summary>The pure parts of Text to AI and Screenshot to AI (<c>snip_ai.rs</c>): the request, the checks before it and the answer.</summary>
internal static class SnipAi
{
    /// <summary>The system prompt of every Snip AI request.</summary>
    public const string System = "Follow the instruction. Markdown is allowed.";

    /// <summary>Output token cap of a Snip AI request.</summary>
    public const int MaxTokens = 4096;

    /// <summary>Long edge of the card's thumbnail, in pixels.</summary>
    public const int ThumbEdge = 480;

    /// <summary>Text that looks like a secret is never sent (the card's copy).</summary>
    public static SnipError SecretBlocked { get; } = new("secret_blocked", "This text looks like a secret, so it was not sent. Snip a different area.");

    /// <summary>The image's text could not be read, so it was not checked for secrets; Send anyway sends it.</summary>
    public static SnipError Unchecked { get; } = new("unchecked", "The text in this area could not be read, so it was not checked for secrets. Send it only if it holds none.");

    /// <summary>The user stopped the request (Close while it worked).</summary>
    public static SnipError Stopped { get; } = new(SnipError.Cancelled.Code, "The request was stopped.");

    /// <summary>One user turn: <paramref name="prompt"/>, then the read text in a <c>&lt;snip&gt;</c> block, with the media as given.</summary>
    public static ChatRequest Request(string prompt, string? text, PngImage? image = null, VideoClip? video = null)
    {
        var content = text is null ? prompt : prompt + "\n\n<snip>\n" + text + "\n</snip>";
        var message = new ChatMessage(ChatRole.User, content, image is null ? [] : [image]) { Videos = video is null ? [] : [video] };
        return new ChatRequest([message], null, MaxTokens, System);
    }

    /// <summary>
    /// Why no request goes out on <paramref name="route"/> (<c>usable</c>): a role that sends an image or a video needs a model that reads
    /// it, so a route with no model is <c>no_model</c>; text goes to the providers in order. Null when it may be sent.
    /// </summary>
    public static SnipError? Usable(ModelRoute route, ModelRole role) => route is ModelRoute.None && role is ModelRole.SnipImage or ModelRole.SnipVideo
        ? SnipError.NoModel(role == ModelRole.SnipVideo ? "video" : "images")
        : null;

    /// <summary>The trimmed text read from the area in <paramref name="clean"/>, or why it must not be sent (<c>checked_text</c>).</summary>
    public static SnipError? CheckText(string text, out string clean)
    {
        clean = text.Trim();
        if (clean.Length == 0)
        {
            return SnipError.NoText;
        }

        return ExplainFeature.Analyze(clean, "snip").Blocked ? SecretBlocked : null;
    }

    /// <summary>
    /// Whether an image whose text read as <paramref name="read"/> may be sent (<c>image_gate</c>, after its black check): a secret never is;
    /// text that could not be read (null) is sent only with <paramref name="force"/>.
    /// </summary>
    public static SnipError? ImageGate(bool force, string? read) => read switch
    {
        not null when ExplainFeature.Analyze(read, "snip").Blocked => SecretBlocked,
        null when !force => Unchecked,
        _ => null,
    };

    /// <summary>
    /// The answer from one request's hub events (<c>collect</c>), built on <paramref name="seed"/> (the original), or why there is none. A
    /// stream with no <c>done</c> was stopped.
    /// </summary>
    public static SnipError? Collect(IReadOnlyList<HubEvent> events, SnipAiResult seed, out SnipAiResult? result)
    {
        result = null;
        var (provider, model, reply) = (string.Empty, string.Empty, new StringBuilder());
        string? lastReason = null;
        var done = false;
        foreach (var ev in events)
        {
            switch (ev)
            {
                case HubEvent.Started started:
                    (provider, model) = (started.Provider, started.Model);
                    break;
                case HubEvent.Fallback fallback:
                    (provider, model) = (fallback.To, string.Empty);
                    lastReason = fallback.Reason;
                    break;
                case HubEvent.Delta delta:
                    reply.Append(delta.Text);
                    break;
                case HubEvent.Done finished:
                    provider = finished.Provider;
                    done = true;
                    break;
                case HubEvent.Error error:
                    return SnipError.Hub(error.Code, error.Message, lastReason);
                default:
                    break;
            }
        }

        if (!done)
        {
            return Stopped;
        }

        result = seed with { Result = reply.ToString(), Provider = provider, Model = model };
        return null;
    }
}
