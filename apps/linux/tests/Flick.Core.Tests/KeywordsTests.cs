namespace Flick;

public class KeywordsTests
{
    [Theory]
    [InlineData("lock", "lock", 1.0f)]
    [InlineData("loc", "lock", 0.95f)]
    [InlineData("off", "bluetooth off", 0.6f)]
    [InlineData("slep", "sleep", 0.45f)]
    [InlineData("shtdwn", "shut down", 0.45f)]
    [InlineData("sleeo", "sleep", 0.4f)]
    [InlineData("lcok", "lock", 0.4f)]
    [InlineData("blutooth off", "bluetooth off", 0.45f)]
    public void ScoreTiers(string query, string keyword, float expected) =>
        Assert.Equal(expected, Keywords.Score(query, keyword));

    [Theory]
    [InlineData("sl", "lock")]
    [InlineData("xyz", "lock")]
    [InlineData("", "lock")]
    [InlineData("   ", "lock")]
    [InlineData("zzzz off", "bluetooth off")]
    public void NoMatchIsNull(string query, string keyword) => Assert.Null(Keywords.Score(query, keyword));

    [Fact]
    public void TheWorstWordSetsTheScoreOfAMultiWordQuery() =>
        Assert.Equal(0.4f, Keywords.Score("blutooth ofg", "bluetooth off"));

    [Theory]
    [InlineData("lcok", "lock", true)]
    [InlineData("lock", "locks", true)]
    [InlineData("locks", "lock", true)]
    [InlineData("lack", "lock", true)]
    [InlineData("lock", "LOCK", true)]
    [InlineData("lock", "lock", true)]
    [InlineData("lcokk", "lock", false)]
    [InlineData("abc", "xyz", false)]
    [InlineData("ab", "abcd", false)]
    [InlineData("", "a", true)]
    [InlineData("", "ab", false)]
    public void OneEditTable(string a, string b, bool expected) => Assert.Equal(expected, Keywords.OneEdit(a, b));
}
