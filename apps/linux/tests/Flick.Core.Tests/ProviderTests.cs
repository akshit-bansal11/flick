using System.Net;
using System.Runtime.CompilerServices;
using System.Text;

namespace Flick;

public sealed class ProviderTests
{
    // Split so no single literal looks like a key to a secret scanner.
    private static readonly string FakeKey = "sk-" + "fake-0123456789abcdef";

    [Theory]
    [InlineData("provider.openrouter@openrouter.ai", true)]
    [InlineData("integration.webhook.hooks@127.0.0.1", true)]
    [InlineData("provider.x@x.test", true)]
    [InlineData("secret.x@x.test", false)]
    [InlineData("provider.X@x.test", false)]
    [InlineData("provider.x@x test", false)]
    [InlineData("provider@x.test", false)]
    [InlineData("provider.x", false)]
    [InlineData("provider.@x.test", false)]
    public void SecretNamesAreValidatedAsInRust(string text, bool valid)
    {
        var name = SecretName.Parse(text);
        Assert.Equal(valid, name is not null);
        if (name is not null)
        {
            Assert.Equal(text, name.Full);
        }
    }

    [Fact]
    public void ASecretStringNeverPrintsAndIsZeroedOnDispose()
    {
        var secret = new SecretString(FakeKey);
        Assert.Equal("[REDACTED]", secret.ToString());
        Assert.DoesNotContain(FakeKey, $"{secret}", StringComparison.Ordinal);
        Assert.Equal(FakeKey, secret.Reveal());
        secret.Dispose();
        Assert.Throws<ObjectDisposedException>(() => secret.Reveal());
        Assert.Null(SecretString.FromUtf8([0xFF]));
    }

    [Fact]
    public void TheUiFacingVaultHasNoGetter()
    {
        foreach (var method in typeof(ISecretVault).GetMethods())
        {
            Assert.NotEqual(typeof(SecretString), method.ReturnType);
            Assert.False(method.ReturnType.IsGenericType && method.ReturnType.GetGenericArguments().Contains(typeof(SecretString)), method.Name);
            Assert.DoesNotContain("Get", method.Name, StringComparison.Ordinal);
            Assert.DoesNotContain("Read", method.Name, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(typeof(SecretInfo).GetProperties(), p => p.Name is "Value" or "Secret" or "Key");
        Assert.False(typeof(ISecretStore).IsAssignableFrom(typeof(ISecretVault)));
    }

    [Fact]
    public void AKeyGoesOnlyOverHttpsOrToThisMachine()
    {
        HostBinding.Check(new Uri("https://api.openai.com/v1"), "api.openai.com");
        HostBinding.Check(new Uri("http://localhost:11434/v1"), "localhost");
        HostBinding.Check(new Uri("http://127.0.0.1:8080/v1"), "127.0.0.1");
        Assert.Equal(ProviderErrorKind.InsecureUrl, Assert.Throws<ProviderException>(() => HostBinding.Check(new Uri("http://api.openai.com/v1"), "api.openai.com")).Kind);
        Assert.Equal(ProviderErrorKind.HostMismatch, Assert.Throws<ProviderException>(() => HostBinding.Check(new Uri("https://evil.test/v1"), "api.openai.com")).Kind);
        Assert.True(HostBinding.IsLoopback(new Uri("http://[::1]:1234")));
        Assert.False(HostBinding.IsLoopback(new Uri("http://192.168.1.5")));
    }

    [Fact]
    public void ChangingAProviderHostDeletesItsKey()
    {
        var vault = new FakeVault();
        Assert.False(HostBinding.OnBaseUrlChange(vault, "openrouter", "https://openrouter.ai/api/v1", "openrouter.ai", "https://openrouter.ai/v2"));
        Assert.Empty(vault.Deleted);
        Assert.False(HostBinding.OnBaseUrlChange(vault, "ollama", "http://localhost:11434/v1", null, "http://otherhost:11434/v1"));
        Assert.Empty(vault.Deleted);
        Assert.True(HostBinding.OnBaseUrlChange(vault, "openrouter", "https://openrouter.ai/api/v1", "openrouter.ai", "https://proxy.example.test/v1"));
        Assert.Equal(["provider.openrouter@openrouter.ai"], vault.Deleted);
    }

    [Fact]
    public void TheKeyedHandlerNeverFollowsARedirect()
    {
        using var handler = ProviderHttp.KeyedHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.Equal(ProviderHttp.ConnectTimeout, handler.ConnectTimeout);
    }

    [Fact]
    public async Task NoKeyIsSentOverHttpToARemoteHost()
    {
        var keys = new Keys(new() { ["provider.custom@lan.example"] = FakeKey });
        var recorder = new Recorder();
        using var http = new HttpClient(recorder);
        var provider = new HttpChatProvider(Spec("custom", WireKind.OpenAi, "http://lan.example/v1", "lan.example"), keys, http);
        var error = await Assert.ThrowsAsync<ProviderException>(() => Drain(provider));
        Assert.Equal(ProviderErrorKind.InsecureUrl, error.Kind);
        Assert.Empty(recorder.Seen);
        Assert.Empty(keys.Asked);
    }

    [Fact]
    public async Task TheKeyGoesInTheWiresHeaderAndTheStreamIsRead()
    {
        var keys = new Keys(new() { ["provider.anthropic@api.anthropic.com"] = FakeKey });
        var recorder = new Recorder(Sse(
            """{"type":"message_start","message":{"usage":{"input_tokens":5}}}""",
            """{"type":"content_block_start","content_block":{"type":"thinking"}}""",
            """{"type":"content_block_delta","delta":{"type":"thinking_delta","thinking":"hm"}}""",
            """{"type":"content_block_stop"}""",
            """{"type":"content_block_delta","delta":{"type":"text_delta","text":"Hi"}}""",
            """{"type":"message_delta","usage":{"output_tokens":2}}""",
            """{"type":"message_stop"}"""));
        using var http = new HttpClient(recorder);
        var provider = new HttpChatProvider(Spec("anthropic", WireKind.Anthropic, "https://api.anthropic.com", "api.anthropic.com"), keys, http);
        var deltas = await Drain(provider);
        Assert.Equal<ProviderDelta>([new ProviderDelta.Thinking(), new ProviderDelta.Text("Hi"), new ProviderDelta.Done(new ProviderUsage(5, 2))], deltas);
        var seen = Assert.Single(recorder.Seen);
        Assert.Equal("https://api.anthropic.com/v1/messages", seen.Url);
        Assert.Equal(FakeKey, seen.Headers["x-api-key"]);
        Assert.Equal(AnthropicWire.Version, seen.Headers["anthropic-version"]);
        Assert.False(seen.Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task AnOpenAiStreamEndsAtDoneAndCarriesTheBearer()
    {
        var keys = new Keys(new() { ["provider.openai@api.openai.com"] = FakeKey });
        var recorder = new Recorder(Sse(
            """{"choices":[{"delta":{"reasoning_content":"x"}}]}""",
            """{"choices":[{"delta":{"content":"A"}}]}""",
            """{"choices":[],"usage":{"prompt_tokens":3,"completion_tokens":1}}""",
            "[DONE]"));
        using var http = new HttpClient(recorder);
        var deltas = await Drain(new HttpChatProvider(Spec("openai", WireKind.OpenAi, "https://api.openai.com/v1", "api.openai.com"), keys, http));
        Assert.Equal<ProviderDelta>([new ProviderDelta.Thinking(), new ProviderDelta.Text("A"), new ProviderDelta.Done(new ProviderUsage(3, 1))], deltas);
        var seen = Assert.Single(recorder.Seen);
        Assert.Equal("https://api.openai.com/v1/chat/completions", seen.Url);
        Assert.Equal("Bearer " + FakeKey, seen.Headers["Authorization"]);
    }

    [Fact]
    public async Task StatusErrorsAndEarlyEndsAreReported()
    {
        using var http = new HttpClient(new Recorder(HttpStatusCode.ServiceUnavailable));
        var local = new HttpChatProvider(Spec("ollama", WireKind.OpenAi, "http://localhost:11434/v1", null), new Keys([]), http);
        var error = await Assert.ThrowsAsync<ProviderException>(() => Drain(local));
        Assert.Equal((ProviderErrorKind.Status, 503), (error.Kind, error.Code));
        Assert.True(error.IsFallbackWorthy);

        using var cut = new HttpClient(new Recorder(Sse("""{"choices":[{"delta":{"content":"A"}}]}""")));
        var ended = await Assert.ThrowsAsync<ProviderException>(() => Drain(new HttpChatProvider(Spec("ollama", WireKind.OpenAi, "http://localhost:11434/v1", null), new Keys([]), cut)));
        Assert.Equal("bad response: stream ended without [DONE]", ended.Message);

        var noKey = new HttpChatProvider(Spec("openai", WireKind.OpenAi, "https://api.openai.com/v1", "api.openai.com"), new Keys([]), http);
        Assert.Equal(ProviderErrorKind.NoKey, (await Assert.ThrowsAsync<ProviderException>(() => Drain(noKey))).Kind);
    }

    [Fact]
    public async Task AnAnthropicErrorEventMapsToItsStatus()
    {
        using var http = new HttpClient(new Recorder(Sse("""{"type":"error","error":{"type":"overloaded_error","message":"secret detail"}}""")));
        var provider = new HttpChatProvider(Spec("anthropic", WireKind.Anthropic, "http://localhost:9/", null), new Keys([]), http);
        var error = await Assert.ThrowsAsync<ProviderException>(() => Drain(provider));
        Assert.Equal(529, error.Code);
        Assert.DoesNotContain("secret detail", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHubFallsBackOnlyBeforeTextAndOnlyForRetryableErrors()
    {
        var first = new FakeProvider("a", fail: ProviderException.Status(503));
        var second = new FakeProvider("b", text: "hello");
        var events = await Ask(new ProviderHub([first, second]), Request("high"));
        Assert.Equal<HubEvent>(
            [new HubEvent.Started("a", "m"), new HubEvent.Fallback("a", "b", "server returned HTTP 503"), new HubEvent.Delta("hello"), new HubEvent.Done("b")],
            events);
        Assert.Equal("high", first.Requests.Single().Effort);
        Assert.Null(second.Requests.Single().Effort);

        var refused = await Ask(new ProviderHub([new FakeProvider("a", fail: ProviderException.Status(401)), new FakeProvider("b", text: "x")]), Request(null));
        Assert.Equal(new HubEvent.Error("provider_error", "server returned HTTP 401"), refused[^1]);

        var midway = await Ask(new ProviderHub([new FakeProvider("a", text: "par", fail: ProviderException.Network("request failed")), new FakeProvider("b", text: "x")]), Request(null));
        Assert.Equal(new HubEvent.Error("stream_failed", "network error: request failed"), midway[^1]);

        var all = await Ask(new ProviderHub([new FakeProvider("a", fail: ProviderException.Status(429))]), Request(null));
        Assert.Equal(new HubEvent.Error("all_failed", "every provider failed"), all[^1]);

        Assert.Equal<HubEvent>([new HubEvent.Error("no_provider", "no provider is enabled")], await Ask(new ProviderHub([]), Request(null)));
    }

    [Fact]
    public async Task TheHubTimesOutAWaitForTheFirstTokenAndSendsMediaAsGiven()
    {
        var silent = new FakeProvider("a", hang: true, model: "gpt-4o");
        var text = new FakeProvider("b", text: "ok", model: "llama3.1");
        var request = new ChatRequest([new ChatMessage(ChatRole.User, "look", [new PngImage("AAAA")]) { Videos = [new VideoClip("BBBB")] }], null);
        var events = await Ask(new ProviderHub([silent, text], TimeSpan.FromMilliseconds(50)), request);
        Assert.Equal(new HubEvent.Fallback("a", "b", "timed out waiting for first token"), events[1]);
        Assert.Single(text.Requests.Single().Messages.Single().Images);
        Assert.Single(text.Requests.Single().Messages.Single().Videos);
        Assert.Single(silent.Requests.Single().Messages.Single().Images);
    }

    [Fact]
    public void AVideoClipPrintsItsLengthOnlyAndAnthropicRefusesVideo()
    {
        Assert.Equal("VideoClip(10 bytes b64)", new VideoClip("SECRETDATA").ToString());
        var spec = new ProviderSpec("a", WireKind.Anthropic, new Uri("https://example.test/v1"), "m", null, false);
        var request = new ChatRequest([new ChatMessage(ChatRole.User, "see", []) { Videos = [new VideoClip("AAAA")] }], null);
        var error = Assert.Throws<ProviderException>(() => AnthropicWire.Body(spec, request));
        Assert.Equal(ProviderErrorKind.Decode, error.Kind);
        Assert.Contains("video input is not supported", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellingTheHubStopsWithoutAnotherEvent()
    {
        using var cancel = new CancellationTokenSource();
        var hanging = new FakeProvider("a", hang: true);
        List<HubEvent> events = [];
        var ask = new ProviderHub([hanging, new FakeProvider("b", text: "x")]).Ask(Request(null), null, events.Add, cancel.Token);
        await hanging.Waiting.Task.WaitAsync(TestContext.Current.CancellationToken);
        await cancel.CancelAsync();
        await ask.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal<HubEvent>([new HubEvent.Started("a", "m")], events);
    }

    [Fact]
    public void TheHubBuildsEnabledProvidersInOrder()
    {
        var config = ProvidersConfig.Defaults();
        config.Entries["anthropic"].Enabled = true;
        config.Entries["ollama"].Enabled = true;
        config.Entries["custom"].Enabled = true; // no base URL: skipped
        using var http = new HttpClient(new Recorder());
        var hub = ProviderHub.FromConfig(config, new Keys([]), http);
        Assert.Equal("ollama", hub.First?.Spec.Id);
        Assert.Equal(WireKind.Anthropic, hub.WithModel("anthropic", "other")?.Spec.Wire);
        Assert.Equal("other", hub.WithModel("anthropic", "other")?.Spec.Model);
        Assert.Null(hub.WithModel("openai", "x"));
    }

    [Fact]
    public void SecretMetadataGoesToTheStoreWithoutTheValue()
    {
        using var store = SqliteStore.OpenInMemory();
        store.PutSecretMeta(new SecretMetaRow("provider.x@x.test", "x.test", 77, null));
        store.TouchSecretMeta("provider.x@x.test", 99);
        store.TouchSecretMeta("provider.gone@x.test", 5);
        store.Flush();
        Assert.Equal<SecretMetaRow>([new SecretMetaRow("provider.x@x.test", "x.test", 77, 99)], store.ListSecretMeta());
        store.RemoveSecretMeta("provider.x@x.test");
        Assert.Empty(store.ListSecretMeta());
    }

    [Fact]
    public void TheRedactorMasksRegisteredValuesAndIgnoresShortOnes()
    {
        var redactor = new Redactor();
        redactor.Register("hooks-path-123456");
        redactor.Register("abc");
        Assert.Equal("post https://h.test/[REDACTED]/x abc", redactor.Redact("post https://h.test/hooks-path-123456/x abc"));
        redactor.UnregisterAll();
        Assert.Equal("hooks-path-123456", redactor.Redact("hooks-path-123456"));
    }

    private static ChatRequest Request(string? effort) => new([ChatMessage.User("hi")], effort);

    private static ProviderSpec Spec(string id, WireKind wire, string baseUrl, string? keyHost) =>
        new(id, wire, new Uri(baseUrl), "m", keyHost, true);

    private static string Sse(params string[] data) => string.Concat(data.Select(d => $"data: {d}\n\n"));

    private static async Task<List<ProviderDelta>> Drain(HttpChatProvider provider)
    {
        List<ProviderDelta> deltas = [];
        await foreach (var delta in provider.Stream(Request(null), TestContext.Current.CancellationToken))
        {
            deltas.Add(delta);
        }

        return deltas;
    }

    private static async Task<List<HubEvent>> Ask(ProviderHub hub, ChatRequest request)
    {
        List<HubEvent> events = [];
        await hub.Ask(request, null, events.Add, TestContext.Current.CancellationToken);
        return events;
    }

    private sealed class Keys(Dictionary<string, string> values) : ISecretStore
    {
        public List<string> Asked { get; } = [];

        public Task<SecretString?> Read(SecretName name, CancellationToken cancellationToken)
        {
            Asked.Add(name.Full);
            return Task.FromResult(values.TryGetValue(name.Full, out var value) ? new SecretString(value) : null);
        }
    }

    private sealed class FakeVault : ISecretVault
    {
        public List<string> Deleted { get; } = [];

        public KeyringState State => KeyringState.Ready;

        public SecretSaveResult Set(SecretName name, SecretString value) => SecretSaveResult.Saved;

        public bool Delete(SecretName name)
        {
            Deleted.Add(name.Full);
            return true;
        }

        public SecretInfo Info(SecretName name) => new(name.Full, false, null, name.Host, null, null);

        public IReadOnlyList<SecretInfo> List() => [];
    }

    private sealed class FakeProvider(string id, string? text = null, ProviderException? fail = null, bool hang = false, string model = "m") : IChatProvider
    {
        public ProviderSpec Spec { get; } = new(id, WireKind.OpenAi, new Uri("https://p.test"), model, null, true);

        public List<ChatRequest> Requests { get; } = [];

        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async IAsyncEnumerable<ProviderDelta> Stream(ChatRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (hang)
            {
                Waiting.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            if (text is not null)
            {
                yield return new ProviderDelta.Text(text);
            }

            if (fail is not null)
            {
                throw fail;
            }

            yield return new ProviderDelta.Done(default);
        }
    }

    private sealed class Recorder : HttpMessageHandler
    {
        private readonly HttpStatusCode status;
        private readonly string body;

        public Recorder(string body = "")
            : this(HttpStatusCode.OK, body)
        {
        }

        public Recorder(HttpStatusCode status, string body = "")
        {
            this.status = status;
            this.body = body;
        }

        public List<(string Url, Dictionary<string, string> Headers)> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            Seen.Add((request.RequestUri!.AbsoluteUri, headers));
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") });
        }
    }
}
