using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Flick;

// The cases come from crates/features/src/capture/{parse,markdown,obsidian,webhook,notion}.rs and detect.rs. vectors/ holds no capture file,
// so they are embedded here.
public class CaptureTests
{
    private static readonly DateOnly Today = new(2026, 10, 19);

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    private sealed class Secrets(Dictionary<string, string> values) : ISecretStore
    {
        public List<string> Asked { get; } = [];

        public Task<SecretString?> Read(SecretName name, CancellationToken cancellationToken)
        {
            Assert.Equal("integration", name.Kind);
            var key = $"{name.Id}@{name.Host}";
            Asked.Add(key);
            return Task.FromResult(values.TryGetValue(key, out var value) ? new SecretString(value) : null);
        }
    }

    private sealed class Recorder(params int[] statuses) : HttpMessageHandler
    {
        private int next;

        public List<(string Method, string Url, string Body, string? Auth)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Seen.Add((request.Method.Method, request.RequestUri!.ToString(), body, request.Headers.Authorization?.ToString()));
            var status = statuses[Math.Min(next++, statuses.Length - 1)];
            var json = request.RequestUri.AbsolutePath.StartsWith("/v1/data_sources", StringComparison.Ordinal)
                ? """{"properties":{"Name":{"type":"title"},"Cost":{"type":"number"},"When":{"type":"date"},"Tags":{"type":"multi_select"}}}"""
                : request.RequestUri.AbsolutePath.StartsWith("/v1/databases", StringComparison.Ordinal) ? """{"data_sources":[{"id":"ds1"}]}""" : "{}";
            return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static Input Req(string text) => new(text, text, SearchMode.Command, 1);

    private static Captured Log(string text)
    {
        var (kind, rest) = CaptureParse.SplitKeyword("log " + text)!.Value;
        return CaptureParse.Parse(kind, rest, Today);
    }

    private static CaptureFeature Started(AppConfig config, Secrets? secrets = null, HttpMessageHandler? handler = null)
    {
        var feature = new CaptureFeature(secrets ?? new Secrets([]), () => new DateTimeOffset(2026, 10, 19, 9, 5, 0, TimeSpan.Zero), handler, [TimeSpan.Zero, TimeSpan.Zero]);
        feature.Start(new FeatureCtx(new ConfigBox(config), null, new NullSink(), new TaskScope()));
        return feature;
    }

    private static AppConfig WithMarkdown(string file)
    {
        var config = new AppConfig();
        config.Integrations.MarkdownFile = file;
        return config;
    }

    [Fact]
    public void KeywordsSplitAndTolerateATypoInNoteAndTodoOnly()
    {
        Assert.Equal(CaptureKind.Log, CaptureParse.SplitKeyword("log 250 lunch")!.Value.Kind);
        Assert.Equal((CaptureKind.Note, "hi"), CaptureParse.SplitKeyword("NOTE hi")!.Value);
        Assert.Equal("buy milk", CaptureParse.SplitKeyword("todo  buy milk")!.Value.Body);
        Assert.Null(CaptureParse.SplitKeyword("log"));
        Assert.Null(CaptureParse.SplitKeyword("logs 1 x"));
        Assert.Equal(CaptureKind.Todo, CaptureParse.SplitKeyword("tood buy milk")!.Value.Kind);
        Assert.Equal(CaptureKind.Note, CaptureParse.SplitKeyword("noet hi")!.Value.Kind);
        Assert.Null(CaptureParse.SplitKeyword("hello world"));
    }

    [Fact]
    public void ALogLineFindsAmountTagsDateAndTime()
    {
        var simple = Log("250 lunch");
        Assert.Equal(250.0, simple.Amount);
        Assert.Equal("lunch", simple.Text);
        Assert.True(simple.IsClear);

        var full = Log("lunch with ana 12.5 #Food #team yesterday 12:30");
        Assert.Equal(12.5, full.Amount);
        Assert.Equal("lunch with ana", full.Text);
        Assert.Equal("food,team", string.Join(',', full.Tags));
        Assert.Equal(new DateOnly(2026, 10, 18), full.Date);
        Assert.Equal(new TimeOnly(12, 30), full.Time);

        Assert.Equal(9.99, Log("$9.99 coffee").Amount);
        Assert.Equal(1500.0, Log("1.5k rent").Amount);
        Assert.Equal(new DateOnly(2026, 1, 2), Log("taxi 2026-01-02").Date);
        Assert.False(Log("lunch").IsClear);
        Assert.False(Log("250").IsClear);
    }

    [Fact]
    public void NoteAndTodoStayRaw()
    {
        var (kind, rest) = CaptureParse.SplitKeyword("note call 250 people #idea")!.Value;
        var parsed = CaptureParse.Parse(kind, rest, Today);
        Assert.Equal("call 250 people #idea", parsed.Text);
        Assert.Null(parsed.Amount);
        Assert.Equal("idea", Assert.Single(parsed.Tags));
        Assert.True(parsed.IsClear);
    }

    [Fact]
    public void LinesAreMarkdownBullets()
    {
        var now = new TimeOnly(9, 5);
        Assert.Equal("- 09:05 lunch (250) #food", Log("250 lunch #food").Line(now));
        var (kind, rest) = CaptureParse.SplitKeyword("todo buy milk")!.Value;
        Assert.Equal("- [ ] buy milk", CaptureParse.Parse(kind, rest, Today).Line(now));
        Assert.Equal("- 09:05 a b (12.50)", Log("a\nb 12.5").Line(now));
        Assert.Equal("250 · lunch · #food", Log("250 lunch #food").Preview());
    }

    [Fact]
    public void WebhookFieldsCarryTheParsedValues()
    {
        var fields = Log("250 lunch #food 12:30").Fields();
        Assert.Equal("log", fields["kind"]!.GetValue<string>());
        Assert.Equal(250.0, fields["amount"]!.GetValue<double>());
        Assert.Equal("12:30", fields["time"]!.GetValue<string>());
        Assert.Null(fields["date"]);
        Assert.Equal("food", fields["tags"]![0]!.GetValue<string>());
    }

    [Theory]
    [InlineData("sk-ant-api03-abcdefghijkl", true)]
    [InlineData("key sk-proj-abcdefghijklmnopqrstuvwx", true)]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz0123", true)]
    [InlineData("AKIA" + "ABCDEFGHIJKLMNOP", true)]
    [InlineData("xoxb-1234567890-abcdef", true)]
    [InlineData("Authorization: bEaReR abcdefghijklmnop1234", true)]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----", true)]
    [InlineData("aB3xK9mQ2vL7nP4wR8tY6uI1oE5zC0dF", true)]
    [InlineData("the quick brown fox jumps over the lazy dog, twice", false)]
    [InlineData("/home/user/projects/launcher/src/main.rs", false)]
    [InlineData("risk-assessment-template-final.docx", false)]
    [InlineData("da39a3ee5e6b4b0d3255bfef95601890afd80709", false)]
    public void SecretsAreRecognisedAndOrdinaryTextIsNot(string text, bool secret) =>
        Assert.Equal(secret, SecretDetector.Find(text) is not null);

    [Fact]
    public void AppendingFixesAMissingNewline()
    {
        using var folder = new TempFolder();
        var file = folder.File("inbox.md");
        CaptureFiles.AppendMarkdown(file, "- one");
        File.WriteAllText(file, "- one");
        CaptureFiles.AppendMarkdown(file, "- two");
        CaptureFiles.AppendMarkdown(file, "- three");
        Assert.Equal("- one\n- two\n- three\n", File.ReadAllText(file));
    }

    [Fact]
    public void AMissingFolderOrUnsetFileIsNotWritten()
    {
        using var folder = new TempFolder();
        Assert.Throws<FeatureException>(() => CaptureFiles.AppendMarkdown(string.Empty, "x"));
        Assert.Throws<FeatureException>(() => CaptureFiles.AppendMarkdown(folder.File("nope/a.md"), "x"));
        Assert.False(Directory.Exists(folder.File("nope")));
    }

    [Fact]
    public void ADailyNoteIsCreatedThenAppended()
    {
        using var folder = new TempFolder();
        var vault = new ObsidianConfig { Vault = folder.Root };
        CaptureFiles.AppendDaily(vault, new DateOnly(2026, 10, 19), "- 09:00 a");
        CaptureFiles.AppendDaily(vault, new DateOnly(2026, 10, 19), "- 09:01 b");
        Assert.Equal("- 09:00 a\n- 09:01 b\n", File.ReadAllText(folder.File("2026-10-19.md")));
    }

    [Fact]
    public void TheDailyFolderIsCreatedInsideTheVaultWithTheConfiguredFormat()
    {
        using var folder = new TempFolder();
        var vault = new ObsidianConfig { Vault = folder.Root, DailyFolder = "Daily/2026", DailyNoteFormat = "YY.MM.DD" };
        CaptureFiles.AppendDaily(vault, new DateOnly(2026, 10, 19), "- x");
        Assert.True(File.Exists(folder.File("Daily/2026/26.10.19.md")));
    }

    [Theory]
    [InlineData("../up")]
    [InlineData("..")]
    [InlineData("/abs")]
    [InlineData("a/../../b")]
    public void AFolderThatEscapesTheVaultIsRefused(string daily)
    {
        using var folder = new TempFolder();
        var vault = new ObsidianConfig { Vault = folder.Root, DailyFolder = daily };
        Assert.Throws<FeatureException>(() => CaptureFiles.AppendDaily(vault, new DateOnly(2026, 10, 19), "- x"));
    }

    [Fact]
    public void ANoteFormatThatIsAPathIsRefusedAndAMissingVaultIsNotCreated()
    {
        using var folder = new TempFolder();
        var bad = new ObsidianConfig { Vault = folder.Root, DailyNoteFormat = "../YYYY" };
        Assert.Throws<FeatureException>(() => CaptureFiles.AppendDaily(bad, new DateOnly(2026, 10, 19), "- x"));
        var gone = new ObsidianConfig { Vault = folder.File("no-vault"), DailyFolder = "Daily" };
        Assert.Throws<FeatureException>(() => CaptureFiles.AppendDaily(gone, new DateOnly(2026, 10, 19), "- x"));
        Assert.False(Directory.Exists(folder.File("no-vault")));
    }

    [Fact]
    public void AFolderLinkedOutOfTheVaultIsRefusedBeforeAnythingIsCreated()
    {
        using var vault = new TempFolder();
        using var outside = new TempFolder();
        Directory.CreateSymbolicLink(vault.File("Daily"), outside.Root);
        var config = new ObsidianConfig { Vault = vault.Root, DailyFolder = "Daily/sub" };
        Assert.Throws<FeatureException>(() => CaptureFiles.AppendDaily(config, new DateOnly(2026, 10, 19), "- x"));
        Assert.False(Directory.Exists(Path.Combine(outside.Root, "sub")));
    }

    [Fact]
    public void ADanglingLinkAtTheNotePathIsRefusedAndNothingIsCreatedOutside()
    {
        using var vault = new TempFolder();
        using var outside = new TempFolder();
        Directory.CreateDirectory(vault.File("Daily"));
        var target = Path.Combine(outside.Root, "planted.txt");
        File.CreateSymbolicLink(Path.Combine(vault.File("Daily"), "2026-10-19.md"), target);
        var config = new ObsidianConfig { Vault = vault.Root, DailyFolder = "Daily" };
        Assert.Throws<FeatureException>(() => CaptureFiles.AppendDaily(config, new DateOnly(2026, 10, 19), "- x"));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task AWebhookGetsTheJsonBodyAndRetriesA5xxTwice()
    {
        var handler = new Recorder(503, 503, 200);
        using var http = new HttpClient(handler);
        await CaptureNet.PostWebhook(http, "http://127.0.0.1/hook", "127.0.0.1", new JsonObject { ["text"] = "lunch" }, [TimeSpan.Zero, TimeSpan.Zero], CancellationToken.None);
        Assert.Equal(3, handler.Seen.Count);
        Assert.Equal("""{"text":"lunch"}""", handler.Seen[2].Body);
    }

    [Fact]
    public async Task AWebhookGivesUpAfterTheDelaysAndDoesNotRetryA4xx()
    {
        using var failing = new HttpClient(new Recorder(503));
        var error = await Assert.ThrowsAsync<FeatureException>(() => CaptureNet.PostWebhook(failing, "http://127.0.0.1/h", "127.0.0.1", new JsonObject(), [TimeSpan.Zero, TimeSpan.Zero], CancellationToken.None));
        Assert.Contains("503", error.Message, StringComparison.Ordinal);

        var gone = new Recorder(404);
        using var http = new HttpClient(gone);
        await Assert.ThrowsAsync<FeatureException>(() => CaptureNet.PostWebhook(http, "http://127.0.0.1/h", "127.0.0.1", new JsonObject(), [TimeSpan.Zero, TimeSpan.Zero], CancellationToken.None));
        Assert.Single(gone.Seen);
    }

    [Fact]
    public async Task AConnectionResetMidBodyIsRetriedThenReportedAsUnreachable()
    {
        var handler = new CutOff();
        using var http = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<FeatureException>(() => CaptureNet.PostWebhook(http, "http://127.0.0.1/h", "127.0.0.1", new JsonObject(), [TimeSpan.Zero, TimeSpan.Zero], CancellationToken.None));
        Assert.Equal(3, handler.Calls);
        Assert.Contains("reach", error.Message, StringComparison.Ordinal);
    }

    // Answers 200, then the body ends early, as a connection reset mid-body does.
    private sealed class CutOff : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new CutContent() });
        }
    }

    private sealed class CutContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.FromException(new HttpIOException(HttpRequestError.ResponseEnded));

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Theory]
    [InlineData("https://evil.example/hook")]
    [InlineData("http://hooks.example/hook")]
    [InlineData("not a url")]
    public async Task AWebhookOnAnotherHostOrWithoutHttpsSendsNothing(string url)
    {
        var handler = new Recorder(200);
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<FeatureException>(() => CaptureNet.PostWebhook(http, url, "hooks.example", new JsonObject(), [], CancellationToken.None));
        Assert.Empty(handler.Seen);
    }

    [Fact]
    public async Task NotionMapsTheParsedFieldsToTheDatabaseProperties()
    {
        var handler = new Recorder(200);
        using var http = new HttpClient(handler);
        var schema = await CaptureNet.LoadSchema(http, "https://api.notion.com", "tok", "db1", CancellationToken.None);
        Assert.Equal(4, schema.PropertyCount);
        Assert.Equal("Bearer tok", handler.Seen[0].Auth);

        var page = schema.Page(Log("250 lunch #food"), Today);
        Assert.Equal("ds1", page["parent"]!["data_source_id"]!.GetValue<string>());
        var properties = page["properties"]!;
        Assert.Equal("lunch", properties["Name"]!["title"]![0]!["text"]!["content"]!.GetValue<string>());
        Assert.Equal(250.0, properties["Cost"]!["number"]!.GetValue<double>());
        Assert.Equal("2026-10-19", properties["When"]!["date"]!["start"]!.GetValue<string>());
        Assert.Equal("food", properties["Tags"]!["multi_select"]![0]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task AnUnparsedLineAsksNothingOfTheKeyringUntilExecute()
    {
        using var folder = new TempFolder();
        var secrets = new Secrets([]);
        var feature = Started(WithMarkdown(folder.File("inbox.md")), secrets);
        var rows = feature.Query(Req("log 250 lunch #food"));
        var row = Assert.Single(rows);
        Assert.Equal("Append to inbox.md", row.Title);
        Assert.Equal("250 · lunch · #food", row.Subtitle);
        Assert.Empty(secrets.Asked);

        var outcome = await feature.Execute(row, new FeatureAction(ActionKind.Primary), CancellationToken.None);
        Assert.IsType<Outcome.HideLauncher>(outcome);
        Assert.Equal("- 09:05 lunch (250) #food\n", File.ReadAllText(folder.File("inbox.md")));
    }

    [Fact]
    public async Task TextThatLooksLikeASecretIsBlockedAndNothingIsWritten()
    {
        using var folder = new TempFolder();
        var feature = Started(WithMarkdown(folder.File("inbox.md")));
        var text = "note " + "ghp_" + "abcdefghijklmnopqrstuvwxyz0123";
        var blocked = Assert.Single(feature.Query(Req(text)));
        Assert.Equal("Blocked: looks like a secret", blocked.Title);
        Assert.Empty(blocked.Actions);

        // A row built before the check existed would still be refused when it is run.
        var forced = new Item("capture:markdown", ItemKind.Capture, "x", "capture") { Payload = new JsonObject { ["target"] = "markdown", ["raw"] = text } };
        await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(forced, new FeatureAction(ActionKind.Primary), CancellationToken.None));
        Assert.False(File.Exists(folder.File("inbox.md")));
    }

    [Fact]
    public void UnrelatedEmptyOrUnconfiguredInputGivesTheRightRows()
    {
        var feature = Started(new AppConfig());
        Assert.Empty(feature.Query(Req("hello world")));
        Assert.Empty(feature.Query(Req("note   ")));
        var setup = Assert.Single(feature.Query(Req("note hi")));
        Assert.Equal("capture:setup", setup.Id);
        feature.Stop();
        Assert.Empty(feature.Query(Req("note hi")));
    }

    [Fact]
    public async Task AWebhookTargetReadsItsUrlFromTheKeyringBoundToItsHost()
    {
        var config = new AppConfig();
        config.Integrations.Webhooks.Add(new WebhookConfig { Name = "hooks", Enabled = true, Host = "127.0.0.1" });
        var secrets = new Secrets(new() { ["webhook.hooks@127.0.0.1"] = "http://127.0.0.1/secret-path" });
        var handler = new Recorder(204);
        var feature = Started(config, secrets, handler);
        var row = Assert.Single(feature.Query(Req("note hello")));
        Assert.Equal("Send to hooks", row.Title);
        await feature.Execute(row, new FeatureAction(ActionKind.Primary), CancellationToken.None);
        Assert.Equal(["webhook.hooks@127.0.0.1"], secrets.Asked);
        var sent = JsonNode.Parse(Assert.Single(handler.Seen).Body)!;
        Assert.Equal("hello", sent["text"]!.GetValue<string>());
        Assert.Equal("note", sent["fields"]!["kind"]!.GetValue<string>());
        Assert.Equal("2026-10-19", DateTimeOffset.Parse(sent["time"]!.GetValue<string>(), CultureInfo.InvariantCulture).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task ANotionTargetWithoutATokenOrWithoutAWebhookUrlFailsBeforeAnyRequest()
    {
        var config = new AppConfig();
        config.Integrations.Notion.DatabaseId = "db1";
        var handler = new Recorder(200);
        var feature = Started(config, new Secrets([]), handler);
        var row = Assert.Single(feature.Query(Req("log 5 tea")));
        var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(row, new FeatureAction(ActionKind.Primary), CancellationToken.None));
        Assert.Equal("Add the Notion token first", error.Message);
        Assert.Empty(handler.Seen);
    }

    [Fact]
    public void QueryStaysUnderTheBudget()
    {
        var feature = Started(WithMarkdown("/tmp/x.md"));
        var input = Req("log 250 lunch with the team #food yesterday 12:30");
        for (var i = 0; i < 100; i++)
        {
            feature.Query(input);
        }

        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (var i = 0; i < 100; i++)
        {
            feature.Query(input);
        }

        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds / 100 < 0.5);
    }
}
