using System.Diagnostics;

namespace Flick;

/// <summary>The Markdown parser stays linear on pathological answers, measured alone (see <see cref="Benches"/>).</summary>
[Collection(Benches.Name)]
public class MarkdownBenchTests
{
    private static readonly string[] Units = ["hello **world** [a](https://x.y) `c`\n", "[", "*a ", "> "];

    [Fact]
    public void PathologicalInputStaysLinear()
    {
        foreach (var unit in Units)
        {
            var text = string.Concat(Enumerable.Repeat(unit, (Markdown.MaxInput / unit.Length) + 1));
            var clock = Stopwatch.StartNew();
            _ = Markdown.Parse(text);
            // Loose on purpose, as on Windows: it catches a quadratic blowup, it is not a benchmark.
            Assert.True(clock.ElapsedMilliseconds < 1000, $"{unit.Trim()} took {clock.ElapsedMilliseconds} ms");
        }
    }
}
