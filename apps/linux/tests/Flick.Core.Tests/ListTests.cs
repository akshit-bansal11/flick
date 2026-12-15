using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>The model-list parsers and the calls that fetch them (the unit tests of <c>crates/providers/src/lists</c>).</summary>
public sealed class ListTests
{
    private static JsonNode Json(string text) => JsonNode.Parse(text)!;

    [Fact]
    public void OpenRouterReportsPriceModalitiesAndReasoning()
    {
        var got = ModelLists.Parse("openrouter", Json("""
            { "data": [
              { "id": "v/a", "pricing": { "prompt": "0.0000025", "completion": "0.00001" },
                "architecture": { "input_modalities": ["text", "image", "video"] },
                "supported_parameters": ["tools", "reasoning"] },
              { "id": "v/b:free", "pricing": { "prompt": "0", "completion": "0" },
                "architecture": { "input_modalities": ["text"] },
                "supported_parameters": ["tools"] },
              { "id": "router", "pricing": { "prompt": "-1", "completion": "-1" } },
              { "nope": 1 }
            ]}
            """));

        Assert.Equal(3, got.Count);
        Assert.Equal(2.5, got[0].PriceIn);
        Assert.Equal(10.0, got[0].PriceOut);
        Assert.True(got[0].Image);
        Assert.True(got[0].Video);
        Assert.Equal(["low", "medium", "high"], got[0].Efforts);
        Assert.Equal(0.0, got[1].PriceIn);
        Assert.False(got[1].Image);
        Assert.False(got[1].Video);
        Assert.Empty(got[1].Efforts!);
        Assert.Null(got[2].PriceIn);
        Assert.Null(got[2].Image);
        Assert.Null(got[2].Efforts);
    }

    [Fact]
    public void GeminiDropsTheModelsPrefixAndTheRestReportIdsOnly()
    {
        var gemini = ModelLists.Parse("gemini", Json("""{ "data": [{ "id": "models/gemini-4-carbon" }, { "id": "plain" }] }"""));
        Assert.Equal(["gemini-4-carbon", "plain"], gemini.Select(m => m.Id));
        Assert.Null(gemini[0].PriceIn);

        var generic = ModelLists.Parse("custom", Json("""{ "data": [{ "id": "a" }, { "object": "x" }, { "id": "b" }] }"""));
        Assert.Equal([new ModelInfo("a"), new ModelInfo("b")], generic);

        var many = new JsonArray();
        for (var i = 0; i < 2100; i++)
        {
            many.Add(new JsonObject { ["id"] = "m" + i });
        }

        Assert.Equal(ModelLists.MaxFetched, ModelLists.Parse("custom", new JsonObject { ["data"] = many }).Count);
        Assert.Empty(ModelLists.Parse("custom", Json("{}")));
        Assert.Empty(ModelLists.Parse("openrouter", Json("\"x\"")));
        Assert.Empty(ModelLists.Parse("custom", Json("[1]")));
    }

    [Fact]
    public void LlamaCppReadsModalitiesAndToleratesOldServers()
    {
        var got = ModelLists.Parse("llamacpp", Json("""
            { "data": [
              { "id": "a.gguf", "architecture": { "input_modalities": ["text", "image"] } },
              { "id": "b.gguf" }
            ]}
            """));

        Assert.True(got[0].Image);
        Assert.False(got[0].Video);
        Assert.Null(got[1].Image);
    }

    [Fact]
    public void LmStudioReadsVisionAndReasoningAndSkipsEmbeddings()
    {
        var got = ModelLists.LmStudio(Json("""
            { "models": [
              { "type": "llm", "key": "a", "capabilities": { "vision": true,
                "reasoning": { "allowed_options": ["off", "low", "high"], "default": "low" } } },
              { "type": "llm", "key": "b", "capabilities": { "vision": false } },
              { "type": "embedding", "key": "e" },
              { "type": "llm", "key": "c" }
            ]}
            """));

        Assert.Equal(3, got.Count);
        Assert.True(got[0].Image);
        Assert.Equal(["low", "high"], got[0].Efforts);
        Assert.False(got[1].Image);
        Assert.Empty(got[1].Efforts!);
        Assert.Null(got[2].Image);
        Assert.Null(got[2].Efforts);
    }

    [Fact]
    public void OllamaTagsAndShowDropAnEmbeddingModel()
    {
        Assert.Equal(["llava:7b", "nomic"], ModelLists.OllamaTags(Json("""{ "models": [{ "name": "llava:7b" }, { "x": 1 }, { "name": "nomic" }] }""")));
        Assert.True(ModelLists.OllamaModel("a", Json("""{ "capabilities": ["completion", "vision"] }"""))!.Image);
        Assert.False(ModelLists.OllamaModel("a", Json("""{ "capabilities": ["completion"] }"""))!.Image);
        Assert.Null(ModelLists.OllamaModel("a", Json("""{ "capabilities": ["embedding"] }""")));
        Assert.Null(ModelLists.OllamaModel("a", null)!.Image);
        Assert.Null(ModelLists.OllamaModel("a", Json("{}"))!.Image);
    }

    [Fact]
    public void AnthropicKeepsActiveModelsAndTheirEffortLevels()
    {
        var got = ModelLists.Anthropic(Json("""
            { "data": [
              { "id": "a", "lifecycle": "active", "capabilities": { "image_input": { "supported": true },
                "effort": { "supported": true, "low": { "supported": true }, "medium": { "supported": false },
                            "high": { "supported": true }, "xhigh": { "supported": true }, "max": { "supported": true } } } },
              { "id": "old", "lifecycle": "retired", "capabilities": null },
              { "id": "b" },
              { "id": "c", "capabilities": { "effort": { "supported": false, "low": { "supported": true } } } }
            ]}
            """));

        Assert.Equal(["a", "b", "c"], got.Select(m => m.Id));
        Assert.Equal(["low", "high", "xhigh", "max"], got[0].Efforts);
        Assert.True(got[0].Image);
        Assert.Empty(got[1].Efforts!);
        Assert.Empty(got[2].Efforts!);
    }

    [Fact]
    public async Task OllamaIsListedThroughTagsAndShowWithoutAKey()
    {
        var handler = new Routes(new()
        {
            ["/api/tags"] = """{ "models": [{ "name": "llava" }, { "name": "plain" }] }""",
            ["/api/show"] = """{ "capabilities": ["completion", "vision"] }""",
        });
        using var http = new HttpClient(handler);
        var provider = new HttpChatProvider(Spec("ollama", WireKind.OpenAi, "http://localhost:11434/v1", null), new Keys([]), http);

        var got = await provider.FetchModels(TestContext.Current.CancellationToken);

        Assert.Equal(["llava", "plain"], got.Select(m => m.Id));
        Assert.All(got, m => Assert.True(m.Image));
        Assert.Contains("http://localhost:11434/api/tags", handler.Urls);
        Assert.Equal(2, handler.Urls.Count(u => u.EndsWith("/api/show", StringComparison.Ordinal)));
        Assert.Empty(handler.Authorization);
    }

    [Fact]
    public async Task AFailedShowCallKeepsTheModelWithNothingKnown()
    {
        var handler = new Routes(new() { ["/api/tags"] = """{ "models": [{ "name": "a" }] }""", ["/api/show"] = null });
        using var http = new HttpClient(handler);
        var provider = new HttpChatProvider(Spec("ollama", WireKind.OpenAi, "http://localhost:11434/v1", null), new Keys([]), http);

        var got = await provider.FetchModels(TestContext.Current.CancellationToken);

        Assert.Equal(new ModelInfo("a"), Assert.Single(got));
    }

    [Fact]
    public async Task AKeyedListCarriesTheKeyAndAnAnswerThatIsNotJsonIsADecodeError()
    {
        var keys = new Keys(new() { ["provider.openrouter@openrouter.ai"] = "sk-test" });
        var handler = new Routes(new() { ["/api/v1/models"] = """{ "data": [{ "id": "x/y" }] }""" });
        using var http = new HttpClient(handler);
        var provider = new HttpChatProvider(Spec("openrouter", WireKind.OpenAi, "https://openrouter.ai/api/v1", "openrouter.ai"), keys, http);

        var got = await provider.FetchModels(TestContext.Current.CancellationToken);

        Assert.Equal("x/y", Assert.Single(got).Id);
        Assert.Equal("Bearer sk-test", handler.Authorization.Single());

        var broken = new Routes(new() { ["/api/v1/models"] = "not json" });
        using var brokenHttp = new HttpClient(broken);
        var failing = new HttpChatProvider(Spec("openrouter", WireKind.OpenAi, "https://openrouter.ai/api/v1", "openrouter.ai"), keys, brokenHttp);
        var error = await Assert.ThrowsAsync<ProviderException>(() => failing.FetchModels(TestContext.Current.CancellationToken));
        Assert.Equal(ProviderErrorKind.Decode, error.Kind);
    }

    [Fact]
    public async Task AChunkedListPastTheCapIsRefusedWithoutBeingBuffered()
    {
        using var http = new HttpClient(new Endless());
        var provider = new HttpChatProvider(Spec("custom", WireKind.OpenAi, "http://localhost:9/v1", null), new Keys([]), http);

        var error = await Assert.ThrowsAsync<ProviderException>(() => provider.FetchModels(TestContext.Current.CancellationToken));

        Assert.Equal(ProviderErrorKind.Decode, error.Kind);
    }

    // Answers 200 with a body that has no length and never ends.
    private sealed class Endless : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Zeros()) });
    }

    private sealed class Zeros : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'0', offset, count);
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static ProviderSpec Spec(string id, WireKind wire, string baseUrl, string? keyHost) => new(id, wire, new Uri(baseUrl), "m", keyHost, false);

    private sealed class Keys(Dictionary<string, string> values) : ISecretStore
    {
        public Task<SecretString?> Read(SecretName name, CancellationToken cancellationToken) =>
            Task.FromResult(values.TryGetValue(name.Full, out var value) ? new SecretString(value) : null);
    }

    // Answers by URL path; a null body is a server error for that path.
    private sealed class Routes(Dictionary<string, string?> bodies) : HttpMessageHandler
    {
        private readonly Lock gate = new();

        public List<string> Urls { get; } = [];

        public List<string> Authorization { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (gate)
            {
                Urls.Add(request.RequestUri!.AbsoluteUri);
                if (request.Headers.Authorization is { } header)
                {
                    Authorization.Add(header.ToString());
                }
            }

            var found = bodies.TryGetValue(request.RequestUri!.AbsolutePath, out var body);
            var status = found && body is not null ? HttpStatusCode.OK : HttpStatusCode.InternalServerError;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body ?? string.Empty, Encoding.UTF8, "application/json") });
        }
    }
}
