using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>Snippets (<c>;</c>): ports of the tests in <c>crates/features/src/snippets</c>, plus the feature's file handling.</summary>
public class SnippetsTests
{
    private static readonly DateTime Now = new(2026, 12, 5, 9, 7, 30, DateTimeKind.Local);

    private static Snippet Snip(string name, string text, params string[] keywords) => new(name, text, keywords);

    private static Input Typed(string text) => new(";" + text, text, SearchMode.Snippets, 1);

    private static SnippetsFeature Started(string target, Func<CancellationToken, Task<string?>>? clipboard = null)
    {
        var feature = new SnippetsFeature(target, clipboard ?? (_ => Task.FromResult<string?>(null)), () => Now);
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new DiscardSink(), new TaskScope()));
        return feature;
    }

    private sealed class DiscardSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    [Fact]
    public void DateTimeAndClipboardExpand()
    {
        var (text, caret) = SnippetExpand.Expand("{date} {time} [{clipboard}]", Now, "clip");
        Assert.Equal("2026-12-05 09:07 [clip]", text);
        Assert.Equal(0, caret);
        Assert.Equal("[]", SnippetExpand.Expand("[{clipboard}]", Now, null).Text);
        Assert.True(SnippetExpand.NeedsClipboard("a{clipboard}"));
        Assert.False(SnippetExpand.NeedsClipboard("{date}"));
    }

    [Fact]
    public void CursorCountsLeftPressesNotUtf16Units()
    {
        // An emoji is a surrogate pair (two UTF-16 units) but one Left press.
        Assert.Equal(("a\U0001F600b", 2), SnippetExpand.Expand("a{cursor}\U0001F600b", Now, null));
        Assert.Equal(3, SnippetExpand.Expand("hé{cursor}llo", Now, null).CaretBack);

        // A ZWJ family (man, ZWJ, woman, ZWJ, girl) and a letter with a combining mark are one press each.
        Assert.Equal(1, SnippetExpand.Expand("{cursor}\U0001F468‍\U0001F469‍\U0001F467", Now, null).CaretBack);
        Assert.Equal(2, SnippetExpand.Expand("{cursor}éx", Now, null).CaretBack);
    }

    [Fact]
    public void LaterCursorsAreRemoved() => Assert.Equal(("xyz", 2), SnippetExpand.Expand("x{cursor}y{cursor}z", Now, null));

    [Fact]
    public void UnknownPlaceholdersStayLiteral()
    {
        Assert.Equal("{nope} {", SnippetExpand.Expand("{nope} {", Now, null).Text);
        Assert.Equal("{2026-12-05", SnippetExpand.Expand("{{date}", Now, null).Text);
        Assert.Equal("a}b", SnippetExpand.Expand("a}b", Now, null).Text);
    }

    [Fact]
    public void ClipboardTextIsNotExpanded() => Assert.Equal(("{cursor}{date}", 0), SnippetExpand.Expand("{clipboard}", Now, "{cursor}{date}"));

    // vectors/snippets.txt, when this checkout has it: E rows expand (caret in grapheme clusters, column 5), P rows parse.
    [Fact]
    public void TheSharedVectorsHold()
    {
        if (!System.IO.File.Exists(Vectors.Path("vectors", "snippets.txt")))
        {
            return;
        }

        var at = new DateTime(2026, 12, 5, 9, 7, 3, DateTimeKind.Local);
        foreach (var row in Vectors.Rows("snippets.txt"))
        {
            if (row[0] == "E")
            {
                var (text, caret) = SnippetExpand.Expand(row[1], at, row[2] == "-" ? null : row[2]);
                Assert.Equal((row[3], int.Parse(row[5], CultureInfo.InvariantCulture)), (text, caret));
            }
            else if (row[0] == "P")
            {
                var (list, skipped) = SnippetFile.Parse(row[1]);
                Assert.Equal((row[2], int.Parse(row[3], CultureInfo.InvariantCulture)), (string.Join(';', list.Select(s => s.Name)), skipped));
            }
        }
    }

    [Fact]
    public void RoundTripsMultilineAndQuotes()
    {
        List<Snippet> list = [Snip("A \"quoted\" name", "line 1\nline 2\n\t{cursor}", "x", "y"), Snip("Plain", "\U0001F600 café")];
        var (back, skipped) = SnippetFile.Parse(SnippetFile.Serialize(list));
        Assert.Equal(list, back);
        Assert.Equal(0, skipped);
    }

    [Fact]
    public void BadEntriesAreSkippedAndCounted()
    {
        const string Source = "[[snippet]]\nname = \"ok\"\ntext = \"t\"\n\n[[snippet]]\nname = \"no text\"\n\n[[snippet]]\nname = \"  \"\ntext = \"t\"\n\n[[snippet]]\nname = 3\ntext = \"t\"\n";
        var (list, skipped) = SnippetFile.Parse(Source);
        Assert.Equal(Snip("ok", "t"), Assert.Single(list));
        Assert.Equal(3, skipped);
    }

    [Fact]
    public void BrokenTomlIsAnErrorAndAnEmptyFileIsEmpty()
    {
        Assert.Throws<InvalidDataException>(() => SnippetFile.Parse("[[snippet\nname ="));
        var (list, skipped) = SnippetFile.Parse(string.Empty);
        Assert.Empty(list);
        Assert.Equal(0, skipped);
    }

    [Fact]
    public void FirstStartWritesTheExamplesOnce()
    {
        using var folder = new TempFolder();
        var target = folder.File("snippets.toml");
        var (first, _) = SnippetFile.LoadOrCreate(target);
        Assert.Equal(SnippetFile.Examples, first);
        SnippetFile.Write(target, [Snip("only", "one")]);
        Assert.Single(SnippetFile.LoadOrCreate(target).List);
        Assert.False(System.IO.File.Exists(target + ".tmp"));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(PrivateFile.FilePermissions, System.IO.File.GetUnixFileMode(target));
        }
    }

    [Fact]
    public void NeverOverwritesAFileItCannotFullyRead()
    {
        using var folder = new TempFolder();
        var target = folder.File("snippets.toml");
        const string Broken = "[[snippet\nname = \"keep me\"";
        System.IO.File.WriteAllText(target, Broken);
        Assert.Throws<InvalidDataException>(() => SnippetFile.Write(target, [Snip("New", "n")]));
        Assert.Equal(Broken, System.IO.File.ReadAllText(target));

        const string Partial = "[[snippet]]\nname = \"ok\"\ntext = \"t\"\n\n[[snippet]]\nname = \"no text\"\n";
        System.IO.File.WriteAllText(target, Partial);
        var error = Assert.Throws<InvalidDataException>(() => SnippetFile.Write(target, [Snip("ok", "t")]));
        Assert.StartsWith("snippets.toml has 1 entries", error.Message, StringComparison.Ordinal);
        Assert.Equal(Partial, System.IO.File.ReadAllText(target));
    }

    [Fact]
    public void LimitsAreEnforced()
    {
        Assert.Throws<InvalidDataException>(() => SnippetFile.Validate([Snip(" ", "t")]));
        Assert.Throws<InvalidDataException>(() => SnippetFile.Validate([Snip("n", new string('x', SnippetFile.MaxText + 1))]));
        Assert.Throws<InvalidDataException>(() => SnippetFile.Validate([Snip(new string('n', SnippetFile.MaxName + 1), "t")]));
        SnippetFile.Validate([Snip("n", "t")]);
    }

    [Fact]
    public void SubtitleIsTheFirstLineCutTo80()
    {
        Assert.Equal(80, SnippetsFeature.Subtitle(new string('a', 200)).Length);
        Assert.Equal("one", SnippetsFeature.Subtitle("one\ntwo"));
        Assert.Equal("one", SnippetsFeature.Subtitle("one\r\ntwo"));
    }

    [Fact]
    public void EmptyQueryListsInFileOrderWithIndexIds()
    {
        using var folder = new TempFolder();
        var target = folder.File("snippets.toml");
        SnippetFile.Write(target, [Snip("Sig", "Best,\nMe"), Snip("Addr", "1 Road"), Snip("Date", "{date}")]);
        var rows = Started(target).Query(Typed(string.Empty));
        string[] ids = ["snip:0", "snip:1", "snip:2"];
        Assert.Equal(ids, rows.Select(r => r.Id));
        Assert.Equal("Best,", rows[0].Subtitle);
        Assert.All(rows, r => Assert.Equal(("snippets", ItemKind.Snippet), (r.Source, r.Kind)));
    }

    [Fact]
    public void KeywordsMatchAndTheBestScoreWins()
    {
        using var folder = new TempFolder();
        var target = folder.File("snippets.toml");
        SnippetFile.Write(target, [Snip("Address", "1 Road", "home"), Snip("Email sign-off", "Best", "signature", "regards")]);
        var feature = Started(target);
        Assert.Equal("snip:1", Assert.Single(feature.Query(Typed("regards"))).Id);
        Assert.Equal("snip:0", feature.Query(Typed("home"))[0].Id);
        Assert.Empty(feature.Query(Typed("zzzz")));
    }

    [Fact]
    public async Task EditsOutsideTheAppAreReadAndABrokenFileKeepsTheList()
    {
        using var folder = new TempFolder();
        var target = folder.File("snippets.toml");
        var feature = Started(target);
        Assert.Equal(2, feature.Query(Typed(string.Empty)).Count);
        SnippetFile.Write(target, [Snip("one", "1")]);
        System.IO.File.SetLastWriteTimeUtc(target, DateTime.UtcNow.AddMinutes(1));
        await feature.Prepare(Typed(string.Empty), TestContext.Current.CancellationToken);
        Assert.Single(feature.Query(Typed(string.Empty)));
        await System.IO.File.WriteAllTextAsync(target, "[[snippet", TestContext.Current.CancellationToken);
        System.IO.File.SetLastWriteTimeUtc(target, DateTime.UtcNow.AddMinutes(2));
        await feature.Prepare(Typed(string.Empty), TestContext.Current.CancellationToken);
        Assert.Single(feature.Query(Typed(string.Empty)));
    }

    [Fact]
    public async Task ExecutePastesTheExpansionAndReadsTheClipboardOnlyWhenAsked()
    {
        using var folder = new TempFolder();
        var target = folder.File("snippets.toml");
        var reads = 0;
        SnippetFile.Write(target, [Snip("d", "{date}{cursor}!"), Snip("c", "[{clipboard}]")]);
        var feature = Started(target, _ =>
        {
            reads++;
            return Task.FromResult<string?>("clip");
        });
        var rows = feature.Query(Typed(string.Empty));
        var primary = new FeatureAction(ActionKind.Primary, null);
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(new Outcome.Paste("2026-12-05!", 1), await feature.Execute(rows[0], primary, ct));
        Assert.Equal(0, reads);
        Assert.Equal(new Outcome.Paste("[clip]", 0), await feature.Execute(rows[1], primary, ct));
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task AClipboardThatCannotBeReadSaysWhyInsteadOfPastingEmpty()
    {
        using var folder = new TempFolder();
        var target = folder.File("snippets.toml");
        SnippetFile.Write(target, [Snip("c", "[{clipboard}]")]);
        const string why = "Install wl-clipboard so snippets can use {clipboard}";
        var feature = Started(target, _ => throw FeatureException.Other(why));
        var row = Assert.Single(feature.Query(Typed(string.Empty)));
        var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(row, new FeatureAction(ActionKind.Primary, null), TestContext.Current.CancellationToken));
        Assert.Equal(why, error.Message);
    }

    [Fact]
    public void StopForgetsTheListAndTheMetadataMatchesWindows()
    {
        using var folder = new TempFolder();
        var target = folder.File("snippets.toml");
        var feature = Started(target);
        feature.Stop();
        Assert.Empty(feature.Query(Typed(string.Empty)));
        Assert.Equal(("snippets", "Snippets", true), (feature.Id, feature.Title, feature.DefaultEnabled));
        Assert.Equal(SearchMode.Snippets, Assert.Single(feature.Modes));
        Assert.True(Frecency.IsPrivateSource("snippets"));
    }
}

/// <summary>Snippets' query() against the 0.5 ms budget, over the 500 snippets the file allows.</summary>
[Collection(Benches.Name)]
public class SnippetsBenchTests
{
    [Fact]
    public void QueryStaysUnderHalfAMillisecond()
    {
        using var folder = new TempFolder();
        var path = folder.File("snippets.toml");
        SnippetFile.Write(path, [.. Enumerable.Range(0, SnippetFile.MaxSnippets).Select(i => new Snippet($"Snippet {i}", "text", ["word" + i, "reply"]))]);
        var feature = new SnippetsFeature(path, _ => Task.FromResult<string?>(null));
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new NoSink(), new TaskScope()));
        var input = new Input(";reply", "reply", SearchMode.Snippets, 1);
        for (var i = 0; i < 50; i++)
        {
            _ = feature.Query(input);
        }

        // The best batch is the code's own cost; a stalled shared machine can spoil any one batch. A slow query is slow in every batch.
        var p95 = double.MaxValue;
        for (var batch = 0; batch < 5; batch++)
        {
            var times = new List<double>();
            for (var i = 0; i < 200; i++)
            {
                var start = Stopwatch.GetTimestamp();
                _ = feature.Query(input);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }

            times.Sort();
            p95 = Math.Min(p95, times[(int)(times.Count * 0.95)]);
        }

#if DEBUG
        Assert.True(p95 < 10, $"best p95 {p95} ms");
#else
        Assert.True(p95 < 0.5, $"best p95 {p95} ms");
#endif
    }

    private sealed class NoSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }
}
