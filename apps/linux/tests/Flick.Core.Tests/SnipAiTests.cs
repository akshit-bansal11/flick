namespace Flick;

/// <summary>Text to AI and Screenshot to AI before and after the provider (the tests of <c>snip_ai.rs</c>).</summary>
public class SnipAiTests
{
    // Built at run time so no key-shaped literal sits in the source.
    private static readonly string FakeKey = "sk-" + string.Concat(Enumerable.Repeat("aB3xK9mQ", 5));

    private static readonly SnipAiResult Seed = new("read text", null, string.Empty, string.Empty, string.Empty, true);

    [Fact]
    public void TheTextRequestWrapsTheReadText()
    {
        var request = SnipAi.Request("Translate into French.", "Hallo");
        var message = Assert.Single(request.Messages);
        Assert.Equal("Translate into French.\n\n<snip>\nHallo\n</snip>", message.Content);
        Assert.Empty(message.Images);
        Assert.Equal(SnipAi.System, request.System);
        Assert.Equal(SnipAi.MaxTokens, request.MaxTokens);
    }

    [Fact]
    public void TheShotRequestCarriesTheImageAndNoReadText()
    {
        var message = Assert.Single(SnipAi.Request("Describe.", null, new PngImage("AAAA")).Messages);
        Assert.Equal("Describe.", message.Content);
        Assert.Equal(new PngImage("AAAA"), Assert.Single(message.Images));
        Assert.Empty(message.Videos);
    }

    [Fact]
    public void MediaRolesNeedAModelAndTextGoesToTheProvidersInOrder()
    {
        var none = new ModelRoute.None();
        Assert.Equal("no_model", SnipAi.Usable(none, ModelRole.SnipImage)?.Code);
        Assert.Contains("reads images", SnipAi.Usable(none, ModelRole.SnipImage)?.Message, StringComparison.Ordinal);
        Assert.Contains("reads video", SnipAi.Usable(none, ModelRole.SnipVideo)?.Message, StringComparison.Ordinal);
        Assert.Null(SnipAi.Usable(none, ModelRole.SnipText));
        Assert.Null(SnipAi.Usable(new ModelRoute.Auto("openai", "cheap"), ModelRole.SnipImage));
        Assert.Equal(SnipFix.Models, SnipAi.Usable(none, ModelRole.SnipImage)?.Fix);
    }

    [Fact]
    public void SecretTextIsBlockedBeforeAnyProvider()
    {
        Assert.Equal(SnipAi.SecretBlocked, SnipAi.CheckText("token " + FakeKey, out _));
        Assert.Equal(SnipError.NoText, SnipAi.CheckText(" \n ", out _));
        Assert.Null(SnipAi.CheckText("  Guten Tag \n", out var clean));
        Assert.Equal("Guten Tag", clean);
        Assert.Equal(SnipFix.Again, SnipAi.SecretBlocked.Fix);
    }

    [Fact]
    public void TheImageGateRetriesWithForceButNeverSendsASecret()
    {
        Assert.Null(SnipAi.ImageGate(force: false, "a menu"));
        Assert.Null(SnipAi.ImageGate(force: false, string.Empty));
        Assert.Equal(SnipAi.Unchecked, SnipAi.ImageGate(force: false, null));
        Assert.Null(SnipAi.ImageGate(force: true, null));
        Assert.Equal(SnipAi.SecretBlocked, SnipAi.ImageGate(force: true, FakeKey));
        Assert.Equal(SnipFix.Force, SnipAi.Unchecked.Fix);
    }

    [Fact]
    public void TheAnswerAndItsModelAreKept()
    {
        HubEvent[] events = [new HubEvent.Started("openai", "gpt-x"), new HubEvent.Delta("Bon"), new HubEvent.Delta("jour"), new HubEvent.Done("openai")];
        Assert.Null(SnipAi.Collect(events, Seed with { Auto = false }, out var answer));
        Assert.Equal(new SnipAiResult("read text", null, "Bonjour", "openai", "gpt-x", false), answer);
        Assert.Equal("AI generated · openai · gpt-x", answer?.Disclosure);
    }

    [Fact]
    public void AFallbackDropsTheModelAndErrorsKeepTheProviderMessage()
    {
        HubEvent[] fellBack = [new HubEvent.Started("a", "m"), new HubEvent.Fallback("a", "b", "rate limited"), new HubEvent.Delta("x"), new HubEvent.Done("b")];
        Assert.Null(SnipAi.Collect(fellBack, Seed, out var answer));
        Assert.Equal(("b", string.Empty, "AI generated · b"), (answer?.Provider, answer?.Model, answer?.Disclosure));

        HubEvent[] failed = [new HubEvent.Started("a", "m"), new HubEvent.Error("provider", "model not found")];
        var error = SnipAi.Collect(failed, Seed, out var none);
        Assert.Null(none);
        Assert.Equal(new SnipError("provider", "model not found"), error);
        Assert.Equal(SnipFix.Providers, error?.Fix);
        Assert.Equal("Open Providers", SnipError.FixLabel(SnipFix.Providers));
    }

    [Fact]
    public void AStreamWithNoDoneWasStopped()
    {
        Assert.Equal(SnipError.Cancelled.Code, SnipAi.Collect([new HubEvent.Delta("half")], Seed, out var none)?.Code);
        Assert.Null(none);
    }
}
