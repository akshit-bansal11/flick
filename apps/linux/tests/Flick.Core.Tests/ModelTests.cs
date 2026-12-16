using System.Globalization;

namespace Flick;

/// <summary>The model index and the pick rule: the shared vectors of <c>models.rs</c>, and the config tables that carry the picks.</summary>
public sealed class ModelTests
{
    private static ModelIndex Build(Dictionary<string, List<ModelRecord>> records)
    {
        var index = ModelIndex.Empty;
        foreach (var (provider, list) in records)
        {
            index = index.With(provider, list, string.Empty);
        }

        return index;
    }

    private static double? Price(string text) => text == "-" ? null : double.Parse(text, CultureInfo.InvariantCulture);

    [Fact]
    public void ThePickRuleAndTheIndexFileMatchTheVectors()
    {
        var rows = Vectors.Rows("models.txt");
        Assert.NotEmpty(rows);
        var records = new Dictionary<string, List<ModelRecord>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            switch (row[0])
            {
                case "N":
                    records.Clear();
                    break;
                case "I":
                    var efforts = row[7] == "-" ? [] : row[7].Split(';').ToList();
                    var caps = new ModelCaps(efforts, bool.Parse(row[3]), bool.Parse(row[4]), Price(row[5]), Price(row[6]));
                    if (!records.TryGetValue(row[1], out var list))
                    {
                        list = [];
                        records[row[1]] = list;
                    }

                    list.Add(new ModelRecord(row[2], caps));
                    break;
                case "Q":
                    var enabled = row[1] == "-" ? [] : row[1].Split(';');
                    var role = ModelRoles.Parse(row[2]) ?? throw new InvalidOperationException(row[2]);
                    var got = ModelResolve.Resolve(Build(records), enabled, role, row[3] == "-" ? null : row[3]);
                    var shown = got is null ? "none" : $"{got.Provider}/{got.Model}/{(got.Auto ? "auto" : "pinned")}";
                    Assert.True(row[4] == shown, $"models.txt: {string.Join(" | ", row)} gave {shown}");
                    break;
                case "R":
                    Assert.Equal(row[2] == "-" ? null : row[2], ModelRoles.Parse(row[1])?.Name());
                    break;
                case "J":
                    Assert.Equal(int.Parse(row[2], CultureInfo.InvariantCulture), ModelIndex.FromJson(row[1]).Providers.Count);
                    break;
                default:
                    Assert.Fail("models.txt: unknown row kind " + row[0]);
                    break;
            }
        }
    }

    [Fact]
    public void TheIndexSurvivesItsOwnFile()
    {
        var caps = new ModelCaps(["low", "high"], true, false, 1.5, null);
        var index = ModelIndex.Empty.With("a", [new ModelRecord("m/x", caps), new ModelRecord("n", ModelCaps.Unknown)], "2026-12-15T00:00:00Z");

        var back = ModelIndex.FromJson(index.ToJson());

        Assert.Equal("2026-12-15T00:00:00Z", back.Fetched["a"]);
        Assert.Equal(["m/x", "n"], back.Providers["a"].Select(r => r.Id));
        var read = back.Get("a", "m/x")!;
        Assert.Equal(["low", "high"], read.Efforts);
        Assert.True(read.Image);
        Assert.Equal(1.5, read.PriceIn);
        Assert.Null(read.PriceOut);
        Assert.Null(back.Get("a", "gone"));
        Assert.Empty(back.Without("a").Providers);
    }

    [Fact]
    public void PicksAndKeysLiveInTheirOwnTablesAndOnlyWhileSet()
    {
        var config = AppConfig.Parse(File.ReadAllText(Vectors.Path("vectors", "config", "models-keys.toml")));

        Assert.Equal("openai/gpt-4o-mini", config.Pick(ModelRole.Translate));
        Assert.Equal("openrouter/openai/gpt-oss-20b:free", config.Pick(ModelRole.SnipText));
        Assert.Equal("anthropic/claude-sonnet-5-5", config.Pick(ModelRole.SnipImage));
        Assert.Equal("gemini/gemini-4-neon", config.Pick(ModelRole.SnipVideo));
        Assert.Equal("ollama/qwen3", config.Pick(ModelRole.Ask));
        Assert.Equal("Ctrl+M", config.Keys["model"]);

        var again = AppConfig.Parse(config.ToToml());
        Assert.Equal("Ctrl+E", again.Keys["effort"]);

        foreach (var role in ModelRoles.All)
        {
            again.SetPick(role, null);
        }

        again.Keys.Clear();
        var text = again.ToToml();
        Assert.DoesNotContain("[models]", text, StringComparison.Ordinal);
        Assert.DoesNotContain("[keys]", text, StringComparison.Ordinal);
        Assert.DoesNotContain("[models]", AppConfig.Parse(string.Empty).ToToml(), StringComparison.Ordinal);
    }
}
