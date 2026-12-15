namespace Flick;

public sealed class ModelPickTests
{
    private static ModelCaps Caps(double? priceIn = null, double? priceOut = null, bool image = false, bool video = false, params string[] efforts) =>
        new(efforts, image, video, priceIn, priceOut);

    private static ModelIndex Index() => ModelIndex.Empty.With(
        "openai",
        [
            new ModelRecord("dear", Caps(5, 5, image: true)),
            new ModelRecord("cheap", Caps(0.15, 0.6, false, false, "low", "high")),
            new ModelRecord("mystery", Caps()),
            new ModelRecord("free", Caps(0, 0)),
        ],
        "2026-12-15T08:00:00Z");

    private static AppConfig Enabled()
    {
        var config = new AppConfig();
        config.Providers.Entries["openai"].Enabled = true;
        return config;
    }

    [Fact]
    public void PicksAreCheckedAndSetAndCleared()
    {
        var config = new AppConfig();
        var index = Index();

        Assert.Equal("That provider is not enabled.", Assert.Throws<FeatureException>(() => ModelPickRows.Pick(config, index, ModelRole.Translate, "openai/cheap")).Message);
        config.Providers.Entries["openai"].Enabled = true;
        Assert.Equal("That model is not in the list.", Assert.Throws<FeatureException>(() => ModelPickRows.Pick(config, index, ModelRole.Translate, "openai/gone")).Message);
        Assert.Equal("The pick is <provider>/<model>.", Assert.Throws<FeatureException>(() => ModelPickRows.Pick(config, index, ModelRole.Translate, "nonsense")).Message);
        Assert.Equal("That provider is not enabled.", Assert.Throws<FeatureException>(() => ModelPickRows.Pick(config, index, ModelRole.Translate, "nope/cheap")).Message);

        ModelPickRows.Pick(config, index, ModelRole.Translate, "openai/cheap");
        ModelPickRows.Pick(config, index, ModelRole.Ask, "openai/dear");
        Assert.Equal("openai/cheap", config.Models.Translate);
        Assert.Equal("openai/dear", config.Modes.Query.ThinkingMode);

        ModelPickRows.Pick(config, index, ModelRole.Translate, null);
        Assert.Null(config.Models.Translate);
    }

    [Fact]
    public void ModelsListCheapestFirstWithUnknownPricesLast()
    {
        var groups = ModelPickRows.Groups(Enabled(), Index());

        var group = Assert.Single(groups);
        Assert.Equal("openai", group.ProviderId);
        Assert.Equal(["openai/free", "openai/cheap", "openai/dear", "openai/mystery"], group.Models.Select(m => m.Value));
        Assert.Empty(ModelPickRows.Groups(new AppConfig(), Index()));
        Assert.Empty(ModelPickRows.Groups(Enabled(), ModelIndex.Empty));
    }

    [Fact]
    public void OptionsNamePriceAndCapabilities()
    {
        Assert.Equal("m (price unknown)", ModelPickRows.OptionText(new ModelRecord("m", Caps())));
        Assert.Equal("m (free)", ModelPickRows.OptionText(new ModelRecord("m", Caps(0, 0))));
        Assert.Equal("m ($0.15 in, $0.6 out per 1M tokens, effort low/high)", ModelPickRows.OptionText(new ModelRecord("m", Caps(0.15, 0.6, false, false, "low", "high"))));
        Assert.Equal("m ($5 in, $5 out per 1M tokens, img, video)", ModelPickRows.OptionText(new ModelRecord("m", Caps(5, 5, image: true, video: true))));
        Assert.Equal("m ($1.235 in, $0 out per 1M tokens)", ModelPickRows.OptionText(new ModelRecord("m", Caps(1.23456, null))));
    }

    [Fact]
    public void AutoNamesTheCheapestOrWhyThereIsNone()
    {
        var config = Enabled();
        var index = Index();
        var groups = ModelPickRows.Groups(config, index);

        Assert.StartsWith("Auto: OpenAI · free (free)", ModelPickRows.AutoText(config, index, groups, ModelRole.Ask), StringComparison.Ordinal);
        Assert.StartsWith("Auto: OpenAI · dear", ModelPickRows.AutoText(config, index, groups, ModelRole.SnipImage), StringComparison.Ordinal);
        Assert.Equal("Auto: none. No video-capable model among your providers.", ModelPickRows.AutoText(config, index, groups, ModelRole.SnipVideo));
        Assert.Equal("Auto: none. Add a provider in Providers first.", ModelPickRows.AutoText(new AppConfig(), ModelIndex.Empty, [], ModelRole.Ask));
    }

    [Fact]
    public void AModelThatLacksWhatTheRoleSendsGetsANote()
    {
        Assert.Contains("images", ModelPickRows.Warning(ModelRole.SnipImage, Caps())!, StringComparison.Ordinal);
        Assert.Contains("video", ModelPickRows.Warning(ModelRole.SnipVideo, Caps(image: true))!, StringComparison.Ordinal);
        Assert.Null(ModelPickRows.Warning(ModelRole.SnipImage, Caps(image: true)));
        Assert.Null(ModelPickRows.Warning(ModelRole.Ask, Caps()));
        Assert.Null(ModelPickRows.Warning(ModelRole.SnipImage, null));
    }

    [Fact]
    public void TheProvidersPageSaysWhatWasDetected()
    {
        Assert.Null(ModelPickRows.DetectionText(null));
        Assert.Null(ModelPickRows.DetectionText([]));
        Assert.Equal("4 models detected, 1 read images, 0 read video.", ModelPickRows.DetectionText(Index().Providers["openai"]));
        Assert.Equal("4 models, updated 2026-12-15.", ModelPickRows.Detected(Assert.Single(ModelPickRows.Groups(Enabled(), Index()))));
    }

    [Fact]
    public void TheModelsPageSitsBetweenProvidersAndTheEngine()
    {
        Assert.Equal("models", SettingsPage.Models.Id());
        Assert.Equal("Models", SettingsPage.Models.Label());
        Assert.Equal("AI", SettingsPage.Models.Group());
        Assert.Equal(SettingsPage.Models, SettingsPage.Providers.Step(1));
        Assert.Equal(SettingsPage.Engine, SettingsPage.Models.Step(1));
        Assert.Equal(SettingsPage.Models, SettingsPages.Resolve("models", SettingsPage.General));
    }

    [Fact]
    public void AskKeysAreSetResetAndRefusedInWords()
    {
        var config = new AppConfig();

        AskKeyRules.Set(config, "model", "Ctrl+M");
        Assert.Equal("Ctrl+M", config.Keys["model"]);
        Assert.Equal("Next effort", Assert.Throws<FeatureException>(() => AskKeyRules.Set(config, "model", "Shift+Tab")).Message.Split('“', '”')[1]);
        Assert.Equal("Ctrl+M", config.Keys["model"]);
        Assert.Equal("The window system or the text box already uses that combination.", Assert.Throws<FeatureException>(() => AskKeyRules.Set(config, "effort", "Ctrl+V")).Message);
        Assert.Equal("That key cannot be changed.", Assert.Throws<FeatureException>(() => AskKeyRules.Set(config, "open", "Ctrl+O")).Message);

        AskKeyRules.Set(config, "model", string.Empty);
        Assert.Empty(config.Keys);
        Assert.Equal("Ctrl+T", Shortcuts.DefaultKeys("model"));
    }
}
