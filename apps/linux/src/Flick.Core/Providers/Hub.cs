namespace Flick;

/// <summary>Events of one ask (<c>HubEvent</c> in <c>crates/providers/src/hub.rs</c>).</summary>
internal abstract record HubEvent
{
    private HubEvent()
    {
    }

    /// <summary>The first provider was selected.</summary>
    internal sealed record Started(string Provider, string Model) : HubEvent;

    /// <summary>Moved on to the next provider before any text arrived. <paramref name="Reason"/> holds no secret or body.</summary>
    internal sealed record Fallback(string From, string To, string Reason) : HubEvent;

    /// <summary>The request carried images but this provider's model has no vision, so they were dropped.</summary>
    internal sealed record TextOnly(string Provider) : HubEvent;

    /// <summary>The model is reasoning.</summary>
    internal sealed record Thinking : HubEvent;

    /// <summary>Answer text.</summary>
    internal sealed record Delta(string Text) : HubEvent;

    /// <summary>Finished.</summary>
    internal sealed record Done(string Provider) : HubEvent;

    /// <summary>Failed for good. <paramref name="Message"/> holds no secret or body.</summary>
    internal sealed record Error(string Code, string Message) : HubEvent;
}

/// <summary>
/// The enabled providers in fallback order (<c>hub.rs</c>): the first gets the chosen effort and later ones auto; images are dropped for
/// a model without vision; a provider that fails before any text with a connect error, a timeout, 429 or 5xx hands over to the next; no
/// first delta within <see cref="FirstTokenTimeout"/> is a timeout; cancelling stops everything and emits nothing more.
/// </summary>
internal sealed class ProviderHub
{
    /// <summary>Longest wait for the first delta of a provider.</summary>
    public static readonly TimeSpan FirstTokenTimeout = TimeSpan.FromSeconds(10);

    private readonly IReadOnlyList<IChatProvider> providers;
    private readonly TimeSpan firstToken;
    private readonly Func<string, string, IChatProvider?>? rebuild;

    /// <summary>A hub over built providers, tried in the given order.</summary>
    public ProviderHub(IReadOnlyList<IChatProvider> providers, TimeSpan? firstToken = null)
        : this(providers, firstToken, null)
    {
    }

    private ProviderHub(IReadOnlyList<IChatProvider> providers, TimeSpan? firstToken, Func<string, string, IChatProvider?>? rebuild)
    {
        this.providers = providers;
        this.firstToken = firstToken ?? FirstTokenTimeout;
        this.rebuild = rebuild;
    }

    /// <summary>The first enabled provider, if any.</summary>
    public IChatProvider? First => providers.Count > 0 ? providers[0] : null;

    /// <summary>True when no provider is enabled.</summary>
    public bool IsEmpty => providers.Count == 0;

    /// <summary>The enabled providers of <paramref name="config"/> in its order; an entry that cannot be built (no valid base URL) is skipped.</summary>
    public static ProviderHub FromConfig(ProvidersConfig config, ISecretStore keys, HttpClient http)
    {
        IChatProvider? Build(string id, string? model) =>
            config.Entries.TryGetValue(id, out var entry) && entry.Enabled
            && (ProviderPresets.Find(id) ?? ProviderPresets.Find("custom")) is { } preset
            && Uri.TryCreate(entry.BaseUrl, UriKind.Absolute, out var baseUrl)
                ? new HttpChatProvider(new ProviderSpec(id, preset.Wire, baseUrl, model ?? entry.Model, entry.KeyHost, preset.SupportsEffort), keys, http)
                : null;

        List<IChatProvider> built = [];
        foreach (var id in config.Order)
        {
            if (Build(id, null) is { } provider)
            {
                built.Add(provider);
            }
        }

        return new ProviderHub(built, null, Build);
    }

    /// <summary>The enabled provider <paramref name="id"/> rebuilt with <paramref name="model"/>; null when it is off or cannot be built.</summary>
    public IChatProvider? WithModel(string id, string model) => rebuild?.Invoke(id, model);

    /// <summary>
    /// A client for provider <paramref name="id"/> as the config has it, on or off (a model list can be read before the provider is
    /// switched on); null when it has no valid base URL. A keyed provider's key host defaults to the preset's, as Windows does.
    /// </summary>
    public static HttpChatProvider? Create(AppConfig config, string id, ISecretStore keys, HttpClient http)
    {
        if (ProviderSettings.Entry(config, id) is not { } entry || (ProviderPresets.Find(id) ?? ProviderPresets.Find("custom")) is not { } preset)
        {
            return null;
        }

        var keyHost = entry.KeyHost ?? (preset.KeyRequired ? ProviderSettings.ExpectedHost(config, id) : null);
        return Uri.TryCreate(entry.BaseUrl, UriKind.Absolute, out var baseUrl)
            ? new HttpChatProvider(new ProviderSpec(id, preset.Wire, baseUrl, entry.Model, keyHost, preset.SupportsEffort), keys, http)
            : null;
    }

    /// <summary>Asks with fallback, reporting through <paramref name="emit"/>. <paramref name="first"/>, when not null, is tried before the rest (a hub provider with its id is dropped).</summary>
    public Task Ask(ChatRequest request, IChatProvider? first, Action<HubEvent> emit, CancellationToken cancellationToken) =>
        Run(first is null ? providers : [first, .. providers.Where(p => p.Spec.Id != first.Spec.Id)], request, emit, pinned: false, cancellationToken);

    /// <summary>
    /// Asks exactly <paramref name="provider"/>, with the request's effort: no fallback, images sent as given. Every failure, before or after
    /// text, ends with <c>provider_error</c> carrying the provider's own message; never <c>all_failed</c>.
    /// </summary>
    public Task AskPinned(ChatRequest request, IChatProvider provider, Action<HubEvent> emit, CancellationToken cancellationToken) =>
        Run([provider], request, emit, pinned: true, cancellationToken);

    /// <summary>Asks along <paramref name="route"/> (<c>ask_along</c>): a pinned model alone, an automatic one first, else the plain order. A route whose provider is no longer enabled falls back to the plain order.</summary>
    public Task AskAlong(ModelRoute route, ChatRequest request, Action<HubEvent> emit, CancellationToken cancellationToken) => route switch
    {
        ModelRoute.Pinned pinned when WithModel(pinned.Provider, pinned.Model) is { } provider => AskPinned(request, provider, emit, cancellationToken),
        ModelRoute.Auto auto => Ask(request, WithModel(auto.Provider, auto.Model), emit, cancellationToken),
        _ => Ask(request, null, emit, cancellationToken),
    };

    private async Task Run(IReadOnlyList<IChatProvider> order, ChatRequest request, Action<HubEvent> emit, bool pinned, CancellationToken cancellationToken)
    {
        if (order.Count == 0)
        {
            emit(new HubEvent.Error("no_provider", "no provider is enabled"));
            return;
        }

        emit(new HubEvent.Started(order[0].Spec.Id, order[0].Spec.Model));
        for (var i = 0; i < order.Count; i++)
        {
            var provider = order[i];
            var id = provider.Spec.Id;
            var attempt = i > 0 ? request with { Effort = null } : request;
            if (!pinned && attempt.Messages.Any(m => m.Images.Count > 0) && !ProviderRules.SupportsVision(provider.Spec.Wire, provider.Spec.Model))
            {
                attempt = attempt with { Messages = [.. attempt.Messages.Select(m => m with { Images = [] })] };
                emit(new HubEvent.TextOnly(id));
            }

            var started = false;
            var gotFirst = false;
            ProviderException failure;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(firstToken);
            try
            {
                await foreach (var delta in provider.Stream(attempt, limit.Token).ConfigureAwait(false))
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    if (!gotFirst)
                    {
                        gotFirst = true;
                        limit.CancelAfter(Timeout.InfiniteTimeSpan);
                    }

                    switch (delta)
                    {
                        case ProviderDelta.Text text:
                            started = true;
                            emit(new HubEvent.Delta(text.Value));
                            break;
                        case ProviderDelta.Thinking:
                            emit(new HubEvent.Thinking());
                            break;
                        case ProviderDelta.Done:
                            emit(new HubEvent.Done(id));
                            return;
                    }
                }

                if (!cancellationToken.IsCancellationRequested)
                {
                    emit(new HubEvent.Done(id));
                }

                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                failure = ProviderException.Timeout(gotFirst ? "response" : "first token");
            }
            catch (ProviderException e)
            {
                failure = e;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (pinned)
            {
                emit(new HubEvent.Error("provider_error", failure.Message));
                return;
            }

            if (started)
            {
                emit(new HubEvent.Error("stream_failed", failure.Message));
                return;
            }

            if (!failure.IsFallbackWorthy)
            {
                emit(new HubEvent.Error("provider_error", failure.Message));
                return;
            }

            emit(i + 1 < order.Count
                ? new HubEvent.Fallback(id, order[i + 1].Spec.Id, failure.Message)
                : new HubEvent.Error("all_failed", "every provider failed"));
        }
    }
}

/// <summary>A local model server that answered <c>GET /models</c>.</summary>
/// <param name="PresetId">Preset id.</param>
/// <param name="BaseUrl">Base URL that answered.</param>
/// <param name="Models">Model ids reported.</param>
internal sealed record DetectedServer(string PresetId, string BaseUrl, IReadOnlyList<string> Models);

/// <summary>Local model server detection (<c>detect.rs</c>): probes only the local presets' own localhost ports. Read-only: never changes config.</summary>
internal static class LocalDetect
{
    /// <summary>Default probe timeout per server.</summary>
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(200);

    private const int MaxBody = 1 << 20;

    /// <summary>Probes every local preset at once; the ones that did not answer are left out. Build <paramref name="http"/> on <see cref="ProviderHttp.PlainHandler"/>.</summary>
    public static async Task<IReadOnlyList<DetectedServer>> Detect(HttpClient http, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var probes = ProviderPresets.All.Where(p => p.Group == ProviderGroup.Local).Select(p => Probe(http, p.Id, p.DefaultBaseUrl, timeout, cancellationToken));
        var found = await Task.WhenAll(probes).ConfigureAwait(false);
        return [.. found.OfType<DetectedServer>()];
    }

    /// <summary>One probe; null when the server did not answer in time with a 2xx JSON body.</summary>
    public static async Task<DetectedServer?> Probe(HttpClient http, string id, string baseUrl, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            using var response = await http.GetAsync(new Uri($"{baseUrl.TrimEnd('/')}/models"), HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBody)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false);
            if (bytes.Length > MaxBody || WireCommon.Parse(System.Text.Encoding.UTF8.GetString(bytes)) is not { } root)
            {
                return null;
            }

            List<string> models = [];
            if (root["data"] is System.Text.Json.Nodes.JsonArray data)
            {
                foreach (var model in data)
                {
                    if (WireCommon.Str(model?["id"]) is { } modelId)
                    {
                        models.Add(modelId);
                    }
                }
            }

            return new DetectedServer(id, baseUrl, models);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UriFormatException)
        {
            return null;
        }
    }
}
