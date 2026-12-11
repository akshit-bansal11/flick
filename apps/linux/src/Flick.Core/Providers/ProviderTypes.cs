namespace Flick;

/// <summary>Chat role (<c>Role</c> in <c>crates/providers/src/types.rs</c>).</summary>
internal enum ChatRole
{
    /// <summary>System prompt.</summary>
    System,

    /// <summary>User turn.</summary>
    User,

    /// <summary>Assistant turn.</summary>
    Assistant,
}

/// <summary>A base64-encoded PNG. <see cref="ToString"/> prints the length only, never the data.</summary>
/// <param name="Base64">The PNG, base64.</param>
internal sealed record PngImage(string Base64)
{
    /// <summary>The length, never the data.</summary>
    public override string ToString() => $"PngImage({Base64.Length} bytes b64)";
}

/// <summary>One chat message.</summary>
/// <param name="Role">Who said it.</param>
/// <param name="Content">Message text.</param>
/// <param name="Images">Screenshots attached to this turn.</param>
internal sealed record ChatMessage(ChatRole Role, string Content, IReadOnlyList<PngImage> Images)
{
    /// <summary>A user turn with text only.</summary>
    public static ChatMessage User(string content) => new(ChatRole.User, content, []);
}

/// <summary>A completion request.</summary>
/// <param name="Messages">Conversation so far (no system prompt; the wire adds it).</param>
/// <param name="Effort">Reasoning effort; null is auto and the parameter is omitted.</param>
/// <param name="MaxTokens">Output token cap.</param>
/// <param name="System">System prompt; null is the default prompt.</param>
internal sealed record ChatRequest(IReadOnlyList<ChatMessage> Messages, string? Effort, int MaxTokens = 1024, string? System = null);

/// <summary>Wire protocol spoken by a provider.</summary>
internal enum WireKind
{
    /// <summary>OpenAI chat completions.</summary>
    OpenAi,

    /// <summary>Anthropic messages.</summary>
    Anthropic,
}

/// <summary>What one provider client is built from (<c>ProviderConfig</c> in <c>types.rs</c>).</summary>
/// <param name="Id">Stable id.</param>
/// <param name="Wire">Wire protocol.</param>
/// <param name="BaseUrl">API base, for example <c>https://api.openai.com/v1</c>.</param>
/// <param name="Model">Model name.</param>
/// <param name="KeyHost">Host the key was entered for; null when the provider has no key.</param>
/// <param name="SupportsEffort">Whether an effort level may be sent.</param>
internal sealed record ProviderSpec(string Id, WireKind Wire, Uri BaseUrl, string Model, string? KeyHost, bool SupportsEffort);

/// <summary>Token usage reported at the end of a stream.</summary>
/// <param name="PromptTokens">Prompt tokens.</param>
/// <param name="CompletionTokens">Completion tokens.</param>
internal readonly record struct ProviderUsage(uint PromptTokens, uint CompletionTokens);

/// <summary>One streamed item (<c>Delta</c> in <c>types.rs</c>).</summary>
internal abstract record ProviderDelta
{
    private ProviderDelta()
    {
    }

    /// <summary>Answer text.</summary>
    /// <param name="Value">The text chunk.</param>
    internal sealed record Text(string Value) : ProviderDelta;

    /// <summary>The model is reasoning (a marker, no text).</summary>
    internal sealed record Thinking : ProviderDelta;

    /// <summary>The stream finished.</summary>
    /// <param name="Usage">Token usage.</param>
    internal sealed record Done(ProviderUsage Usage) : ProviderDelta;
}

/// <summary>Which provider error this is (<c>ProviderError</c> in <c>crates/providers/src/error.rs</c>).</summary>
internal enum ProviderErrorKind
{
    /// <summary>The server answered non-2xx (body discarded).</summary>
    Status,

    /// <summary>Could not connect, or the connection broke.</summary>
    Network,

    /// <summary>Timed out waiting for a phase.</summary>
    Timeout,

    /// <summary>The reply could not be decoded.</summary>
    Decode,

    /// <summary>A key is required but none is stored.</summary>
    NoKey,

    /// <summary>The key is bound to another host than the request goes to.</summary>
    HostMismatch,

    /// <summary>A key would go over plain http to a host that is not this machine.</summary>
    InsecureUrl,
}

/// <summary>A provider failure. Messages are the Rust ones and never carry secrets, user text or response bodies.</summary>
internal sealed class ProviderException : Exception
{
    private ProviderException(ProviderErrorKind kind, string message, int code = 0)
        : base(message) => (Kind, Code) = (kind, code);

    /// <summary>Which error this is.</summary>
    public ProviderErrorKind Kind { get; }

    /// <summary>The HTTP status for <see cref="ProviderErrorKind.Status"/>, else 0.</summary>
    public int Code { get; }

    /// <summary>True for connect, timeout, 429 and 5xx failures: the hub tries the next provider.</summary>
    public bool IsFallbackWorthy => Kind is ProviderErrorKind.Network or ProviderErrorKind.Timeout
        || (Kind == ProviderErrorKind.Status && (Code == 429 || Code >= 500));

    /// <summary>A non-2xx answer.</summary>
    public static ProviderException Status(int code) => new(ProviderErrorKind.Status, $"server returned HTTP {code}", code);

    /// <summary>A transport failure, named by kind only (never the URL).</summary>
    public static ProviderException Network(string what) => new(ProviderErrorKind.Network, $"network error: {what}");

    /// <summary>Nothing came within the time allowed for <paramref name="phase"/>.</summary>
    public static ProviderException Timeout(string phase) => new(ProviderErrorKind.Timeout, $"timed out waiting for {phase}");

    /// <summary>The reply could not be read.</summary>
    public static ProviderException Decode(string what) => new(ProviderErrorKind.Decode, $"bad response: {what}");

    /// <summary>No key is stored for <paramref name="host"/>.</summary>
    public static ProviderException NoKey(string host) => new(ProviderErrorKind.NoKey, $"no key stored for {host}");

    /// <summary>The key is bound to <paramref name="bound"/> but the request goes to <paramref name="actual"/>.</summary>
    public static ProviderException HostMismatch(string bound, string actual) =>
        new(ProviderErrorKind.HostMismatch, $"key is bound to {bound}, request goes to {actual}");

    /// <summary>The key would go over plain http to <paramref name="host"/>.</summary>
    public static ProviderException InsecureUrl(string host) => new(ProviderErrorKind.InsecureUrl, $"refusing to send a key over insecure http to {host}");
}

/// <summary>Effort levels and the vision heuristic of <c>types.rs</c>.</summary>
internal static class ProviderRules
{
    /// <summary>Effort levels a request may carry, low to max.</summary>
    public static readonly string[] EffortLevels = ["low", "medium", "high", "xhigh", "max"];

    // Model-name fragments (lowercase) of OpenAI-compatible models known to accept images.
    private static readonly string[] VisionModels = ["gpt-4o", "gpt-4.1", "gpt-5", "o3", "o4", "vision", "-vl", "llava", "gemma3", "pixtral", "minicpm-v", "claude", "gemini"];

    /// <summary>The level for a stored effort value: the old <c>think</c> is <c>high</c>; <c>fast</c>, <c>auto</c>, empty and unknown values are null (the parameter is omitted).</summary>
    public static string? ParseEffort(string raw)
    {
        var trimmed = raw.Trim();
        return trimmed == "think" ? "high" : EffortLevels.FirstOrDefault(level => level == trimmed);
    }

    /// <summary>Whether <paramref name="model"/> on <paramref name="wire"/> is expected to accept images (a name heuristic, as on Windows).</summary>
    public static bool SupportsVision(WireKind wire, string model)
    {
        var lower = model.ToLowerInvariant();
        return wire == WireKind.Anthropic || VisionModels.Any(fragment => lower.Contains(fragment, StringComparison.Ordinal));
    }
}
