namespace Flick;

public sealed class KeysTests
{
    private static IReadOnlyList<Shortcut> Table(params (string Id, string Chord)[] overrides) =>
        Shortcuts.Resolve(overrides.ToDictionary(o => o.Id, o => o.Chord));

    private static string? Check(string id, string chord, params (string Id, string Chord)[] overrides) =>
        AskKeyRules.Validate(Table(overrides), id, chord);

    [Fact]
    public void ChordsRoundTripThroughParse()
    {
        foreach (var chord in new[] { "Ctrl+T", "Shift+Tab", "Ctrl+Shift+Tab", "Ctrl+Alt+Shift+F5", "Enter", "Ctrl+,", "Ctrl+/" })
        {
            Assert.Equal(chord, KeyInput.Parse(chord)?.Chord);
        }

        foreach (var bad in new[] { "", "Ctrl+", "Shift+Ctrl+T", "Ctrl+Ctrl+T", "ctrl+t", "Ctrl+Home", "Ctrl", "Ctrl+T+Y", "Win+T" })
        {
            Assert.Null(KeyInput.Parse(bad));
        }
    }

    [Fact]
    public void ResolvingAppliesOnlyTheRebindableEntries()
    {
        var table = Table(("model", "Ctrl+M"), ("effort", string.Empty), ("open", "Ctrl+O"), ("nope", "Ctrl+N"));

        Assert.Equal("Ctrl+M", table.Single(s => s.Id == "model").Keys);
        Assert.Equal("Shift+Tab", table.Single(s => s.Id == "effort").Keys);
        Assert.Equal("Enter", table.First(s => s.Id == "open").Keys);
        Assert.Equal(Shortcuts.Table.Count, table.Count);
    }

    [Fact]
    public void ARebindableEntryTakesAFreeChord()
    {
        Assert.Null(Check("model", "Ctrl+M"));
        Assert.Null(Check("effort", "Alt+E"));
        Assert.Null(Check("tabPrev", "Ctrl+Shift+Tab"));
        Assert.Null(Check("model", "Ctrl+T"));
    }

    [Fact]
    public void BadChordsAreRefusedInPlainWords()
    {
        Assert.Equal("That key cannot be changed.", Check("open", "Ctrl+M"));
        Assert.Equal("That key cannot be changed.", Check("nope", "Ctrl+M"));
        Assert.Equal("Press a key combination.", Check("model", string.Empty));
        Assert.Equal("That is not a valid key combination.", Check("model", "Shift+Ctrl+M"));
        Assert.Equal("The window system or the text box already uses that combination.", Check("model", "Ctrl+C"));
        Assert.Equal("The window system or the text box already uses that combination.", Check("effort", "Alt+F4"));
    }

    [Fact]
    public void AClashWithAnEntryThatCanFireTogetherIsNamed()
    {
        Assert.Equal("That combination already does “Previous mode tab”.", Check("model", "Ctrl+Shift+Tab"));
        Assert.Equal("That combination already does “Open Settings”.", Check("effort", "Ctrl+,"));
        Assert.Equal("That combination already does “Next effort”.", Check("model", "Shift+Tab"));
        Assert.Equal("That combination already does “Ask”.", Check("model", "Enter"));
    }

    [Fact]
    public void AClashIsJudgedAgainstTheChordsAsTheyAreNow()
    {
        // Effort moved off Shift+Tab: model may take it; and the old Ctrl+T is free for effort.
        Assert.Null(Check("model", "Shift+Tab", ("effort", "Alt+E")));
        Assert.Equal("That combination already does “Next model”.", Check("effort", "Ctrl+M", ("model", "Ctrl+M")));
    }

    [Fact]
    public void ARouteThroughTheTableFollowsTheOverride()
    {
        var table = Table(("model", "Ctrl+M"));
        var hit = table.Where(s => s.Scopes.Contains("query")).FirstOrDefault(s => s.Keys == "Ctrl+M");

        Assert.Equal("model", hit?.Id);
        Assert.DoesNotContain(table.Where(s => s.Scopes.Contains("query")), s => s.Keys == "Ctrl+T");
    }

    [Fact]
    public void TheRowsAreTheRebindableIds()
    {
        Assert.Equal(Shortcuts.Rebindable.ToArray(), AskKeyRules.Rows.Select(r => r.Id).ToArray());
    }

    [Fact]
    public void TheTourNamesTheKeysAsBound()
    {
        var ask = Onboarding.Steps.Single(step => step.Id == "ask");

        Assert.Contains(Shortcuts.KeysOf("model")!, ask.Keys);
        Assert.Contains(Shortcuts.KeysOf("effort")!, ask.Keys);
    }
}
