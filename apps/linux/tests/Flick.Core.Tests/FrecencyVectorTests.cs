using System.Globalization;

namespace Flick;

/// <summary>
/// The shared frecency vectors (<c>vectors/frecency.txt</c>, tolerance 1e-6), written by the Rust test <c>frecency_vectors</c>. Rows,
/// fields separated by <c>|</c>: <c>D | launches at last_ms | last_ms | now_ms | half-life days | decayed score</c> (read back from the
/// store after one more launch at now_ms, minus that launch), <c>S | decayed aggregate | squashed boost</c> and
/// <c>B | score as of last_ms or - | last_ms | now_ms | half-life days | prefix learned 1 or 0 | boost</c>. A row of any other kind fails
/// the test. Until the controller commits the file, the test fails naming it.
/// </summary>
public class FrecencyVectorTests
{
    private const double Tolerance = 1e-6;

    private static double Number(string field) => double.Parse(field, CultureInfo.InvariantCulture);

    private static long Whole(string field) => long.Parse(field, CultureInfo.InvariantCulture);

    private static double DecayedViaStore(int launches, long last, long now, int halfLifeDays)
    {
        using var store = SqliteStore.OpenInMemory();
        store.SetHalfLifeDays(halfLifeDays);
        for (var i = 0; i < launches; i++)
        {
            store.RecordLaunch("k", "app", null, last);
        }

        store.RecordLaunch("k", "app", null, now);
        store.Flush();
        return store.LoadFrecency()[0].Score - 1.0;
    }

    [Fact]
    public void EveryRowHolds()
    {
        var rows = Vectors.Rows("frecency.txt");
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            var text = string.Join(" | ", row);
            switch (row[0])
            {
                case "D":
                    var launches = (int)Whole(row[1]);
                    Assert.Equal(Number(row[5]), DecayedViaStore(launches, Whole(row[2]), Whole(row[3]), (int)Whole(row[4])), Tolerance);
                    Assert.Equal(Number(row[5]), Frecency.Decayed(launches, Whole(row[2]), Whole(row[3]), Number(row[4])), Tolerance);
                    break;
                case "S":
                    Assert.Equal(Number(row[2]), Frecency.Squash(Number(row[1])), Tolerance);
                    break;
                case "B":
                    double? score = row[1] == "-" ? null : Number(row[1]);
                    Assert.Equal(Number(row[6]), Frecency.Boost(score, Whole(row[2]), Whole(row[3]), Number(row[4]), row[5] == "1"), Tolerance);
                    break;
                default:
                    Assert.Fail($"vectors/frecency.txt: unknown row kind in `{text}`");
                    break;
            }
        }
    }
}
