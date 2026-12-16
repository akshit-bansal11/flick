using Tomlyn.Model;

namespace Flick;

/// <summary>The Snip feature's rows, its per-function switches and hotkeys, and the Linux hotkey bindings.</summary>
public class SnipFeatureTests
{
    private static IReadOnlyList<Item> Query(SnipFeature feature, string text) => feature.Query(new Input(text, text, SearchMode.Command, 1));

    private static SnipFeature Feature(List<SnipFn> started, Func<SnipFn, string?>? unavailable = null) =>
        new(Availability.Yes, unavailable ?? (fn => TextOcr.Unavailable(fn, tesseract: true, recorder: null)), started.Add);

    [Fact]
    public async Task ARowStartsItsFunctionAndHidesTheBar()
    {
        var started = new List<SnipFn>();
        var feature = Feature(started);
        var row = Query(feature, "screenshot").Single(item => item.Id == "snip:shot");
        var outcome = await feature.Execute(row, new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken);
        Assert.IsType<Outcome.HideLauncher>(outcome);
        SnipFn[] once = [SnipFn.Shot];
        Assert.Equal(once, started);
        Assert.Contains(Query(feature, "eyedropper"), item => item.Id == "snip:colour");
        Assert.Contains(Query(feature, "ocr"), item => item.Id == "snip:text");
        Assert.Empty(Query(feature, "  "));
    }

    [Fact]
    public void FunctionsThisSessionCannotRunHaveNoRow()
    {
        var feature = Feature([], fn => TextOcr.Unavailable(fn, tesseract: false, recorder: "Install ffmpeg"));
        Assert.DoesNotContain(Query(feature, "copy text"), item => item.Id == "snip:text");
        Assert.DoesNotContain(Query(feature, "record"), item => item.Id == "snip:record");
        Assert.DoesNotContain(Query(feature, "translate"), item => item.Id.StartsWith("snip:ai", StringComparison.Ordinal));
        Assert.Contains(Query(Feature([]), "record"), item => item.Id == "snip:record");
    }

    [Fact]
    public void LinuxBindsTheHotkeysOfItsFunctionsAndRecordClashes()
    {
        var config = AppConfig.Parse(string.Empty);
        var ids = SnipFeature.Linux.Select(fn => fn.Id() + "_hotkey").ToList();
        Assert.Equal(["text_hotkey", "shot_hotkey", "colour_hotkey", "record_hotkey"], ids.Take(4));
        Assert.Equal(ids, HotkeySettings.Bindings(config).Select(b => b.Id).TakeLast(ids.Count));
        HotkeySettings.Set(string.Empty, "colour_hotkey", config);
        Assert.Equal(string.Empty, SnipOptions.From(config.Features["snip"]).Hotkey(SnipFn.Colour));
        Assert.Equal("This shortcut is used for Snip Record.", HotkeySettings.Validate("Alt+Shift+R", "shot_hotkey", config));
        HotkeySettings.Set("Ctrl+Alt+R", "record_hotkey", config);
        Assert.Equal("Ctrl+Alt+R", SnipOptions.From(config.Features["snip"]).Hotkey(SnipFn.Record));
    }

    [Fact]
    public void StoreKeepsTheOtherKeys()
    {
        var config = AppConfig.Parse(string.Empty);
        config.Features["snip"] = new TomlTable { ["enabled"] = true, ["shot_format"] = "bmp" };
        SnipOptions.Store(config, "colour_format", "rgb");
        SnipFiles.SetFolder(config, " /srv/caps ");
        var options = SnipOptions.From(config.Features["snip"]);
        Assert.Equal("bmp", options.ShotFormat);
        Assert.Equal("rgb", options.ColourFormat);
        Assert.Equal("/srv/caps", options.Folder);
        Assert.True((bool)config.Features["snip"]["enabled"]);
    }
}
