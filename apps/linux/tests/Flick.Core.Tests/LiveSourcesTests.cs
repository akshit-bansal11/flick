namespace Flick;

public sealed class LiveSourcesTests
{
    private static readonly string[] Running = ["apps", "translate", "math"];

    [Fact]
    public void WithoutAProviderNeitherAskNorTranslateIsOffered()
    {
        var config = new AppConfig();

        Assert.False(LiveSources.HasProvider(config));
        Assert.Equal<string>(["apps", "math"], LiveSources.Of(config, Running));
    }

    [Fact]
    public void AProviderBringsBackTranslateAndAsk()
    {
        var config = new AppConfig();
        config.Providers.Entries["ollama"].Enabled = true;

        Assert.Equal<string>(["apps", "translate", "math", "ask"], LiveSources.Of(config, Running));
    }

    [Fact]
    public void AskNeedsItsModeOnToo()
    {
        var config = new AppConfig();
        config.Providers.Entries["ollama"].Enabled = true;
        config.Modes.Query.Enabled = false;

        Assert.Equal<string>(["apps", "translate", "math"], LiveSources.Of(config, Running));
    }
}
