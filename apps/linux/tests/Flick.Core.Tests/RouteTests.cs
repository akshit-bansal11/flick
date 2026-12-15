using System.Net;
using System.Runtime.CompilerServices;
using System.Text;

namespace Flick;

public sealed class RouteTests
{
    private static ModelCaps Priced(double price) => new([], false, false, price, price);

    private static AppConfig Enabled()
    {
        var config = new AppConfig();
        config.Providers.Entries["openai"].Enabled = true;
        return config;
    }

    private static ModelIndex Index() =>
        ModelIndex.Empty.With("openai", [new ModelRecord("cheap", Priced(1)), new ModelRecord("dear", Priced(9))], "t");

    [Fact]
    public void RoutesCoverAutoPinnedStaleAndNone()
    {
        var config = Enabled();
        var index = Index();

        Assert.Equal(new ModelRoute.Auto("openai", "cheap"), ModelRoute.For(config, index, ModelRole.Translate, null));
        config.SetPick(ModelRole.Translate, "openai/dear");
        Assert.Equal(new ModelRoute.Pinned("openai", "dear"), ModelRoute.For(config, index, ModelRole.Translate, null));
        config.SetPick(ModelRole.Translate, "openai/gone");
        Assert.Equal(new ModelRoute.Auto("openai", "cheap"), ModelRoute.For(config, index, ModelRole.Translate, null));
        Assert.IsType<ModelRoute.None>(ModelRoute.For(config, ModelIndex.Empty, ModelRole.Translate, null));
        Assert.IsType<ModelRoute.None>(ModelRoute.For(new AppConfig(), index, ModelRole.Translate, null));
        Assert.Null(ModelRoute.For(config, ModelIndex.Empty, ModelRole.Ask, null).Id);
    }

    [Fact]
    public void TheBarsChoiceWinsUnlessItIsTheAutomaticOne()
    {
        var config = Enabled();
        config.SetPick(ModelRole.Ask, "openai/dear");
        var index = Index();

        Assert.Equal(new ModelRoute.Pinned("openai", "dear"), ModelRoute.For(config, index, ModelRole.Ask, null));
        Assert.Equal(new ModelRoute.Pinned("openai", "dear"), ModelRoute.For(config, index, ModelRole.Ask, "openai/cheap"));
        Assert.Equal(new ModelRoute.Pinned("openai", "dear"), ModelRoute.For(config, index, ModelRole.Ask, "openai/dear"));
        Assert.Equal("openai/dear", ModelRoute.For(config, index, ModelRole.Ask, null).Id);
    }

    [Fact]
    public async Task APinnedModelHasNoFallbackAndReportsItsOwnFailure()
    {
        var failing = new Scripted("a", "partial", ProviderException.Status(503));
        var spare = new Scripted("b", "spare");
        var hub = new ProviderHub([failing, spare]);
        List<HubEvent> events = [];

        await hub.AskPinned(Request(), failing, events.Add, TestContext.Current.CancellationToken);

        Assert.Equal<HubEvent>(
            [new HubEvent.Started("a", "m"), new HubEvent.Delta("partial"), new HubEvent.Error("provider_error", "server returned HTTP 503")],
            events);
        Assert.Empty(spare.Requests);
    }

    [Fact]
    public async Task APinnedModelGetsTheImagesAsGiven()
    {
        var provider = new Scripted("a", "ok");
        var request = new ChatRequest([new ChatMessage(ChatRole.User, "look", [new PngImage("AAEC")])], null);
        List<HubEvent> events = [];

        await new ProviderHub([provider]).AskPinned(request, provider, events.Add, TestContext.Current.CancellationToken);

        Assert.Single(provider.Requests.Single().Messages.Single().Images);
        Assert.DoesNotContain(events, e => e is HubEvent.TextOnly);
    }

    [Fact]
    public async Task AnAutomaticRouteTriesItsModelFirstAndFallsBack()
    {
        var config = Enabled();
        config.Providers.Entries["openai"].Model = "dear";
        using var http = new HttpClient(new Replies(HttpStatusCode.ServiceUnavailable, string.Empty));
        var hub = ProviderHub.FromConfig(config.Providers, new NoKeys(), http);
        List<HubEvent> events = [];

        await hub.AskAlong(new ModelRoute.Auto("openai", "cheap"), Request(), events.Add, TestContext.Current.CancellationToken);

        Assert.Equal(new HubEvent.Started("openai", "cheap"), events[0]);
        Assert.Equal("all_failed", Assert.IsType<HubEvent.Error>(events[^1]).Code);
    }

    [Fact]
    public async Task APinnedRouteAsksOnlyThatModelAndAFailureIsFinal()
    {
        var config = Enabled();
        using var http = new HttpClient(new Replies(HttpStatusCode.ServiceUnavailable, string.Empty));
        var hub = ProviderHub.FromConfig(config.Providers, new NoKeys(), http);
        List<HubEvent> events = [];

        await hub.AskAlong(new ModelRoute.Pinned("openai", "dear"), Request(), events.Add, TestContext.Current.CancellationToken);

        Assert.Equal(new HubEvent.Started("openai", "dear"), events[0]);
        Assert.Equal("provider_error", Assert.IsType<HubEvent.Error>(events[^1]).Code);
    }

    [Fact]
    public async Task APinnedAskSendsTheEffortOnlyWhenTheModelListsIt()
    {
        var config = Enabled();
        config.Providers.Entries["openai"].Model = "dear";
        config.SetPick(ModelRole.Ask, "openai/dear");
        var index = ModelIndex.Empty.With("openai", [new ModelRecord("dear", new ModelCaps(["low", "high"], false, false, 1, 1)), new ModelRecord("plain", Priced(2))], "t");
        var replies = new Replies(HttpStatusCode.OK, "data: {\"choices\":[{\"delta\":{\"content\":\"hi\"}}]}\n\ndata: [DONE]\n\n");
        using var http = new HttpClient(replies);
        using var service = new AskService(() => config, providers => ProviderHub.FromConfig(providers, new NoKeys(), http), () => index);
        List<HubEvent> events = [];

        await service.Ask(1, "why", null, "high", null, events.Add, TestContext.Current.CancellationToken);

        Assert.Equal(new HubEvent.Started("openai", "dear"), events[0]);
        Assert.Contains("\"reasoning_effort\":\"high\"", replies.Bodies.Single(), StringComparison.Ordinal);
        Assert.Contains("\"model\":\"dear\"", replies.Bodies.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAskWithoutAnIndexKeepsTheBarsOwnChoiceFirst()
    {
        var config = Enabled();
        config.Providers.Entries["openai"].Models = ["gpt-b"];
        using var http = new HttpClient(new Replies(HttpStatusCode.OK, "data: [DONE]\n\n"));
        using var service = new AskService(() => config, providers => ProviderHub.FromConfig(providers, new NoKeys(), http));
        List<HubEvent> events = [];

        await service.Ask(1, "why", null, null, "openai/gpt-b", events.Add, TestContext.Current.CancellationToken);

        Assert.Equal(new HubEvent.Started("openai", "gpt-b"), events[0]);
    }

    private static ChatRequest Request() => new([ChatMessage.User("hi")], null);

    private sealed class NoKeys : ISecretStore
    {
        public Task<SecretString?> Read(SecretName name, CancellationToken cancellationToken) => Task.FromResult<SecretString?>(new SecretString("sk-test-key-for-route-tests"));
    }

    private sealed class Replies(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") };
        }
    }

    private sealed class Scripted(string id, string text, ProviderException? failAfterText = null) : IChatProvider
    {
        public ProviderSpec Spec { get; } = new(id, WireKind.OpenAi, new Uri("http://localhost:1"), "m", null, false);

        public List<ChatRequest> Requests { get; } = [];

        public async IAsyncEnumerable<ProviderDelta> Stream(ChatRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Requests.Add(request);
            yield return new ProviderDelta.Text(text);
            await Task.Yield();
            if (failAfterText is not null)
            {
                throw failAfterText;
            }

            yield return new ProviderDelta.Done(new ProviderUsage(1, 1));
        }
    }
}
