using System.Text.Json;
using Flick.Ui.Bar;

namespace Flick;

public class E2eStateTests
{
    [Fact]
    public void TheSnapshotHoldsWhatTheBarShows()
    {
        var view = new BarView("2+2", Mode.Calc, [new Item("math:1", ItemKind.Result, "4", "math")], 0, "Copied");

        using var doc = JsonDocument.Parse(E2eState.Json(view, shown: true, "Dark Modern"));
        var root = doc.RootElement;

        Assert.True(root.GetProperty("shown").GetBoolean());
        Assert.Equal("Calc", root.GetProperty("mode").GetString());
        Assert.Equal("2+2", root.GetProperty("input").GetString());
        Assert.Equal(1, root.GetProperty("rows").GetArrayLength());
        Assert.Equal("4", root.GetProperty("rows")[0].GetString());
        Assert.Equal(0, root.GetProperty("selected").GetInt32());
        Assert.Equal("Copied", root.GetProperty("notice").GetString());
        Assert.False(root.GetProperty("noProvider").GetBoolean());
        Assert.Equal("Dark Modern", root.GetProperty("theme").GetString());
    }

    [Fact]
    public void TheAllTabIsSearchAndAHiddenBarSaysSo()
    {
        using var doc = JsonDocument.Parse(E2eState.Json(BarView.Empty, shown: false, string.Empty));
        var root = doc.RootElement;

        Assert.False(root.GetProperty("shown").GetBoolean());
        Assert.Equal("Search", root.GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("notice").ValueKind);
    }

    [Fact]
    public void ClipboardRowsAreNeverWritten()
    {
        Item[] items =
        [
            new("clip:1", ItemKind.Clip, "copied secret text", "clipboard"),
            new("emoji:1", ItemKind.Symbol, "smile", "emoji"),
        ];
        var json = E2eState.Json(new BarView(string.Empty, null, items, 0, null), shown: true, "Light Modern");

        Assert.DoesNotContain("copied secret", json, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(1, doc.RootElement.GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public void WriteReplacesTheFileAndLeavesNoTemporary()
    {
        using var folder = new TempFolder();
        var path = folder.File("state.json");

        E2eState.Write(path, "{\"a\":1}");
        E2eState.Write(path, "{\"a\":2}");

        Assert.Equal("{\"a\":2}", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void WriteToAMissingFolderDoesNotThrow()
    {
        using var folder = new TempFolder();

        E2eState.Write(folder.File(Path.Combine("missing", "state.json")), "{}");

        Assert.False(Directory.Exists(folder.File("missing")));
    }
}
