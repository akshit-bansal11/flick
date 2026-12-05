using System.Globalization;

namespace Flick;

/// <summary>
/// The shared ranking vectors (<c>vectors/rank.txt</c>): constraints, not scores. Row formats read here, fields after the kind separated
/// by <c>|</c>: <c>B | query | first | second</c> (searching exactly these two names, <c>first</c> matches and is not after
/// <c>second</c>), <c>N | query | name</c> (the name does not match) and
/// <c>R | query | id:title:score:boost ; id:title:score:boost ... | id id id</c> (the exact order <c>rank</c> gives for the given raw
/// scores and boosts). A row of any other kind fails the test, so a format change shows up here. Until the Mac plan's step 2.3 lands the
/// file, these tests fail naming it.
/// </summary>
public class RankVectorTests
{
    private sealed class Item(string id, string title, float score) : IRankItem
    {
        public string Id { get; } = id;

        public string Title { get; } = title;

        public float Score { get; set; } = score;
    }

    private sealed class Boosts(Dictionary<string, float> byId) : IRankHook
    {
        public float Boost(string query, string itemId) => byId.GetValueOrDefault(itemId);
    }

    [Fact]
    public void EveryRowHolds()
    {
        var rows = Vectors.Rows("rank.txt");
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            var text = string.Join(" | ", row);
            switch (row[0])
            {
                case "B":
                    var hits = new FuzzyMatcher().TopK(row[1], new MatchIndex([row[2], row[3]]), 2);
                    Assert.True(hits.Count > 0 && hits[0].Index == 0, $"vectors/rank.txt: `{text}` does not hold");
                    break;
                case "N":
                    Assert.Empty(new FuzzyMatcher().TopK(row[1], new MatchIndex([row[2]]), 1));
                    break;
                case "R":
                    Assert.Equal(row[3].Split(' ', StringSplitOptions.RemoveEmptyEntries), Ranked(row[1], row[2]));
                    break;
                default:
                    Assert.Fail($"vectors/rank.txt: unknown row kind in `{text}`");
                    break;
            }
        }
    }

    private static List<string> Ranked(string query, string spec)
    {
        var items = new List<Item>();
        var boosts = new Dictionary<string, float>();
        foreach (var entry in spec.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = entry.Split(':');
            Assert.True(parts.Length == 4, $"vectors/rank.txt: `{entry}` is not id:title:score:boost");
            items.Add(new Item(parts[0], parts[1], float.Parse(parts[2], CultureInfo.InvariantCulture)));
            boosts[parts[0]] = float.Parse(parts[3], CultureInfo.InvariantCulture);
        }

        Ranking.Rank(items, query, [new Boosts(boosts)]);
        return [.. items.Select(i => i.Id)];
    }
}
