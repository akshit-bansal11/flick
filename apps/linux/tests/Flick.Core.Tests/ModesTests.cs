namespace Flick;

public class ModesTests
{
    [Fact]
    public void PrefixesAreTheFourOfTheLauncher() =>
        Assert.Equal(["/", ">", "=", "?"], Modes.All.Select(m => m.Prefix));

    [Fact]
    public void PlaceholderListsThePrefixes() =>
        Assert.Equal("Search apps and commands, or type / > = ?", Modes.Placeholder);
}
