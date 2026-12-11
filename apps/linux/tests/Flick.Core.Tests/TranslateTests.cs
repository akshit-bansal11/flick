using System.Text.Json.Nodes;

namespace Flick;

/// <summary>Translate (<c>?=</c>): the checks before the hub, the request, the reply, the gate, and the reducer (one request per Enter).</summary>
public class TranslateTests
{
    private const string Reply = "{\"original\":\"hola\",\"source_language\":\"Spanish\",\"strict\":\"hello\",\"conversational\":\"hi\"}";

    private static readonly SnipTranslated Hello = new("hola", "Spanish", "English", "hello", "hi", "a", "m1");

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    // A hub stand-in that counts requests and plays back fixed events.
    private sealed class StubHub(params HubEvent[] events)
    {
        public List<ChatRequest> Requests { get; } = [];

        public Task Send(ChatRequest request, Action<HubEvent> emit, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            foreach (var ev in events)
            {
                emit(ev);
            }

            return Task.CompletedTask;
        }
    }

    private static LauncherResult R(LauncherState state, LauncherEvent ev) => LauncherReducer.Reduce(state, ev);

    private static LauncherEvent.Key Key(string name, bool ctrl = false, bool shift = false) => new(new KeyInput(name, ctrl, false, shift));

    private static LauncherState InTranslate(string input) => new() { Mode = Mode.Translate, Input = input };

    private static string FakeKey() => "sk-" + string.Concat(Enumerable.Repeat("aB3xK9mQ", 5));

    [Fact]
    public void EmptyAndTooLongTextIsRefused()
    {
        Assert.Equal("empty", TextTranslate.Check("   ", out _)?.Code);
        var tooLong = TextTranslate.Check(new string('a', TextTranslate.MaxChars + 1), out _);
        Assert.Equal("too_long", tooLong?.Code);
        Assert.Equal("The text is longer than 4,000 characters. Translate a shorter part.", tooLong?.Message);
        Assert.Null(TextTranslate.Check(string.Concat(Enumerable.Repeat("\U0001F600", TextTranslate.MaxChars)), out var emoji));
        Assert.Equal(TextTranslate.MaxChars * 2, emoji.Length);
    }

    [Fact]
    public void PlainTextIsTrimmed()
    {
        Assert.Null(TextTranslate.Check("  hola mundo \n", out var trimmed));
        Assert.Equal("hola mundo", trimmed);
    }

    [Fact]
    public async Task SecretTextIsBlockedBeforeTheHub()
    {
        var hub = new StubHub(new HubEvent.Done("a"));
        var key = FakeKey();
        var reply = await TextTranslate.Run(1, "translate " + key, true, "English", hub.Send, TestContext.Current.CancellationToken);
        var failed = Assert.IsType<LauncherEvent.TranslateFailed>(reply);
        Assert.Equal("secret_blocked", failed.Code);
        Assert.DoesNotContain(key, failed.Message, StringComparison.Ordinal);
        Assert.Empty(hub.Requests);
    }

    [Fact]
    public async Task TheGateRefusesWhileTranslateIsOff()
    {
        var hub = new StubHub(new HubEvent.Done("a"));
        var reply = await TextTranslate.Run(1, "hola", false, "English", hub.Send, TestContext.Current.CancellationToken);
        Assert.Equal("mode_disabled", Assert.IsType<LauncherEvent.TranslateFailed>(reply).Code);
        Assert.Empty(hub.Requests);
    }

    [Fact]
    public async Task AFinishedReplyIsTranslatedFromTheTypedText()
    {
        var hub = new StubHub(new HubEvent.Started("a", "m1"), new HubEvent.Delta(Reply), new HubEvent.Done("a"));
        var reply = await TextTranslate.Run(4, " hola ", true, "English", hub.Send, TestContext.Current.CancellationToken);
        var done = Assert.IsType<LauncherEvent.Translated>(reply);
        Assert.Equal(4, done.Token);
        Assert.Equal(Hello, done.Value);
        var request = Assert.Single(hub.Requests);
        var message = Assert.Single(request.Messages);
        Assert.Equal("<snip>\nhola\n</snip>", message.Content);
        Assert.Empty(message.Images);
        Assert.Equal(SnipTranslate.Instructions("English"), request.System);
        Assert.Equal(SnipTranslate.MaxTokens, request.MaxTokens);
    }

    [Fact]
    public void HubFailuresMapToTheTypedWording()
    {
        IReadOnlyList<HubEvent> fell = [new HubEvent.Fallback("a", "b", "network error: dns"), new HubEvent.Error("all_failed", "every provider failed")];
        Assert.Equal(new SnipError("offline", "You're offline. The text was not sent."), TextTranslate.Finish(fell, "x", "English", out _));
        Assert.Equal(SnipError.NoProvider, TextTranslate.Finish([new HubEvent.Error("no_provider", "none")], "x", "English", out _));
        Assert.Equal(SnipError.Cancelled, TextTranslate.Finish([new HubEvent.Started("a", "m")], "x", "English", out _));
        Assert.Null(TextTranslate.Finish([new HubEvent.TextOnly("a"), new HubEvent.Delta(Reply), new HubEvent.Done("a")], "hola", "English", out var result));
        Assert.Equal("hi", result?.Conversational);
    }

    [Fact]
    public void TheFeatureOnlyGates()
    {
        var feature = new TranslateFeature();
        Assert.False(feature.IsRunning);
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new NullSink(), new TaskScope()));
        Assert.True(feature.IsRunning);
        Assert.Empty(feature.Modes);
        Assert.Empty(feature.Query(new Input("?=hola", "hola", SearchMode.Query, 1)));
        feature.Stop();
        Assert.False(feature.IsRunning);
        Assert.Equal("translate", feature.Id);
        Assert.True(feature.DefaultEnabled);
        Assert.Contains("translate", Mode.Translate.Search().Needs);
    }

    [Fact]
    public void KeystrokesSendNothing()
    {
        var result = R(InTranslate("hol"), new LauncherEvent.Text("hola"));
        Assert.Empty(result.Effects);
        Assert.Equal(TranslateStatus.Idle, result.State.Translate.Status);
    }

    [Fact]
    public void EnterSendsOnceAndAgainWhileBusyDoesNothing()
    {
        var sent = R(InTranslate(" hola "), Key("Enter"));
        Assert.Equal(new LauncherEffect.Translate(1, "hola"), Assert.Single(sent.Effects));
        Assert.Equal(TranslateStatus.Busy, sent.State.Translate.Status);
        Assert.Empty(R(sent.State, Key("Enter")).Effects);
        Assert.Empty(R(InTranslate("  "), Key("Enter")).Effects);
    }

    [Fact]
    public void AStaleReplyIsDroppedAndTheLiveOneShows()
    {
        var first = R(InTranslate("hola"), Key("Enter")).State;
        var second = R(first with { Input = "adios" }, Key("Enter")).State;
        Assert.Equal(2, second.Translate.Token);
        Assert.Same(second, R(second, new LauncherEvent.Translated(1, Hello)).State);
        Assert.Same(second, R(second, new LauncherEvent.TranslateFailed(1, "provider", "x")).State);
        var shown = R(second, new LauncherEvent.Translated(2, Hello)).State;
        Assert.Equal(TranslateStatus.Done, shown.Translate.Status);
        Assert.Equal(Hello, shown.Translate.Result);
    }

    [Fact]
    public void SecondEnterCopiesNaturalAndCtrlShiftCCopiesLiteral()
    {
        var sent = R(InTranslate("hola"), Key("Enter")).State;
        var shown = R(sent, new LauncherEvent.Translated(1, Hello)).State;
        var natural = R(shown, Key("Enter"));
        Assert.Equal(new LauncherEffect.CopyText("hi"), Assert.Single(natural.Effects));
        Assert.Equal(TranslatePart.Natural, natural.State.Translate.CopiedPart);
        var literal = R(shown, Key("C", ctrl: true, shift: true));
        Assert.Equal(new LauncherEffect.CopyText("hello"), Assert.Single(literal.Effects));
        Assert.Equal(TranslatePart.Literal, literal.State.Translate.CopiedPart);
        Assert.Empty(R(sent, Key("C", ctrl: true, shift: true)).Effects);
    }

    [Fact]
    public void NoProviderOpensSettingsAndOtherErrorsShow()
    {
        var sent = R(InTranslate("hola"), Key("Enter")).State;
        var none = R(sent, new LauncherEvent.TranslateFailed(1, "no_provider", SnipError.NoProvider.Message));
        Assert.Equal(new LauncherEffect.OpenSettings("providers"), Assert.Single(none.Effects));
        var blocked = R(sent, new LauncherEvent.TranslateFailed(1, "secret_blocked", "The text looks like a secret or API key, so it was not sent."));
        Assert.Empty(blocked.Effects);
        Assert.Equal(TranslateStatus.Error, blocked.State.Translate.Status);
        Assert.Equal("secret_blocked", blocked.State.Translate.ErrorCode);
    }

    [Fact]
    public void EscHidingAndLeavingCancelTheRequest()
    {
        var sent = R(InTranslate("hola"), Key("Enter")).State;
        var esc = R(sent, Key("Esc"));
        Assert.Equal(new LauncherEffect.CancelTranslate(), Assert.Single(esc.Effects));
        Assert.Equal(TranslateStatus.Idle, esc.State.Translate.Status);
        Assert.Equal(1, esc.State.Translate.Token);
        Assert.Contains(new LauncherEffect.CancelTranslate(), R(sent, new LauncherEvent.Hidden()).Effects);
        Assert.Contains(new LauncherEffect.CancelTranslate(), R(sent, new LauncherEvent.Tab(Mode.Find)).Effects);
        Assert.Equal(1, R(sent, new LauncherEvent.Hidden()).State.Translate.Token);
    }
}
