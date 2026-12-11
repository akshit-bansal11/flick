using System.Globalization;

namespace Flick;

/// <summary>Calc time zones (<c>math/zones.rs</c>): the shared vectors and the Rust unit tests.</summary>
public class ZonesTests
{
    /// <summary>The computer's zone in these tests, so they never depend on the machine's (the Rust tests use the same).</summary>
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static string[] Rows(string text, long nowMs) => CalcZones.Convert(text, nowMs, Berlin)?.Rows ?? [];

    /// <summary>Every Z and ZR line of <c>vectors/zones.txt</c>, read in the vectors' own LOCAL zone, never the runner's.</summary>
    [Fact]
    public void ZoneVectors()
    {
        var rows = Vectors.Rows("zones.txt");
        Assert.True(rows.Count > 100);
        var local = TimeZoneInfo.FindSystemTimeZoneById(Assert.Single(rows, row => row[0] == "LOCAL")[1]);
        List<string> failures = [];

        // Each question's row count: the highest row number the vectors list for it.
        var counts = new Dictionary<(string, string), int>();
        foreach (var row in rows)
        {
            switch (row[0])
            {
                case "LOCAL":
                    break;
                case "Z":
                    var got = CalcZones.Convert(row[2], long.Parse(row[1], CultureInfo.InvariantCulture), local);
                    var number = int.Parse(row[3], CultureInfo.InvariantCulture);
                    counts[(row[1], row[2])] = Math.Max(number, counts.GetValueOrDefault((row[1], row[2])));
                    var text = got is not null && number <= got.Rows.Length ? got.Rows[number - 1] : "no row";
                    var note = got is { Note.Length: > 0 } ? got.Note : "-";
                    if (text != row[4] || note != row[5])
                    {
                        failures.Add(string.Create(CultureInfo.InvariantCulture, $"{row[2]} at {row[1]}, row {number}: got {text} | {note}, Windows shows {row[4]} | {row[5]}"));
                    }

                    break;
                case "ZR":
                    if (CalcZones.Convert(row[2], long.Parse(row[1], CultureInfo.InvariantCulture), local) is { } extra)
                    {
                        failures.Add($"{row[2]} at {row[1]}: got {extra.Rows[0]}, Windows shows no row");
                    }

                    break;
                default:
                    failures.Add("unknown row " + string.Join(" | ", row));
                    break;
            }
        }

        foreach (var ((now, input), count) in counts)
        {
            var got = CalcZones.Convert(input, long.Parse(now, CultureInfo.InvariantCulture), local)?.Rows.Length ?? 0;
            if (got != count)
            {
                failures.Add(string.Create(CultureInfo.InvariantCulture, $"{input} at {now}: {got} rows, Windows shows {count}"));
            }
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void NoSourceIsYourTime()
    {
        // 18:00 in Berlin (UTC+1 in January) = 17:00 UTC = 22:30 IST; another computer zone gives another answer.
        Assert.Equal(["10:30 PM IST"], Rows("6pm to ist", CalcTests.January));
        Assert.Equal(["9:30 PM IST"], Rows("6pm to ist", CalcTests.July));
        Assert.Equal(["11:30 PM IST"], Assert.IsType<ZoneConversion>(CalcZones.Convert("6pm to ist", CalcTests.January, TimeZoneInfo.Utc)).Rows);
    }

    [Fact]
    public void ADstGapDropsOnlyItsOwnSourceRows()
    {
        // 8 March 2026: 2:30 does not exist where US clocks jump from 2:00 to 3:00; Arizona and Hawaii keep standard time.
        // 2:30 MST = 9:30 UTC = 15:00 IST; 2:30 HST = 12:30 UTC = 18:00 IST.
        var now = new DateTimeOffset(2026, 3, 8, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        Assert.Equal(["3:00 PM INDIA from Arizona (Phoenix)", "6:00 PM INDIA from Hawaii (Honolulu)"], Rows("2:30 usa to india", now));

        // A single source zone in its gap still gives no answer.
        Assert.Null(CalcZones.Convert("2:30 new york to india", now, Berlin));
    }

    // Old IANA names (tz links, as Rust's chrono-tz lists them) work as cities and full ids.
    [Theory]
    [InlineData("calcutta", "kolkata")]
    [InlineData("asia/calcutta", "kolkata")]
    [InlineData("saigon", "ho chi minh")]
    [InlineData("kiev", "kyiv")]
    public void OldZoneNamesStillResolve(string alias, string current)
    {
        var expected = Rows("5pm " + current + " to tokyo", CalcTests.January);
        Assert.NotEmpty(expected);
        Assert.Equal(expected, Rows("5pm " + alias + " to tokyo", CalcTests.January));
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("5pm xyz in pst")]
    [InlineData("25pm ist in pst")]
    [InlineData("13pm ist in pst")]
    [InlineData("25:00 utc to ist")]
    [InlineData("5pm ist in")]
    [InlineData("2 kg to lb")]
    [InlineData("12 in to cm")]
    [InlineData("1:30 foo to bar")]
    [InlineData("1:30 india to atlantis")]
    [InlineData("5pm india to gb")]
    [InlineData("9am usa to russia")]
    [InlineData("1 2 3 4 5 6 7 8 9 10 11 12 13 in india")]
    [InlineData("5pm india to aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void RejectsGarbage(string text) => Assert.Null(CalcZones.Convert(text, CalcTests.January, Berlin));

    [Fact]
    public void QueryGivesARowPerZone()
    {
        var feature = new MathFeature(null, () => CalcTests.January);
        var items = feature.Query(CalcTests.Req("now in usa"));
        Assert.Equal(7, items.Count);
        Assert.EndsWith("Eastern (New York)", items[0].Title, StringComparison.Ordinal);
        Assert.Equal("math:now in usa", items[0].Id);
        Assert.Equal("math:now in usa#1", items[1].Id);
        Assert.True(items[0].Score > items[1].Score);
        Assert.Equal("1:30 to sydney · 1:30 read as 24-hour time · from your time", feature.Query(CalcTests.Req("1:30 to sydney"))[0].Subtitle);
    }
}
