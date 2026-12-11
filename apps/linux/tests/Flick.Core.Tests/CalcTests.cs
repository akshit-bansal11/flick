namespace Flick;

public class CalcTests
{
    /// <summary>Noon UTC on 2026-01-15, the instant the Rust writer asks the C rows at.</summary>
    internal const long January = 1_768_478_400_000;

    /// <summary>Noon UTC on 2026-07-15.</summary>
    internal const long July = 1_784_116_800_000;

    /// <summary>Inputs this port declines on purpose (no row where Windows shows one), each with its reason. Empty: every calc row must match.</summary>
    private static readonly HashSet<string> Declined = new(StringComparer.Ordinal);

    /// <summary>The first row math/mod.rs shows without currency rates (zone questions are replayed by <see cref="ZonesTests"/>).</summary>
    private static string? Answer(string text) => CalcZones.Convert(text, January, TimeZoneInfo.Utc)?.Rows[0] ?? CalcEval.Evaluate(text);

    internal static Input Req(string text, SearchMode mode = SearchMode.Command) => new(text, text, mode, 1);

    [Fact]
    public void CalcVectors()
    {
        var rows = Vectors.Rows("calc.txt");
        Assert.True(rows.Count > 150);
        List<string> failures = [];
        foreach (var row in rows)
        {
            switch (row[0])
            {
                case "C":
                    var got = Answer(row[1]);
                    if (got != row[2] && !(got is null && Declined.Contains(row[1])))
                    {
                        failures.Add($"{row[1]}: got {got ?? "no row"}, Windows shows {row[2]}");
                    }

                    break;
                default:
                    failures.Add("unknown row " + string.Join(" | ", row));
                    break;
            }
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void RejectVectors()
    {
        var rows = Vectors.Rows("calc-reject.txt");
        Assert.True(rows.Count > 20);
        List<string> failures = [];
        foreach (var row in rows)
        {
            if (row[0] != "R")
            {
                failures.Add("unknown row " + string.Join(" | ", row));
                continue;
            }

            var input = row.Length > 1 ? row[1] : string.Empty;
            if (Answer(input) is { } got)
            {
                failures.Add($"{input}: got {got}, Windows shows no row");
            }
        }

        Assert.Empty(failures);
    }

    // The Rust unit tests of calc.rs.
    [Fact]
    public void ArithmeticUnitsAndBases()
    {
        Assert.Equal("8", CalcEval.Evaluate("2+2*3"));
        Assert.StartsWith("5.51", CalcEval.Evaluate("2.5 kg to lb"), StringComparison.Ordinal);
        Assert.Equal("ff", CalcEval.Evaluate("255 to hex"));
        Assert.Equal("255", CalcEval.Evaluate("0xff to decimal"));
        Assert.Equal("0.125", CalcEval.Evaluate("1/8"));
        Assert.Equal("1024", CalcEval.Evaluate("2^10"));
        Assert.Equal("182.88 cm", CalcEval.Evaluate("6 ft to cm"));
        Assert.Equal("212 °F", CalcEval.Evaluate("100°C to °F"));
        Assert.Equal("1 byte", CalcEval.Evaluate("8 bits to bytes"));
        Assert.Equal("3 km h", CalcEval.Evaluate("6 km / 2 h"));
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("notepad")]
    [InlineData("2++")]
    [InlineData("")]
    [InlineData("42")]
    [InlineData("$5 to eur")]
    [InlineData("5 usd in inr")]
    [InlineData("1/0")]
    [InlineData("5 kg")]
    [InlineData("9^9^9")]
    public void RejectsNonMath(string text) => Assert.Null(CalcEval.Evaluate(text));

    [Fact]
    public void RejectsLongInput() => Assert.Null(CalcEval.Evaluate(string.Concat(Enumerable.Repeat("1+", 500))));

    [Fact]
    public void RoundingFollowsFend()
    {
        Assert.Equal("0.3333333333", CalcFormat.Number(new CalcReal(new CalcRat(1, 3))).Text);
        Assert.Equal("0.6666666667", CalcFormat.Number(new CalcReal(new CalcRat(2, 3))).Text);
        Assert.Equal("-0.3333333333", CalcFormat.Number(new CalcReal(new CalcRat(-1, 3))).Text);
        Assert.False(CalcFormat.Number(new CalcReal(new CalcRat(1, 3))).Complete);
        Assert.Equal("ff", CalcFormat.Number(CalcReal.Of(255), 16).Text);
    }

    [Fact]
    public void QueryItem()
    {
        var feature = new MathFeature(null, () => January);
        var items = feature.Query(Req("  2+2*3 "));
        var item = Assert.Single(items);
        Assert.Equal("math:2+2*3", item.Id);
        Assert.Equal(ItemKind.Result, item.Kind);
        Assert.Equal("8", item.Title);
        Assert.Equal("2+2*3", item.Subtitle);
        Assert.Equal("8", item.Payload?["value"]?.GetValue<string>());
        Assert.Equal([ActionKind.CopyResult], item.Actions);
        Assert.Empty(feature.Query(Req("notepad")));
        Assert.Single(feature.Query(Req("5pm ist in pst", SearchMode.Calc)));
    }

    [Fact]
    public async Task CopyIsTheOnlyAction()
    {
        var feature = new MathFeature(null, () => January);
        var item = feature.Query(Req("1+1"))[0];
        var outcome = await feature.Execute(item, new FeatureAction(ActionKind.CopyResult), TestContext.Current.CancellationToken);
        Assert.IsType<Outcome.Copied>(outcome);
        await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(item, new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken));
    }
}
