using System.Diagnostics;
using System.Globalization;

namespace Flick;

/// <summary>The 0.5 ms <c>query()</c> budget of the developer utilities, measured alone (see <see cref="Benches"/>).</summary>
[Collection(Benches.Name)]
public class DevUtilsBenchTests
{
    private static readonly string[] Texts =
        ["b64 enc hello world", "sha256 hello", "sha512 hello", "url enc a b&c", "uuid", "ulid", "pw 20", "ts 1700000000", "json {\"a\":[1,2,{\"b\":null}]}", "hello"];

    [Fact]
    public void DevUtilsQuerySpeed()
    {
        var feature = new DevUtilsFeature(() => CalcTests.January, TimeZoneInfo.Utc);
        var inputs = Texts.Select(text => CalcTests.Req(text, SearchMode.Calc)).ToArray();
        foreach (var input in inputs)
        {
            // Warm-up: the first call of each path pays for JIT, which a running launcher has long paid.
            _ = feature.Query(input);
        }

        var times = new List<double>();
        for (var run = 0; run < 100; run++)
        {
            foreach (var input in inputs)
            {
                var start = Stopwatch.GetTimestamp();
                _ = feature.Query(input);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        times.Sort();
        var p95 = times[(int)(times.Count * 0.95)];
        TestContext.Current.SendDiagnosticMessage(string.Create(CultureInfo.InvariantCulture, $"devutils bench: {times.Count} queries, p95 {p95:F3} ms (budget 0.5 ms), max {times[^1]:F3} ms"));

        // The budget is 0.5 ms and holds in Release (CI runs the tests with -c Release); a Debug run is only checked for a gross regression.
#if DEBUG
        Assert.True(p95 < 10, $"p95 {p95} ms");
#else
        Assert.True(p95 < 0.5, $"p95 {p95} ms");
#endif
    }
}
