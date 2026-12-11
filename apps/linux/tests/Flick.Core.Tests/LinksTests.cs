using System.Text.Json.Nodes;

namespace Flick;

/// <summary>
/// Typed links and paths: known answers ported from the classifier tests of <c>crates/features/src/links/mod.rs</c> and the Mac app with Linux
/// paths, then the <c>any</c> and <c>linux</c> rows of <c>vectors/links.txt</c> (written by the Rust test <c>links_vectors</c>; until the
/// controller commits it, that test fails naming the file).
/// </summary>
public class LinksTests
{
    private const string Home = "/home/me";

    private sealed class FakeLauncher : IProcessLauncher
    {
        public List<string[]> Started { get; } = [];

        public string? Start(IReadOnlyList<string> argv, string? workingDirectory)
        {
            Started.Add([.. argv]);
            return null;
        }
    }

    private static Input Req(string text) => new(text, text, SearchMode.Command, 1);

    private static string Shown(string text) =>
        LinkClassifier.Classify(text, Home) is { } target ? $"{target.Kind} {target.Text}" : "-";

    [Theory]
    [InlineData("https://github.com/x", "url https://github.com/x")]
    [InlineData("HTTP://Example.com", "url http://example.com/")]
    [InlineData("github.com/x", "url https://github.com/x")]
    [InlineData("example.org", "url https://example.org/")]
    [InlineData("  example.org  ", "url https://example.org/")]
    [InlineData("docs.rs.dev:8080/a?b=c", "url https://docs.rs.dev:8080/a?b=c")]
    [InlineData("http://localhost:3000", "url http://localhost:3000/")]
    [InlineData("https://example.com:443/x", "url https://example.com/x")]
    [InlineData("/home/me/Docs", "path /home/me/Docs")]
    [InlineData("~/Downloads", "path /home/me/Downloads")]
    [InlineData("$HOME/Downloads", "path /home/me/Downloads")]
    [InlineData("${HOME}/Downloads", "path /home/me/Downloads")]
    [InlineData("/usr/share/applications/firefox.desktop", "path /usr/share/applications/firefox.desktop")]
    public void LinksAndPathsAreRecognisedAndNormalised(string text, string expected) => Assert.Equal(expected, Shown(text));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/")]
    [InlineData("~")]
    [InlineData("$HOME")]
    [InlineData("$HOMEx/a")]
    [InlineData("~user/a")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com")]
    [InlineData("https://bank.com@evil.com")]
    [InlineData("https://user:pw@example.com")]
    [InlineData("notes.md")]
    [InlineData("main.py")]
    [InlineData("archive.zip")]
    [InlineData("photo.mov")]
    [InlineData("a.sh")]
    [InlineData("example.invalid")]
    [InlineData("http://")]
    [InlineData("https://")]
    [InlineData("a b.com")]
    [InlineData("example.com/a b")]
    [InlineData("/a/../b")]
    [InlineData("~/../x")]
    [InlineData("/a/b?c")]
    [InlineData("/a|b")]
    [InlineData("/a<b")]
    [InlineData("/a\"b")]
    [InlineData("/a*b")]
    [InlineData("example.com\\x")]
    [InlineData("relative/path")]
    [InlineData("https://exa mple.com")]
    [InlineData("bit.ly.")]
    [InlineData("-a.com")]
    [InlineData("a-.com")]
    [InlineData("a..com")]
    [InlineData("example.com:")]
    [InlineData("example.com:123456")]
    [InlineData("example.com:80a")]
    [InlineData("line\nbreak.com")]
    [InlineData("/a\u0007b")]
    [InlineData("C:\\Users\\me")]
    [InlineData("C:/tmp/a")]
    [InlineData("\\\\server\\share")]
    public void TextThatMustNeverBeALinkOrPath(string text) => Assert.Equal("-", Shown(text));

    [Fact]
    public void TextPastTheLimitIsIgnored()
    {
        Assert.Null(LinkClassifier.Classify("https://example.com/" + new string('a', 2100), Home));
        Assert.Null(LinkClassifier.Classify("/" + new string('a', 2100), Home));
    }

    [Theory]
    [InlineData("/a/b.pdf", true)]
    [InlineData("/a/b.PDF", true)]
    [InlineData("/a/b.docx", true)]
    [InlineData("/a/b.mp4", true)]
    [InlineData("/a/b.zip", true)]
    [InlineData("/a/b.png", true)]
    [InlineData("/a/b.pdf/", true)]
    [InlineData("/a/b.desktop", false)]
    [InlineData("/a/b.sh", false)]
    [InlineData("/a/b.AppImage", false)]
    [InlineData("/a/b", false)]
    [InlineData("/a/b.pdf.", false)]
    [InlineData("/a/.bashrc", false)]
    [InlineData("/a", false)]
    public void OnlySafeDocumentsOpenThemselves(string path, bool safe) => Assert.Equal(safe, LinkClassifier.IsSafeDocument(path));

    [Fact]
    public void AnythingElseOpensItsFolder()
    {
        Assert.Equal("/a/b.pdf", LinkClassifier.OpenTarget("/a/b.pdf", isDirectory: false));
        Assert.Equal("/a/tool.sh", LinkClassifier.OpenTarget("/a/tool.sh", isDirectory: true));
        Assert.Equal("/a", LinkClassifier.OpenTarget("/a/run.sh", isDirectory: false));
        Assert.Equal("/", LinkClassifier.OpenTarget("/run.sh", isDirectory: false));
    }

    [Fact]
    public void TheRowSaysOpenFolderForAnythingNotASafeDocument()
    {
        var feature = new LinksFeature(new FakeLauncher(), Home);
        var folder = Assert.Single(feature.Query(Req("~/Downloads")));
        Assert.Equal("Open folder /home/me/Downloads", folder.Title);
        Assert.Equal("Path", folder.Subtitle);
        Assert.Equal("Open /home/me/a.pdf", Assert.Single(feature.Query(Req("~/a.pdf"))).Title);
        var link = Assert.Single(feature.Query(Req("github.com")));
        Assert.Equal("Open https://github.com/", link.Title);
        Assert.Equal("Link", link.Subtitle);
        Assert.Equal("links:https://github.com/", link.Id);
        Assert.Equal("links", link.Source);
        Assert.Equal([ActionKind.Primary], link.Actions);
        Assert.Equal("https://github.com/", link.Payload?["target"]?.GetValue<string>());
        Assert.Equal("url", link.Payload?["type"]?.GetValue<string>());
        Assert.Empty(feature.Query(Req("hello")));
    }

    [Fact]
    public async Task EnterOpensALinkAndChecksThePayloadAgain()
    {
        var launcher = new FakeLauncher();
        var feature = new LinksFeature(launcher, Home);
        var link = Assert.Single(feature.Query(Req("github.com/x")));
        var token = TestContext.Current.CancellationToken;
        Assert.IsType<Outcome.HideLauncher>(await feature.Execute(link, new FeatureAction(ActionKind.Primary), token));
        Assert.Equal(["xdg-open", "https://github.com/x"], Assert.Single(launcher.Started));

        Item[] forged =
        [
            link with { Payload = new JsonObject { ["target"] = "file:///etc/passwd", ["type"] = "url" } },
            link with { Payload = new JsonObject { ["target"] = "javascript:alert(1)", ["type"] = "url" } },
            link with { Payload = new JsonObject { ["target"] = "github.com", ["type"] = "path" } },
            link with { Payload = new JsonObject { ["target"] = "/etc", ["type"] = "url" } },
            link with { Payload = new JsonObject() },
        ];
        foreach (var bad in forged)
        {
            var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(bad, new FeatureAction(ActionKind.Primary), token));
            Assert.Equal("not a link or path", error.Message);
        }

        var copy = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(link, new FeatureAction(ActionKind.CopyPath), token));
        Assert.Equal("unsupported action", copy.Message);
        Assert.Single(launcher.Started);
    }

    [Fact]
    public async Task APathOpensItsRealLocationAndAProgramOpensItsFolder()
    {
        using var folder = new TempFolder();
        var doc = folder.File("a.pdf");
        var script = folder.File("run.sh");
        File.WriteAllText(doc, "x");
        File.WriteAllText(script, "#!/bin/sh");
        var alias = folder.File("alias.pdf");
        File.CreateSymbolicLink(alias, script);
        var launcher = new FakeLauncher();
        var feature = new LinksFeature(launcher, Home);
        var token = TestContext.Current.CancellationToken;

        foreach (var (typed, opens) in new[] { (doc, doc), (script, folder.Root), (folder.Root, folder.Root), (alias, folder.Root) })
        {
            var row = Assert.Single(feature.Query(Req(typed)));
            _ = await feature.Execute(row, new FeatureAction(ActionKind.Primary), token);
            Assert.Equal(["xdg-open", opens], launcher.Started[^1]);
        }

        var gone = Assert.Single(feature.Query(Req(folder.File("missing.pdf"))));
        var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(gone, new FeatureAction(ActionKind.Primary), token));
        Assert.Equal(LinksFeature.MissingMessage, error.Message);
        Assert.Equal(4, launcher.Started.Count);
    }

    [Fact]
    public void EveryLinksVectorForLinuxHolds()
    {
        var rows = Vectors.Rows("links.txt");
        Assert.All(rows, row => Assert.Equal("L", row[0]));
        var mine = rows.Where(row => row[1] is "any" or "linux").ToList();
        Assert.NotEmpty(mine);
        var feature = new LinksFeature(new FakeLauncher(), Home);
        foreach (var row in mine)
        {
            var target = LinkClassifier.Classify(row[2], Home);
            var verb = target is null ? "-" : feature.Query(Req(target.Text))[0].Title[..^(target.Text.Length + 1)];
            string[] actual = ["L", row[1], row[2], target?.Kind ?? "-", target?.Text ?? "-", verb];
            Assert.Equal(string.Join(" | ", row), string.Join(" | ", actual));
        }
    }
}
