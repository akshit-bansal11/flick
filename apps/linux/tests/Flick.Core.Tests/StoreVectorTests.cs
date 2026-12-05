using System.Globalization;

namespace Flick;

/// <summary>
/// The shared store vectors (<c>vectors/store.txt</c>), written by the Rust test <c>store_vectors</c>. Rows, fields separated by <c>|</c>:
/// <c>P | age of the last launch in days | launches | kept or pruned</c> (what the prune at open does) and
/// <c>Q | picks as prefix>item;... in order | typed text | learned item, or -</c> (picks one millisecond apart from 1). A row of any
/// other kind fails the test. Until the controller commits the file, the test fails naming it.
/// </summary>
public class StoreVectorTests
{
    private const long Day = 86_400_000L;

    [Fact]
    public void EveryRowHolds()
    {
        var rows = Vectors.Rows("store.txt");
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            var text = string.Join(" | ", row);
            switch (row[0])
            {
                case "P":
                    var kept = Survives(long.Parse(row[1], CultureInfo.InvariantCulture), int.Parse(row[2], CultureInfo.InvariantCulture));
                    Assert.True(row[3] == (kept ? "kept" : "pruned"), $"vectors/store.txt: `{text}` does not hold");
                    break;
                case "Q":
                    Assert.True(Learned(row[1], row[2]) == row[3], $"vectors/store.txt: `{text}` does not hold");
                    break;
                default:
                    Assert.Fail($"vectors/store.txt: unknown row kind in `{text}`");
                    break;
            }
        }
    }

    private static bool Survives(long ageDays, int launches)
    {
        using var folder = new TempFolder();
        var path = folder.File("store.db");
        var then = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (ageDays * Day);
        var (first, _) = SqliteStore.Open(path);
        using (first)
        {
            for (var i = 0; i < launches; i++)
            {
                first.RecordLaunch("k", "app", null, then);
            }

            first.Flush();
        }

        var (second, _) = SqliteStore.Open(path);
        using (second)
        {
            return second.LoadFrecency().Count > 0;
        }
    }

    private static string Learned(string picks, string query)
    {
        using var store = SqliteStore.OpenInMemory();
        var sequence = picks.Split(';');
        for (var i = 0; i < sequence.Length; i++)
        {
            var parts = sequence[i].Split('>', 2);
            Assert.True(parts.Length == 2, $"vectors/store.txt: `{sequence[i]}` is not prefix>item");
            store.RecordLaunch(parts[1], "app", parts[0], i + 1);
        }

        store.Flush();
        return store.PrefixChoice(query) ?? "-";
    }
}
