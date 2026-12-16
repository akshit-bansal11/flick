namespace Flick;

// Windows: apps/desktop/src/tour/steps.ts (ids, order, navigation) and apps/desktop/src/firstrun/Detect.tsx (titles, the pick).
public class OnboardingTests
{
    [Fact]
    public void TheTourHasTheWindowsStepsInOrder()
    {
        string[] ids = ["open", "plain", "find", "commands", "calc", "ask", "explain", "snip", "around", "themes", "done"];
        Assert.Equal(ids, Onboarding.Steps.Select(step => step.Id));
        Assert.Equal(TourHotkey.Launcher, Onboarding.Steps[0].Hotkey);
        Assert.Equal(TourHotkey.Explain, Onboarding.Steps.Single(step => step.Id == "explain").Hotkey);
        Assert.All(Onboarding.Steps, step => Assert.DoesNotContain("Windows", step.Body, StringComparison.Ordinal));
    }

    [Fact]
    public void TheSnipStepNamesTheDefaultKeysAndLeavesAiOff()
    {
        var snip = Onboarding.Steps.Single(step => step.Id == "snip");
        var defaults = new[] { SnipFn.Text, SnipFn.Shot, SnipFn.Colour, SnipFn.Record }.Select(fn => SnipOptions.From(new Tomlyn.Model.TomlTable()).Hotkey(fn));
        Assert.Equal(defaults, snip.Keys);
        Assert.All(snip.Keys, key => Assert.Contains(key, snip.Body, StringComparison.Ordinal));
        Assert.Contains("The AI functions are optional and off.", snip.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheKeysStepThroughAndEndAfterTheLast()
    {
        var last = Onboarding.Steps.Count - 1;
        Assert.Equal(1, Onboarding.Next(0));
        Assert.Null(Onboarding.Next(last));
        Assert.Equal(0, Onboarding.Previous(0));
        Assert.Equal(last - 1, Onboarding.Previous(last));
    }

    [Fact]
    public void FoundServersAreOfferedWithTheirModels()
    {
        var offers = Onboarding.Offers(
        [
            new DetectedServer("ollama", "http://localhost:11434/v1", ["llama3", "qwen"]),
            new DetectedServer("llamacpp", "http://localhost:8080/v1", []),
        ]);

        Assert.Equal(new ServerOffer("ollama", "Ollama", "llama3, qwen"), offers[0]);
        Assert.Equal(new ServerOffer("llamacpp", "llama.cpp server", "No models listed"), offers[1]);
        Assert.Empty(Onboarding.Offers([]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PickingAServerEnablesOnlyItAndNeverTouchesAsk(bool askOn)
    {
        var config = new AppConfig();
        config.Modes.Query.Enabled = askOn;

        Onboarding.Choose(null, "ollama", config);
        Assert.True(ProviderSettings.Entry(config, "ollama")!.Enabled);

        Onboarding.Choose("ollama", "lmstudio", config);
        Assert.True(ProviderSettings.Entry(config, "lmstudio")!.Enabled);
        Assert.False(ProviderSettings.Entry(config, "ollama")!.Enabled);

        Onboarding.Choose("lmstudio", null, config);
        Assert.False(ProviderSettings.Entry(config, "lmstudio")!.Enabled);
        Assert.Equal(askOn, config.Modes.Query.Enabled);
    }
}
