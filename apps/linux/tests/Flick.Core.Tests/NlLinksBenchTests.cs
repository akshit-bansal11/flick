using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>The 0.5 ms <c>query()</c> budget of the natural-language finder and of links and paths, measured alone (see <see cref="Benches"/>).</summary>
[Collection(Benches.Name)]
public class NlLinksBenchTests
{
    private static readonly string[] FindTexts =
        ["the invoice i downloaded last week", "pdf from yesterday", "holiday photos from the pictures folder", "budget", "budget sheet", "find tax return in my documents"];

    private static readonly string[] CommandTexts =
        ["https://github.com/x", "github.com/x", "~/Downloads/report.pdf", "$HOME/a/b/c", "/usr/share/applications", "hello world", "notes.md", "firefox"];

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    private sealed class NoLauncher : IProcessLauncher
    {
        public string? Start(IReadOnlyList<string> argv, string? workingDirectory) => "not in a bench";
    }

    private static double P95(IFeature feature, Input[] inputs, string name)
    {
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
        TestContext.Current.SendDiagnosticMessage(string.Create(CultureInfo.InvariantCulture, $"{name} bench: {times.Count} queries, p95 {p95:F3} ms (budget 0.5 ms), max {times[^1]:F3} ms"));
        return p95;
    }

    [Fact]
    public void NlFindAndLinksQuerySpeed()
    {
        var nlfind = new NlFindFeature(new FileIndex(), new NoLauncher(), "/home/me", () => new Dictionary<string, string>(), _ => []);
        nlfind.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new NullSink(), new TaskScope()));
        var links = new LinksFeature(new NoLauncher(), "/home/me");
        var nl = P95(nlfind, [.. FindTexts.Select(text => new Input(text, text, SearchMode.Find, 1))], "nlfind");
        var typed = P95(links, [.. CommandTexts.Select(text => new Input(text, text, SearchMode.Command, 1))], "links");

        // The budget is 0.5 ms and holds in Release (CI runs the tests with -c Release); a Debug run is only checked for a gross regression.
#if DEBUG
        Assert.True(nl < 10 && typed < 10, $"p95 nlfind {nl} ms, links {typed} ms");
#else
        Assert.True(nl < 0.5 && typed < 0.5, $"p95 nlfind {nl} ms, links {typed} ms");
#endif
    }
}
