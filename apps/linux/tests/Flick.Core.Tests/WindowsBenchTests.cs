using System.Diagnostics;
using System.Globalization;

namespace Flick;

/// <summary>The 0.5 ms <c>query()</c> budget of the window switcher over 60 windows, measured alone (see <see cref="Benches"/>).</summary>
[Collection(Benches.Name)]
public class WindowsBenchTests
{
    [Fact]
    public async Task SixtyWindowsQueryUnderHalfAMillisecond()
    {
        var programs = new[] { "firefox", "code", "gedit", "nautilus", "thunderbird", "gnome-terminal" };
        var windows = Enumerable.Range(0, 60)
            .Select(i => WindowsTests.W((ulong)(i + 1), string.Create(CultureInfo.InvariantCulture, $"Document {i} - Project notes"), programs[i % programs.Length]))
            .ToList();
        var feature = await WindowsTests.Started(new WindowsTests.FakeWindows(windows));
        Input[] inputs = [WindowsTests.Typed("notes"), WindowsTests.Typed("term"), WindowsTests.Typed("docmnt")];
        foreach (var input in inputs)
        {
            // Warm-up: the first call of each path pays for JIT, which a running launcher has long paid.
            _ = feature.Query(input);
        }

        var times = new List<double>();
        for (var run = 0; run < 200; run++)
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
        TestContext.Current.SendDiagnosticMessage(string.Create(CultureInfo.InvariantCulture, $"windows bench: {times.Count} queries, p95 {p95:F3} ms (budget 0.5 ms), max {times[^1]:F3} ms"));
#if DEBUG
        Assert.True(p95 < 10, $"p95 {p95} ms");
#else
        Assert.True(p95 < 0.5, $"p95 {p95} ms");
#endif
    }
}
