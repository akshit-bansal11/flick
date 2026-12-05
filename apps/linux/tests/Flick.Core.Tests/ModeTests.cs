namespace Flick;

public class ModeTests
{
    [Fact]
    public void SharedVectors()
    {
        var rows = Vectors.Rows("modes.txt");
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var among = row[2] == "*" ? ModeTable.All : [.. row[2].Split(',').Select(id => Enum.Parse<Mode>(id, ignoreCase: true))];
            var found = ModeTable.Of(row[1], among);
            Assert.True((found is { } mode ? Shortcuts.GoId(mode) : "-") == row[3], string.Join(" | ", row));
        }
    }

    [Fact]
    public void PrefixesAreUniqueAndOrdered()
    {
        Assert.Equal(["/", ">", "=", "?", "?=", "@", ";", "<", ":"], ModeTable.All.Select(m => m.Prefix()));
        Assert.Equal(ModeTable.All.Count, ModeTable.All.Select(m => m.Prefix()).Distinct().Count());
    }

    [Fact]
    public void PlainPlaceholderListsEveryPrefix() =>
        Assert.Equal("Search apps and commands, or type / > = ? ?= @ ; < :", ModeTable.PlainPlaceholder);

    [Fact]
    public void EveryModeHasLabelAndPlaceholder()
    {
        foreach (var mode in ModeTable.All)
        {
            Assert.NotEmpty(mode.Label());
            Assert.NotEmpty(mode.Placeholder());
        }
    }

    [Fact]
    public void AvailableOffersOnlyModesWithALiveSource()
    {
        Assert.Equal(ModeTable.All, ModeTable.Available(null));
        Assert.Equal([Mode.Find, Mode.Calc], ModeTable.Available(["apps", "math"]));
        Assert.Empty(ModeTable.Available([]));
    }
}
