using System.Diagnostics;
using System.Globalization;

namespace Flick;

/// <summary>The 0.5 ms <c>query()</c> budget of the calc features, measured alone (see <see cref="Benches"/>).</summary>
[Collection(Benches.Name)]
public class CalcBenchTests
{
    private static readonly string[] MathTexts =
        ["2+2*3", "5 km to miles", "1/7", "sqrt(2)", "100°C to °F", "5pm ist in pst", "notepad", "60 mph to km/h", "255 to hex", "1 gallon to liters"];

    private static readonly string[] ZoneTexts =
        ["now in usa", "6pm india to canada", "9am new york to india", "1:30 indian to sydney", "12:00 asia/kolkata to london", "9am usa to india", "6pm to ist", "5pm xyz in pst"];

    private static readonly string[] CurrencyTexts = ["100 usd in inr", "$20 in inr", "5 km to miles", "250 eur to gbp"];

    private static double P95(Func<Input, IReadOnlyList<Item>> query, string name, string[] texts)
    {
        var inputs = texts.Select(text => CalcTests.Req(text, SearchMode.Calc)).ToArray();
        foreach (var input in inputs)
        {
            // Warm-up: the first call of each path pays for JIT, which a running launcher has long paid.
            _ = query(input);
        }

        var times = new List<double>();
        for (var run = 0; run < 50; run++)
        {
            foreach (var input in inputs)
            {
                var start = Stopwatch.GetTimestamp();
                _ = query(input);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        times.Sort();
        var p95 = times[(int)(times.Count * 0.95)];
        TestContext.Current.SendDiagnosticMessage(string.Create(CultureInfo.InvariantCulture, $"{name} bench: {times.Count} queries, p95 {p95:F3} ms (budget 0.5 ms), max {times[^1]:F3} ms"));
        return p95;
    }

    private static void AssertBudget(double p95)
    {
        // The budget is 0.5 ms and holds in Release (CI runs the tests with -c Release); a Debug run is only checked for a gross regression.
#if DEBUG
        Assert.True(p95 < 10, $"p95 {p95} ms");
#else
        Assert.True(p95 < 0.5, $"p95 {p95} ms");
#endif
    }

    [Fact]
    public void MathQuerySpeed()
    {
        var feature = new MathFeature(null, () => CalcTests.January);
        AssertBudget(P95(feature.Query, "math", MathTexts));
    }

    [Fact]
    public void ZonesQuerySpeed()
    {
        // Up to 8 rows a question; the place table is built by the warm-up's first query, as Start's Warm does in the app.
        var feature = new MathFeature(null, () => CalcTests.January);
        AssertBudget(P95(feature.Query, "zones", ZoneTexts));
    }

    [Fact]
    public async Task CurrencyQuerySpeed()
    {
        using var store = SqliteStore.OpenInMemory();
        store.RatesUpsert(RatesTests.Rows(MathRates.Parse(RatesTests.Fixture(), CalcTests.January)));
        store.Flush();
        var feature = new MathFeature(null, () => CalcTests.January);
        await feature.Refresh(store, false, TestContext.Current.CancellationToken);
        AssertBudget(P95(feature.Query, "currency", CurrencyTexts));
    }
}
