namespace Flick;

/// <summary>
/// The Ask path (<c>commands/ask.rs</c> of the Windows app): refuses secret-looking text and an empty hub before any provider is
/// contacted, builds the request (the question, then the attached text), picks the chosen thinking mode and effort, and streams the
/// hub's events. Each ask is cancelled by its token. Only this sends user text, and only to the user's own enabled providers.
/// </summary>
/// <param name="config">The live config: the Ask switch, providers, the token cap and the thinking modes.</param>
/// <param name="hub">Builds the hub from the current providers; called once per ask, so a changed provider list applies at once.</param>
/// <param name="index">The model index; none (the default) is an empty one, so the thinking modes alone decide.</param>
internal sealed class AskService(Func<AppConfig> config, Func<ProvidersConfig, ProviderHub> hub, Func<ModelIndex>? index = null) : IDisposable
{
    /// <summary>The question sent when the user sends attached text without typing one.</summary>
    public const string DefaultQuestion = "Explain this";

    /// <summary>The error when the Ask mode is switched off.</summary>
    public const string ModeOff = "Ask is off. Turn it on in Settings, Prefixes.";

    private readonly Lock gate = new();
    private readonly Dictionary<int, CancellationTokenSource> asks = [];

    /// <summary>The error that refuses an ask before any provider is contacted, if any.</summary>
    public static HubEvent.Error? Refusal(string text, string? attachment, bool noProvider)
    {
        if (SecretDetector.Find(text) is not null || (attachment is not null && SecretDetector.Find(attachment) is not null))
        {
            return new HubEvent.Error("secret_blocked", "the text looks like a secret");
        }

        return noProvider ? new HubEvent.Error("no_provider", "no provider is enabled") : null;
    }

    /// <summary>One user turn: the question, then a blank line and the attached text when there is any, and the snipped image when given.</summary>
    public static ChatRequest Request(string text, string? attachment, string? effort, int maxTokens, PngImage? image = null) =>
        new([new ChatMessage(ChatRole.User, string.IsNullOrEmpty(attachment) ? text : $"{text}\n\n{attachment}", image is null ? [] : [image])], effort, maxTokens);

    /// <summary>The effort to send: <paramref name="effort"/> as a level, only if the chosen mode (else the first) lists it; null is auto.</summary>
    public static string? EffortToSend(IReadOnlyList<ThinkingMode> modes, string? thinkingMode, string? effort) =>
        effort is not null && ProviderRules.ParseEffort(effort) is { } level && Thinking.Pick(modes, thinkingMode) is { } mode && mode.Efforts.Contains(level)
            ? level
            : null;

    /// <summary>
    /// Streams the answer to <paramref name="text"/> under <paramref name="token"/> through <paramref name="emit"/>, until it ends, fails,
    /// <see cref="Cancel"/> is called for the token, or <paramref name="stop"/> fires. After a cancel nothing more is emitted.
    /// </summary>
    public async Task Ask(int token, string text, string? attachment, string? effort, string? thinkingMode, Action<HubEvent> emit, CancellationToken stop, PngImage? image = null)
    {
        var current = config();
        if (!current.Modes.Query.Enabled)
        {
            emit(new HubEvent.Error("mode_disabled", ModeOff));
            return;
        }

        var providers = hub(current.Providers);
        if (Refusal(text, attachment, providers.IsEmpty) is { } refused)
        {
            emit(refused);
            return;
        }

        var models = index?.Invoke() ?? ModelIndex.Empty;
        var modes = Thinking.Modes(current, models);
        var route = ModelRoute.For(current, models, ModelRole.Ask, thinkingMode);

        // Without an indexed model the bar's own choice still goes first (the plain order behind it), as before models were indexed.
        var legacy = route is ModelRoute.None && thinkingMode is not null && modes.FirstOrDefault(m => m.Id == thinkingMode) is { } mode ? providers.WithModel(mode.ProviderId, mode.Model) : null;
        var request = Request(text, attachment, EffortToSend(modes, route.Id ?? thinkingMode, effort), (int)Math.Min(current.Modes.Query.MaxTokens, int.MaxValue), image);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop);
        lock (gate)
        {
            if (asks.Remove(token, out var stale))
            {
                stale.Cancel();
            }

            asks[token] = cancel;
        }

        try
        {
            void Emit(HubEvent ev)
            {
                if (!cancel.IsCancellationRequested)
                {
                    emit(ev);
                }
            }

            await (legacy is null
                ? providers.AskAlong(route, request, Emit, cancel.Token)
                : providers.Ask(request, legacy, Emit, cancel.Token)).ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
            {
                if (asks.TryGetValue(token, out var held) && held == cancel)
                {
                    asks.Remove(token);
                }
            }
        }
    }

    /// <summary>Cancels the ask with <paramref name="token"/>; an unknown token does nothing.</summary>
    public void Cancel(int token)
    {
        lock (gate)
        {
            if (asks.TryGetValue(token, out var running))
            {
                running.Cancel();
            }
        }
    }

    /// <summary>Cancels every ask in flight.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            foreach (var running in asks.Values)
            {
                running.Cancel();
            }

            asks.Clear();
        }
    }
}
