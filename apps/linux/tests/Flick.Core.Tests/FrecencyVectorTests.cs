using System.Globalization;

namespace Flick;

/// <summary>
/// The shared frecency vectors (<c>vectors/frecency.txt</c>, tolerance 1e-6). Row formats read here, fields after the kind separated by
/// <c>|</c>: <c>D | score | last_ms | now_ms | half_life_days | decayed</c>, <c>S | s | squash</c>, and
/// <c>B | score or - | last_ms | now_ms | half_life_days | prefix 0 or 1 | boost</c>. A row of any other kind fails the test, so a
/// format change shows up here. Until the Mac plan's step 2.2 lands the file, these tests fail naming it.
/// </summary>
public class FrecencyVectorTests
{
    private const double Tolerance = 1e-6;

    private static double Number(string field) => double.Parse(field, CultureInfo.InvariantCulture);

    private static long Whole(string field) => long.Parse(field, CultureInfo.InvariantCulture);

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
                    Assert.Equal(Number(row[5]), Frecency.Decayed(Number(row[1]), Whole(row[2]), Whole(row[3]), Number(row[4])), Tolerance);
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
