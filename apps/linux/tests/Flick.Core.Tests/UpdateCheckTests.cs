namespace Flick;

// The version and staleness cases are update.rs's own tests; the rest pin the notify-only flow.
public class UpdateCheckTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private sealed class Stub(string? body) : IUpdateTransport
    {
        public List<Uri> Asked { get; } = [];

        public string? Body { get; set; } = body;

        public Task<string?> Get(Uri url, CancellationToken cancellationToken)
        {
            Asked.Add(url);
            return Task.FromResult(Body);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Feed(string version) => $$$"""{"version":"{{{version}}}","notes":"n","platforms":{}}""";

    [Theory]
    [InlineData("v1.2.4", "1.2.3", true)]
    [InlineData("2.0.0", "1.9.9", true)]
    [InlineData("0.10.0", "0.9.0", true)]
    [InlineData("1.3.0+build5", "1.2.3", true)]
    [InlineData("1.2.3", "1.2.3", false)]
    [InlineData("1.2.2", "1.2.3", false)]
    [InlineData("v1.3.0-beta.1", "1.2.3", false)]
    [InlineData("", "0.0.1", false)]
    [InlineData("v", "0.0.1", false)]
    [InlineData("latest", "0.0.1", false)]
    [InlineData("1.2", "0.0.1", false)]
    [InlineData("1.2.3.4", "0.0.1", false)]
    [InlineData("a.b.c", "0.0.1", false)]
    [InlineData("1.2.x", "0.0.1", false)]
    public void VersionsCompareAsWindowsDoes(string tag, string current, bool newer) => Assert.Equal(newer, UpdateCheck.IsNewer(tag, current));

    [Fact]
    public void StalenessIsOneDayOrABackwardClock()
    {
        const long Day = UpdateCheck.StaleSeconds;
        Assert.True(UpdateCheck.IsStale(Day, 0));
        Assert.True(UpdateCheck.IsStale(Day + 5, 0));
        Assert.False(UpdateCheck.IsStale(Day - 1, 0));
        Assert.False(UpdateCheck.IsStale(100, 100));
        Assert.True(UpdateCheck.IsStale(100, 200));
    }

    [Fact]
    public void TheFeedIsLatestJsonOnTheRepo()
    {
        Assert.Equal("https://github.com/akshit-bansal11/flick/releases/latest/download/latest.json", UpdateCheck.Feed.AbsoluteUri);
        Assert.Equal("https://github.com/akshit-bansal11/flick/releases/latest", UpdateCheck.ReleasePage.AbsoluteUri);
        Assert.Equal("0.2.0", UpdateCheck.FeedVersion(Feed("0.2.0")));
        Assert.Null(UpdateCheck.FeedVersion("[1]"));
        Assert.Null(UpdateCheck.FeedVersion("not json"));
    }

    [Fact]
    public async Task OffSendsNothing()
    {
        using var folder = new TempFolder();
        var config = new AppConfig();
        config.General.CheckUpdates = false;
        var stub = new Stub(Feed("9.0.0"));
        var check = new UpdateCheck(() => config, stub, folder.File("update.json"), "1.0.0", () => Start);

        Assert.IsType<UpdateResult.Off>(await check.Run(false, Ct));
        Assert.Empty(stub.Asked);
        Assert.False(File.Exists(folder.File("update.json")));
        Assert.Null(check.Known);
    }

    [Fact]
    public void CheckingIsOnByDefaultAsOnWindows() => Assert.True(new AppConfig().General.CheckUpdates);

    [Fact]
    public async Task ANewerReleaseIsAnnouncedOnceAndCheckedAtMostDaily()
    {
        using var folder = new TempFolder();
        var config = new AppConfig();
        var at = Start;
        var stub = new Stub(Feed("v1.1.0"));
        var check = new UpdateCheck(() => config, stub, folder.File("update.json"), "1.0.0", () => at);

        var first = Assert.IsType<UpdateResult.Available>(await check.Run(false, Ct));
        Assert.Equal("1.1.0", first.NewVersion);
        Assert.Equal(UpdateCheck.ReleasePage, first.Page);
        Assert.True(first.Notify);
        Assert.Equal(UpdateCheck.Feed, Assert.Single(stub.Asked));
        Assert.Equal(first, check.Known);

        at = Start.AddHours(23);
        Assert.IsType<UpdateResult.NotDue>(await check.Run(false, Ct));
        Assert.Single(stub.Asked);

        // A new instance reads the same state file: the day gate and the announced version survive a restart.
        var restarted = new UpdateCheck(() => config, stub, folder.File("update.json"), "1.0.0", () => at);
        Assert.IsType<UpdateResult.NotDue>(await restarted.Run(false, Ct));

        at = Start.AddDays(1);
        var again = Assert.IsType<UpdateResult.Available>(await restarted.Run(false, Ct));
        Assert.False(again.Notify);
        Assert.Equal(2, stub.Asked.Count);
    }

    [Fact]
    public async Task TheTrayCheckIgnoresTheSettingAndTheDayGate()
    {
        using var folder = new TempFolder();
        var config = new AppConfig();
        config.General.CheckUpdates = false;
        var stub = new Stub(Feed("1.0.0"));
        var check = new UpdateCheck(() => config, stub, folder.File("update.json"), "1.0.0", () => Start);

        Assert.IsType<UpdateResult.Latest>(await check.Run(true, Ct));
        Assert.IsType<UpdateResult.Latest>(await check.Run(true, Ct));
        Assert.Equal(2, stub.Asked.Count);

        stub.Body = Feed("1.0.1");
        Assert.True(Assert.IsType<UpdateResult.Available>(await check.Run(true, Ct)).Notify);
        Assert.True(Assert.IsType<UpdateResult.Available>(await check.Run(true, Ct)).Notify);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("""{"version":"soon"}""")]
    [InlineData("""{"notes":"no version"}""")]
    public async Task AnUnreadableFeedFails(string? body)
    {
        using var folder = new TempFolder();
        var check = new UpdateCheck(() => new AppConfig(), new Stub(body), folder.File("update.json"), "1.0.0", () => Start);

        Assert.IsType<UpdateResult.Failed>(await check.Run(false, Ct));
        Assert.False(File.Exists(folder.File("update.json")));
        Assert.Null(check.Known);
    }

    [Fact]
    public async Task ACorruptStateFileMeansCheckNow()
    {
        using var folder = new TempFolder();
        await File.WriteAllTextAsync(folder.File("update.json"), "{oops", Ct);
        var stub = new Stub(Feed("1.0.0"));
        var check = new UpdateCheck(() => new AppConfig(), stub, folder.File("update.json"), "1.0.0", () => Start);

        Assert.IsType<UpdateResult.Latest>(await check.Run(false, Ct));
        Assert.Single(stub.Asked);
    }

    [Fact]
    public async Task AFoundReleaseSurvivesARestartAndAFailedCheck()
    {
        using var folder = new TempFolder();
        var stub = new Stub(Feed("1.1.0"));
        var first = new UpdateCheck(() => new AppConfig(), stub, folder.File("update.json"), "1.0.0", () => Start);
        Assert.Equal(UpdateStateKind.NeverChecked, first.State.Kind);
        await first.Run(false, Ct);

        stub.Body = null;
        var second = new UpdateCheck(() => new AppConfig(), stub, folder.File("update.json"), "1.0.0", () => Start);
        second.Restore();
        await second.Run(true, Ct);
        Assert.Equal(new UpdateState(UpdateStateKind.Available, "1.1.0"), second.State);

        var updated = new UpdateCheck(() => new AppConfig(), stub, folder.File("update.json"), "1.1.0", () => Start);
        stub.Body = Feed("1.1.0");
        updated.Restore();
        Assert.Equal(UpdateStateKind.UpToDate, updated.State.Kind);
        await updated.Run(true, Ct);
        Assert.Equal(UpdateStateKind.UpToDate, updated.State.Kind);
    }

    [Fact]
    public void TheStatusLineSaysWhenItLastChecked()
    {
        var checkedToday = new UpdateState(UpdateStateKind.UpToDate, At: Start.ToUnixTimeSeconds());
        Assert.Equal("Up to date. Last checked today, 09:00", checkedToday.Text(Start, TimeZoneInfo.Utc));
        Assert.Equal("Up to date. Last checked 1 Dec, 09:00", checkedToday.Text(Start.AddDays(1), TimeZoneInfo.Utc));
        Assert.Equal("Not checked yet", new UpdateState(UpdateStateKind.NeverChecked).Text(Start, TimeZoneInfo.Utc));
    }
}
