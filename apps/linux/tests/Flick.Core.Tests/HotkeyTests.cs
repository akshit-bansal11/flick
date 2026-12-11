namespace Flick;

public class HotkeyTests
{
    [Theory]
    [InlineData("control+alt+t", "Ctrl+Alt+T")]
    [InlineData("Win+Shift+s", "Shift+Super+S")]
    [InlineData("Meta+Option+a", "Alt+Super+A")]
    [InlineData("Alt+Space", "Alt+SPACE")]
    [InlineData("Shift+Alt+Ctrl+K", "Ctrl+Alt+Shift+K")]
    [InlineData("Alt+Ctrl+C", "Ctrl+Alt+C")]
    [InlineData("Ctrl+Ctrl+C", "Ctrl+C")]
    [InlineData("  ctrl + alt + space ", "Ctrl+Alt+SPACE")]
    [InlineData("F5", "F5")]
    public void NormalizeGivesOneSpelling(string input, string expected) =>
        Assert.Equal(expected, Hotkeys.Normalize(input));

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Hyper+K")]
    [InlineData("+K")]
    [InlineData("Ctrl++K")]
    public void EmptyAndMalformedAreNull(string input) => Assert.Null(Hotkeys.Normalize(input));

    [Fact]
    public void TheLinuxDefaultIsNormalAlready() =>
        Assert.Equal("Ctrl+Alt+SPACE", Hotkeys.Normalize(Hotkeys.LinuxDefault));

    [Fact]
    public void ParseSplitsModifiersFromKey()
    {
        var chord = Hotkeys.Parse("super+shift+k");

        Assert.NotNull(chord);
        Assert.Equal(Modifiers.Super | Modifiers.Shift, chord.Modifiers);
        Assert.Equal("K", chord.Key);
    }

    [Fact]
    public void EmptyBindingsNeverClash()
    {
        Assert.Empty(Hotkeys.Conflicts([("Pick colour", string.Empty), ("Other", string.Empty)]));
        Assert.Empty(Hotkeys.Conflicts([("Launcher", "Alt+Space"), ("Explain this", "Alt+Shift+Space")]));
    }

    [Fact]
    public void ThreeWayClashListsEveryPair()
    {
        var conflicts = Hotkeys.Conflicts(
        [
            ("Explain this", "Ctrl+Alt+T"),
            ("Launcher", "Alt+Space"),
            ("Translate", "alt+control+t"),
            ("Copy text", "Control+Alt+T"),
        ]);

        Assert.Equal(
            [
                new HotkeyConflict("Explain this", "Translate", "Ctrl+Alt+T"),
                new HotkeyConflict("Explain this", "Copy text", "Ctrl+Alt+T"),
                new HotkeyConflict("Translate", "Copy text", "Ctrl+Alt+T"),
            ],
            conflicts);
    }

    // The shared fixture vectors/hotkeys.txt, read at run time, the same file the Rust and Swift tests read:
    // `N | accelerator | normalized` (`-` when there is none).
    [Fact]
    public void NormalizeVectorsHold()
    {
        var rows = Vectors.Rows("hotkeys.txt").Where(r => r[0] == "N").ToArray();
        Assert.True(rows.Length > 0, "vectors/hotkeys.txt has no `N | accelerator | normalized` rows");

        foreach (var row in rows)
        {
            Assert.True(row.Length == 3, $"N row needs 3 fields, got {row.Length}: {string.Join('|', row)}");
            Assert.Equal(row[2] == "-" ? null : row[2], Hotkeys.Normalize(row[1]));
        }
    }

    // `C | label=accelerator ; label=accelerator ... | first>second>accelerator ; ...` (`-` when none clash).
    [Fact]
    public void ConflictVectorsHold()
    {
        var rows = Vectors.Rows("hotkeys.txt").Where(r => r[0] == "C").ToArray();
        Assert.True(rows.Length > 0, "vectors/hotkeys.txt has no `C | bindings | conflicts` rows");

        foreach (var row in rows)
        {
            Assert.True(row.Length == 3, $"C row needs 3 fields, got {row.Length}: {string.Join('|', row)}");
            var bindings = row[1]
                .Split(';')
                .Select(part => part.Split('=', 2))
                .Select(pair => (Label: pair[0].Trim(), Accelerator: pair[1].Trim()))
                .ToArray();
            var found = string.Join(" ; ", Hotkeys.Conflicts(bindings).Select(c => $"{c.First}>{c.Second}>{c.Accelerator}"));
            Assert.Equal(row[2] == "-" ? string.Empty : row[2], found);
        }
    }
}
