using System.Runtime.CompilerServices;

namespace Flick;

public class AskTests
{
    // Split so no single literal looks like a key to a secret scanner.
    private static readonly string FakeKey = "sk-" + string.Concat(Enumerable.Repeat("aB3xK9mQ", 5));

    private static readonly ThinkingMode Fast = new("openai/a", "openai", "OpenAI", "a", false, ["low", "high"]);
    private static readonly ThinkingMode Local = new("ollama/llama", "ollama", "Ollama", "llama", true, []);

    private static LauncherResult R(LauncherState state, LauncherEvent ev) => LauncherReducer.Reduce(state, ev);

    private static LauncherEvent.Key Key(string name, bool ctrl = false, bool shift = false) => new(new KeyInput(name, ctrl, false, shift));

    private static LauncherState Asking(string input = "why") => new() { Mode = Mode.Query, Input = input };

    // Reducer

    [Fact]
    public void AnswersStreamInUnderTheirToken()
    {
        var sent = R(Asking(), Key("Enter")).State;
        Assert.Equal(AskStatus.Streaming, sent.Query.Status);

        var state = R(sent, new LauncherEvent.Ask(1, new HubEvent.Started("ollama", "llama"))).State;
        state = R(state, new LauncherEvent.Ask(1, new HubEvent.Thinking())).State;
        Assert.True(state.Query.Thinking);
        state = R(state, new LauncherEvent.Ask(1, new HubEvent.Delta("Hel"))).State;
        state = R(state, new LauncherEvent.Ask(1, new HubEvent.Delta("lo"))).State;
        state = R(state, new LauncherEvent.Ask(1, new HubEvent.Done("ollama"))).State;

        Assert.Equal(("Hello", AskStatus.Done, "ollama", "llama", false), (state.Query.Text, state.Query.Status, state.Query.Provider, state.Query.Model, state.Query.Thinking));
    }

    [Fact]
    public void AStaleTokenIsDropped()
    {
        var second = R(R(Asking(), Key("Enter")).State, Key("Enter"));
        Assert.Equal<LauncherEffect>([new LauncherEffect.CancelAsk(1), new LauncherEffect.Ask(2, "why")], second.Effects);

        var stale = R(second.State, new LauncherEvent.Ask(1, new HubEvent.Delta("old")));

        Assert.Same(second.State, stale.State);
        Assert.Equal("new", R(second.State, new LauncherEvent.Ask(2, new HubEvent.Delta("new"))).State.Query.Text);
    }

    [Fact]
    public void EscapeCancelsTheAnswerAndLateEventsAreIgnored()
    {
        var sent = R(Asking(), Key("Enter")).State;

        var cancelled = R(sent, Key("Esc"));

        Assert.Equal<LauncherEffect>([new LauncherEffect.CancelAsk(1)], cancelled.Effects);
        Assert.Equal(AskStatus.Idle, cancelled.State.Query.Status);
        Assert.Equal("why", cancelled.State.Input);
        Assert.Same(cancelled.State, R(cancelled.State, new LauncherEvent.Ask(1, new HubEvent.Delta("late"))).State);
    }

    [Fact]
    public void HidingOrLeavingAskCancelsTheAnswer()
    {
        var sent = R(Asking(), Key("Enter")).State;

        Assert.Equal<LauncherEffect>([new LauncherEffect.CancelAsk(1)], R(sent, new LauncherEvent.Hidden()).Effects);
        Assert.Equal(new LauncherEffect.CancelAsk(1), R(sent, new LauncherEvent.Tab(null)).Effects[0]);
    }

    [Fact]
    public void NoProviderOpensSettingsAtProviders()
    {
        var sent = R(Asking(), Key("Enter")).State;

        var result = R(sent, new LauncherEvent.Ask(1, new HubEvent.Error("no_provider", "no provider is enabled")));

        Assert.Equal<LauncherEffect>([new LauncherEffect.OpenSettings("providers")], result.Effects);
        Assert.Equal(AskStatus.Error, result.State.Query.Status);
        var display = AskDisplay.From(result.State);
        Assert.True(display.NoProvider);
        Assert.Null(display.Error);
        Assert.Equal("Connect a model to ask questions", AskDisplay.EmptyTitle);
        Assert.Empty(R(sent, new LauncherEvent.Ask(1, new HubEvent.Error("provider_error", "server returned HTTP 401"))).Effects);
    }

    [Fact]
    public void ExplainAttachesTheCaptureAndSendsItWithTheDefaultQuestion()
    {
        var capture = ExplainFeature.Analyze("selected words", "editor");

        var opened = R(new LauncherState { Mode = Mode.Find, Input = "x" }, new LauncherEvent.Captured(capture));

        Assert.Equal((Mode.Query, string.Empty), (opened.State.Mode, opened.State.Input));
        Assert.Equal<LauncherEffect>([new LauncherEffect.LoadThinkingModes()], opened.Effects);
        Assert.Equal<LauncherEffect>([new LauncherEffect.Ask(1, AskService.DefaultQuestion, "selected words")], R(opened.State, Key("Enter")).Effects);
        Assert.Equal("From editor · 14 characters", AskDisplay.From(opened.State).AttachmentHead);

        var removed = R(opened.State, Key("X", ctrl: true, shift: true)).State;
        Assert.Null(removed.Attachment);
        Assert.Empty(R(removed, Key("Enter")).Effects);

        Assert.Equal("No text selected", R(new LauncherState(), new LauncherEvent.Captured(null)).State.Notice);
        Assert.Null(R(new LauncherState { EnabledSources = ["apps"] }, new LauncherEvent.Captured(capture)).State.Mode);
    }

    [Fact]
    public void BlockedTextIsNeverSent()
    {
        var capture = ExplainFeature.Analyze("here: " + FakeKey, "editor");
        Assert.True(capture.Blocked);
        Assert.Equal(string.Empty, capture.Preview);
        Assert.Equal(ExplainFeature.SecretReason, capture.Reason);

        var opened = R(new LauncherState(), new LauncherEvent.Captured(capture)).State;

        Assert.Empty(R(opened with { Input = "what is this" }, Key("Enter")).Effects);
        Assert.Equal(ExplainFeature.SecretReason, AskDisplay.From(opened).AttachmentBody);
    }

    [Fact]
    public void ThePreviewIsCutButTheLengthIsWhole()
    {
        var prose = string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", 100));

        var capture = ExplainFeature.Analyze(prose, "notepad");

        Assert.False(capture.Blocked);
        Assert.Equal(ExplainFeature.PreviewChars, capture.Preview.Length);
        Assert.Equal(prose.Length, capture.Length);
        Assert.Equal(new ExplainCapture(string.Empty, 0, "a", false, null), ExplainFeature.Analyze(null, "a"));
    }

    [Fact]
    public void CtrlTPicksTheNextModelAndShiftTabTheNextEffort()
    {
        var loaded = R(Asking(), new LauncherEvent.ThinkingModesLoaded([Fast, Local], null, "auto")).State;

        var effort = R(loaded, Key("Tab", shift: true));
        Assert.Equal<LauncherEffect>([new LauncherEffect.SetEffort("low")], effort.Effects);
        Assert.Equal<LauncherEffect>([new LauncherEffect.Ask(1, "why", null, "low", null)], R(effort.State, Key("Enter")).Effects);
        Assert.Equal("AI answer · OpenAI · a · low", AskDisplay.From(R(effort.State, Key("Enter")).State).Marker);

        var model = R(effort.State, Key("T", ctrl: true));
        Assert.Equal<LauncherEffect>([new LauncherEffect.SetThinkingMode("ollama/llama")], model.Effects);
        Assert.Empty(R(model.State, Key("Tab", shift: true)).Effects);
        Assert.Equal<LauncherEffect>([new LauncherEffect.Ask(1, "why", null, null, "ollama/llama")], R(model.State, Key("Enter")).Effects);
        Assert.Empty(R(R(Asking(), new LauncherEvent.ThinkingModesLoaded([Local], null, "auto")).State, Key("T", ctrl: true)).Effects);
    }

    [Fact]
    public void CopyAnswerCopiesTheText()
    {
        var sent = R(Asking(), Key("Enter")).State;
        Assert.Empty(R(sent, Key("C", ctrl: true, shift: true)).Effects);

        var answered = R(sent, new LauncherEvent.Ask(1, new HubEvent.Delta("42"))).State;

        Assert.Equal<LauncherEffect>([new LauncherEffect.CopyText("42")], R(answered, Key("C", ctrl: true, shift: true)).Effects);
    }

    [Fact]
    public void TheAskRowNamesTheChosenModel()
    {
        var typed = R(new LauncherState(), new LauncherEvent.Text("why")).State;

        var named = R(typed, new LauncherEvent.ThinkingModesLoaded([Local, Fast], "openai/a", "auto")).State;

        Assert.Equal("Ask OpenAI · a: “why”", named.Items.Single(item => item.Id == "ui:ask").Title);
    }

    // Thinking modes

    [Fact]
    public void ThinkingModesFollowTheEnabledProvidersInOrder()
    {
        var config = new AppConfig();
        config.Providers.Entries["openai"].Enabled = true;
        config.Providers.Entries["openai"].Model = "gpt-a";
        config.Providers.Entries["openai"].Models = ["gpt-b", "gpt-a", " "];
        config.Providers.Entries["ollama"].Enabled = true;
        config.Providers.Entries["ollama"].Models = ["llama"];
        var index = ModelIndex.Empty.With("openai", [new ModelRecord("gpt-a", new ModelCaps(["low", "high"], false, false, null, null))], "t");

        var modes = Thinking.Modes(config, index);

        Assert.Equal(["ollama/llama", "openai/gpt-a", "openai/gpt-b"], modes.Select(m => m.Id));
        Assert.Empty(modes[0].Efforts);
        Assert.True(modes[0].Local);
        Assert.Equal(["low", "high"], modes[1].Efforts);
        Assert.Empty(modes[2].Efforts);
        Assert.Equal("ollama/llama", Thinking.Selected(config, ModelIndex.Empty, modes));
        config.SetPick(ModelRole.Ask, "gone/x");
        Assert.Equal("ollama/llama", Thinking.Selected(config, ModelIndex.Empty, modes));
        config.SetPick(ModelRole.Ask, "openai/gpt-b");
        Assert.Equal("openai/gpt-b", Thinking.Selected(config, ModelIndex.Empty, modes));
        Assert.Empty(Thinking.Modes(new AppConfig(), ModelIndex.Empty));
    }


    [Fact]
    public void EffortsCycleThroughAutoAndTheModelsLevels()
    {
        Assert.Equal("low", Thinking.Next(["low", "high"], "auto"));
        Assert.Equal("auto", Thinking.Next(["low", "high"], "high"));
        Assert.Equal("low", Thinking.Next(["low", "high"], "max"));
        Assert.Null(Thinking.Next([], "auto"));
        Assert.Equal("auto", Thinking.Effective(["low"], "high"));
        Assert.Equal("high", AskService.EffortToSend([Fast], null, "high"));
        Assert.Null(AskService.EffortToSend([Fast], null, "medium"));
        Assert.Null(AskService.EffortToSend([Local], null, "high"));
    }

    // The ask path

    [Fact]
    public void ASecretOrAnEmptyHubIsRefusedBeforeAnyProvider()
    {
        Assert.Equal("secret_blocked", AskService.Refusal("hello", FakeKey, false)?.Code);
        Assert.Equal("secret_blocked", AskService.Refusal(FakeKey, null, true)?.Code);
        Assert.Equal("no_provider", AskService.Refusal("hello", null, true)?.Code);
        Assert.Null(AskService.Refusal("hello", null, false));
    }

    [Fact]
    public async Task TheQuestionGoesFirstAndTheAttachmentAfterIt()
    {
        var provider = new FakeProvider("ollama", "fine");
        using var service = Service(provider);
        List<HubEvent> events = [];

        await service.Ask(1, "Explain this", "some text", null, null, events.Add, TestContext.Current.CancellationToken);

        Assert.Equal("Explain this\n\nsome text", provider.Requests.Single().Messages.Single().Content);
        Assert.Equal<HubEvent>([new HubEvent.Started("ollama", "m"), new HubEvent.Delta("fine"), new HubEvent.Done("ollama")], events);
    }

    [Fact]
    public async Task ASecretNeverReachesTheProvider()
    {
        var provider = new FakeProvider("ollama", "x");
        using var service = Service(provider);
        List<HubEvent> events = [];

        await service.Ask(1, "what is " + FakeKey, null, null, null, events.Add, TestContext.Current.CancellationToken);

        Assert.Empty(provider.Requests);
        Assert.Equal("secret_blocked", Assert.IsType<HubEvent.Error>(Assert.Single(events)).Code);
    }

    [Fact]
    public async Task AskOffOrNoProviderSendsNothing()
    {
        var config = new AppConfig();
        config.Modes.Query.Enabled = false;
        var provider = new FakeProvider("ollama", "x");
        using var off = new AskService(() => config, _ => new ProviderHub([provider]));
        List<HubEvent> events = [];

        await off.Ask(1, "hi", null, null, null, events.Add, TestContext.Current.CancellationToken);

        Assert.Equal(new HubEvent.Error("mode_disabled", AskService.ModeOff), Assert.Single(events));
        Assert.Empty(provider.Requests);

        using var empty = new AskService(() => new AppConfig(), _ => new ProviderHub([]));
        events.Clear();
        await empty.Ask(1, "hi", null, null, null, events.Add, TestContext.Current.CancellationToken);
        Assert.Equal("no_provider", Assert.IsType<HubEvent.Error>(Assert.Single(events)).Code);
    }

    [Fact]
    public async Task CancelStopsTheAskWithNoMoreEvents()
    {
        var provider = new FakeProvider("ollama", hang: true);
        using var service = Service(provider);
        List<HubEvent> events = [];

        var ask = service.Ask(4, "hi", null, null, null, events.Add, TestContext.Current.CancellationToken);
        await provider.Waiting.Task.WaitAsync(TestContext.Current.CancellationToken);
        service.Cancel(3);
        service.Cancel(4);
        await ask.WaitAsync(TestContext.Current.CancellationToken);

        Assert.Equal<HubEvent>([new HubEvent.Started("ollama", "m")], events);
    }

    private static AskService Service(FakeProvider provider) => new(() => new AppConfig(), _ => new ProviderHub([provider]));

    private sealed class FakeProvider(string id, string? text = null, bool hang = false) : IChatProvider
    {
        public ProviderSpec Spec { get; } = new(id, WireKind.OpenAi, new Uri("http://localhost:1"), "m", null, false);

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

            yield return new ProviderDelta.Done(new ProviderUsage(1, 1));
        }
    }
}
