namespace Flick;

public class RankTests
{
    private sealed class Item(string id, string title, float score) : IRankItem
    {
        public string Id { get; } = id;

        public string Title { get; } = title;

        public float Score { get; set; } = score;
    }

    private sealed class FixedBoost(string id, float amount) : IRankHook
    {
        public float Boost(string query, string itemId) => itemId == id ? amount : 0f;
    }

    private static List<string> Ids(List<Item> items) => [.. items.Select(i => i.Id)];

    [Fact]
    public void ABoostReorders()
    {
        var items = new List<Item> { new("a", "Alpha", 100f), new("b", "Beta", 90f) };

        Ranking.Rank(items, "x", [new FixedBoost("b", 0.5f)]);

        Assert.Equal(["b", "a"], Ids(items));
    }

    [Fact]
    public void ScoresAreNormalisedByTheBestOne()
    {
        var items = new List<Item> { new("a", "Alpha", 50f), new("b", "Beta", 100f) };

        Ranking.Rank(items, "x", []);

        Assert.Equal(["b", "a"], Ids(items));
        Assert.Equal(1f, items[0].Score);
        Assert.Equal(0.5f, items[1].Score);
    }

    [Fact]
    public void BoostsFromEveryHookAdd()
    {
        var items = new List<Item> { new("a", "Alpha", 100f) };

        Ranking.Rank(items, "x", [new FixedBoost("a", 0.25f), new FixedBoost("a", 0.5f)]);

        Assert.Equal(1.75f, items[0].Score);
    }

    [Fact]
    public void AllZeroScoresStayZeroPlusBoosts()
    {
        var items = new List<Item> { new("a", "Alpha", 0f), new("b", "Beta", 0f) };

        Ranking.Rank(items, "x", [new FixedBoost("b", 0.1f)]);

        Assert.Equal(["b", "a"], Ids(items));
        Assert.Equal(0f, items[1].Score);
    }

    [Fact]
    public void TiesAreDeterministic()
    {
        var items = new List<Item> { new("1", "beta", 10f), new("2", "Alpha", 10f), new("3", "Zed", 10f), new("4", "alpha", 10f) };

        Ranking.Rank(items, string.Empty, []);

        Assert.Equal(["Zed", "beta", "Alpha", "alpha"], items.Select(i => i.Title));
    }

    [Fact]
    public void TitleLengthCountsCodePointsNotUtf16Units()
    {
        var items = new List<Item> { new("a", "ab\U0001F600", 1f), new("b", "abcd", 1f) };

        Ranking.Rank(items, "x", []);

        Assert.Equal(["a", "b"], Ids(items));
    }

    [Fact]
    public void ARankOfNothingIsNothing()
    {
        var items = new List<Item>();

        Ranking.Rank(items, "x", []);

        Assert.Empty(items);
    }
}
