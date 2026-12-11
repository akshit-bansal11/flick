using System.Globalization;

namespace Flick;

/// <summary>
/// The shared matcher and rank vectors (<c>vectors/rank.txt</c>, hand-written, asserted by the Rust test <c>rank_vectors</c>): constraints,
/// never nucleo scores. Row formats, fields separated by <c>|</c>: <c>K | query | keyword | score or -</c> (exact to 1e-6),
/// <c>E | a | b | true or false</c> (one edit), <c>N | query | haystack</c> (no match), <c>B | query | better | worse</c> (both match, the
/// first scores higher), <c>W | query | h;h;... | the one scoring highest</c>, <c>T | query | h;h;... | matches, any order</c> and
/// <c>R | id:title:raw score;... | id=boost;... or - | ids best first, joined by commas</c> (rank with query <c>q</c>). A row of any
/// other kind fails the test.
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

    private static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    private static List<int> Matches(string query, string[] haystacks) =>
        [.. new FuzzyMatcher().TopK(query, new MatchIndex(haystacks), haystacks.Length).Select(h => h.Index)];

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
                case "K":
                    var keyword = Keywords.Score(row[1], row[2]);
                    if (row[3] == "-")
                    {
                        Assert.True(keyword is null, text);
                    }
                    else
                    {
                        Assert.True(keyword is { } k && Math.Abs(k - Number(row[3])) < 1e-6f, text);
                    }

                    break;
                case "E":
                    Assert.True(Keywords.OneEdit(row[1], row[2]) == (row[3] == "true"), text);
                    break;
                case "N":
                    Assert.True(Matches(row[1], [row[2]]).Count == 0, text);
                    break;
                case "B":
                    var hits = new FuzzyMatcher().TopK(row[1], new MatchIndex([row[2], row[3]]), 2);
                    Assert.True(hits.Count == 2 && hits[0].Index == 0 && hits[0].Score > hits[1].Score, text);
                    break;
                case "W":
                    var names = row[2].Split(';');
                    var best = Matches(row[1], names);
                    Assert.True(best.Count > 0 && names[best[0]] == row[3], text);
                    break;
                case "T":
                    var pool = row[2].Split(';');
                    Assert.Equal(row[3].Split(';').Order(StringComparer.Ordinal), Matches(row[1], pool).Select(i => pool[i]).Order(StringComparer.Ordinal));
                    break;
                case "R":
                    Assert.Equal(row[3], string.Join(',', Ranked(row[1], row[2])));
                    break;
                default:
                    Assert.Fail($"vectors/rank.txt: unknown row kind in `{text}`");
                    break;
            }
        }
    }

    private static List<string> Ranked(string itemSpecs, string boostSpecs)
    {
        var items = new List<Item>();
        foreach (var spec in itemSpecs.Split(';'))
        {
            var parts = spec.Split(':', 3);
            Assert.True(parts.Length == 3, $"vectors/rank.txt: `{spec}` is not id:title:score");
            items.Add(new Item(parts[0], parts[1], Number(parts[2])));
        }

        var boosts = new Dictionary<string, float>();
        if (boostSpecs != "-")
        {
            foreach (var pair in boostSpecs.Split(';'))
            {
                var parts = pair.Split('=', 2);
                Assert.True(parts.Length == 2, $"vectors/rank.txt: `{pair}` is not id=boost");
                boosts[parts[0]] = Number(parts[1]);
            }
        }

        Ranking.Rank(items, "q", [new Boosts(boosts)]);
        return [.. items.Select(i => i.Id)];
    }
}
