using Tomlyn.Model;

namespace Flick;

/// <summary>The Snip feature's rows and options, and Ask carrying a snip as an image.</summary>
public class SnipFeatureTests
{
    private static IReadOnlyList<Item> Query(SnipFeature feature, string text) => feature.Query(new Input(text, text, SearchMode.Command, 1));

    [Fact]
    public async Task ARowStartsItsModeAndHidesTheBar()
    {
        var started = new List<SnipMode>();
        var feature = new SnipFeature(Availability.Yes, started.Add);
        var row = Assert.Single(Query(feature, "translate"));
        Assert.Equal("snip:translate", row.Id);
        var outcome = await feature.Execute(row, new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken);
        Assert.IsType<Outcome.HideLauncher>(outcome);
        SnipMode[] once = [SnipMode.Translate];
        Assert.Equal(once, started);
        Assert.Contains(Query(feature, "eyedropper"), item => item.Id == "snip:colour");
        Assert.Empty(Query(feature, "  "));
        Assert.DoesNotContain(Query(feature, "snip"), item => item.Id.Contains("copy", StringComparison.Ordinal));
    }

    [Fact]
    public void OptionsHaveDefaultsAndNoCopyTextHotkey()
    {
        var defaults = SnipOptions.From(new TomlTable());
        Assert.Equal(SnipOptions.DefaultLanguage, defaults.TargetLanguage);
        SnipMode[] keyed = [SnipMode.Translate, SnipMode.Ask, SnipMode.Colour];
        Assert.Equal(keyed, defaults.Hotkeys.Select(h => h.Mode));
        var set = SnipOptions.From(new TomlTable { ["target_language"] = "French", ["colour_hotkey"] = "Ctrl+Alt+P", ["copy_hotkey"] = "Ctrl+Alt+C" });
        Assert.Equal("French", set.TargetLanguage);
        Assert.Equal((SnipMode.Colour, "Ctrl+Alt+P"), set.Hotkeys[2]);
        Assert.DoesNotContain(new SnipFeature(Availability.Yes, _ => { }).SettingsSchema.Fields, f => f.Key is "copy_hotkey" or "text_only");
    }

    [Fact]
    public void AskSendsTheSnipAsAnImageWithNoText()
    {
        var image = new PngImage("iVBO");
        var request = AskService.Request(AskService.DefaultQuestion, null, null, 1024, image);
        var message = Assert.Single(request.Messages);
        Assert.Equal(AskService.DefaultQuestion, message.Content);
        Assert.Equal(image, Assert.Single(message.Images));
        Assert.Empty(Assert.Single(AskService.Request("hi", "text", null, 1024).Messages).Images);
    }
}
