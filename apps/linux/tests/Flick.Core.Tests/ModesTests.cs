namespace Flick;

[Collection(PrefixCollection.Name)]
public class ModesTests
{
    [Fact]
    public void PrefixesAreTheFourOfTheLauncher() =>
        Assert.Equal(["/", ">", "=", "?"], Modes.All.Select(m => m.Prefix));

    [Fact]
    public void TheTabsFollowTheCurrentPrefix()
    {
        try
        {
            ModeTable.SetPrefixes(new Dictionary<string, string> { ["find"] = "!" });
            Assert.Equal(["!", ">", "=", "?"], Modes.All.Select(m => m.Prefix));
        }
        finally
        {
            ModeTable.SetPrefixes(new Dictionary<string, string>());
        }
    }
}
