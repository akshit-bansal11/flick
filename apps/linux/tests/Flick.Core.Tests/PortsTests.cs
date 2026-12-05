using System.Text.Json.Nodes;
using Tomlyn.Model;

namespace Flick;

public class PortsTests
{
    private sealed class FakeOs(KillResult killResult = KillResult.Done) : IPortsOs
    {
        public List<int> Killed { get; } = [];

        public Task<IReadOnlyList<ProcRow>> ByPort(int? port, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProcRow>>([Row(20, "b"), Row(10, "a")]);

        public Task<IReadOnlyList<ProcRow>> ByName(string needle, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProcRow>>([Row(2, "chrome")]);

        public Task<KillResult> Kill(int pid, CancellationToken cancellationToken)
        {
            Killed.Add(pid);
            return Task.FromResult(killResult);
        }
    }

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    private sealed class Clock
    {
        public long Now { get; set; } = 1000;
    }

    private static ProcRow Row(int pid, string name) =>
        new(pid, name, 120UL * 1024 * 1024, 7300, new string('x', 200), ["TCP 127.0.0.1:3000 LISTEN"]);

    private static (PortsFeature Feature, FakeOs Os, Clock Clock) Setup(KillResult killResult = KillResult.Done, AppConfig? config = null)
    {
        var os = new FakeOs(killResult);
        var clock = new Clock();
        var feature = new PortsFeature(os, () => clock.Now);
        feature.Start(new FeatureCtx(new ConfigBox(config ?? new AppConfig()), null, new NullSink(), new TaskScope()));
        return (feature, os, clock);
    }

    private static Input Req(string text) => new(text, text, SearchMode.Command, 1);

    private static FeatureAction Act(ActionKind kind, string? token = null) => new(kind, token);

    private static string TokenOf(Outcome outcome) => Assert.IsType<Outcome.NeedsConfirm>(outcome).Token;

    private static Item ProcessRow(int pid, string name) =>
        new($"ports:pid:{pid}", ItemKind.Process, $"{name} · PID {pid}", "ports")
        {
            Actions = [ActionKind.Kill],
            Payload = new JsonObject { ["pid"] = pid, ["name"] = name },
        };

    [Fact]
    public void ParseReadsPortAndProcessAsks()
    {
        Assert.Equal(new PortsAsk.OnPort(3000), PortsFeature.Parse("port 3000"));
        Assert.Equal(new PortsAsk.OnPort(null), PortsFeature.Parse(" Port "));
        Assert.Equal(new PortsAsk.ByProcessName("chrome"), PortsFeature.Parse("proc Chrome"));
        Assert.Equal(new PortsAsk.OnPort(3000), PortsFeature.Parse("potr 3000"));
        Assert.Equal(new PortsAsk.ByProcessName("chrome"), PortsFeature.Parse("prco chrome"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("proc")]
    [InlineData("port abc")]
    [InlineData("port 99999")]
    [InlineData("portal")]
    [InlineData("chrome")]
    public void ParseRejectsWhatIsNotAnAsk(string text) => Assert.Null(PortsFeature.Parse(text));

    [Fact]
    public void FuzzyPickFollowsTheRules()
    {
        string[] keywords = ["port", "proc"];

        Assert.Equal("port", Keywords.FuzzyPick("port", keywords));
        Assert.Null(Keywords.FuzzyPick("prot", keywords));
        Assert.Equal("port", Keywords.FuzzyPick("potr", keywords));
        Assert.Null(Keywords.FuzzyPick("por", keywords));
    }

    [Fact]
    public void FormatRowShowsConnectionsMemoryUptimeAndOptionallyTheCommand()
    {
        var (title, subtitle) = PortsFeature.FormatRow(Row(1234, "node"), false);
        Assert.Equal("node · PID 1234", title);
        Assert.Equal("TCP 127.0.0.1:3000 LISTEN · 120 MB · up 2 h 1 min", subtitle);

        var (_, withCommand) = PortsFeature.FormatRow(Row(1, "n"), true);
        Assert.EndsWith("…", withCommand, StringComparison.Ordinal);
        Assert.Contains(new string('x', 80), withCommand, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 81), withCommand, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0UL, "up 0 s")]
    [InlineData(59UL, "up 59 s")]
    [InlineData(60UL, "up 1 min")]
    [InlineData(3599UL, "up 59 min")]
    [InlineData(86399UL, "up 23 h 59 min")]
    [InlineData(90000UL, "up 1 d 1 h")]
    public void UptimeIsShownInTheLargestFittingUnit(ulong seconds, string expected)
    {
        var (_, subtitle) = PortsFeature.FormatRow(new ProcRow(1, "n", 0, seconds, string.Empty, []), false);

        Assert.EndsWith(expected, subtitle, StringComparison.Ordinal);
    }

    [Fact]
    public void QueryIsOneCheapRow()
    {
        var (feature, _, _) = Setup();

        var rows = feature.Query(Req("port 3000"));

        Assert.Single(rows);
        Assert.Equal("Show what's on port 3000", rows[0].Title);
        Assert.Empty(feature.Query(Req("hello")));
    }

    [Fact]
    public async Task ExecuteListsProcessesSortedByPid()
    {
        var (feature, _, _) = Setup();

        var outcome = await feature.Execute(feature.Query(Req("port 3000"))[0], Act(ActionKind.Primary), TestContext.Current.CancellationToken);

        var items = Assert.IsType<Outcome.ShowItems>(outcome).Items;
        Assert.Equal("ports:pid:10", items[0].Id);
        Assert.Equal(ItemKind.Process, items[0].Kind);
        Assert.Equal(ActionKind.Kill, Assert.Single(items[0].Actions));
        Assert.True(items[0].Score > items[1].Score);
    }

    [Fact]
    public async Task TheCommandLineFollowsTheOption()
    {
        var config = new AppConfig();
        config.Features["ports"] = new TomlTable { ["enabled"] = true, ["show_command_line"] = false };
        var (feature, _, _) = Setup(config: config);

        var outcome = await feature.Execute(feature.Query(Req("port"))[0], Act(ActionKind.Primary), TestContext.Current.CancellationToken);

        Assert.DoesNotContain("xxx", Assert.IsType<Outcome.ShowItems>(outcome).Items[0].Subtitle, StringComparison.Ordinal);
    }

    [Fact]
    public async Task KillNeedsAConfirmThenRunsOnce()
    {
        var (feature, os, clock) = Setup();
        var item = ProcessRow(10, "a");

        var token = TokenOf(await feature.Execute(item, Act(ActionKind.Kill), TestContext.Current.CancellationToken));
        Assert.Empty(os.Killed);

        clock.Now = 2000;
        Assert.IsType<Outcome.Done>(await feature.Execute(item, Act(ActionKind.Kill, token), TestContext.Current.CancellationToken));
        Assert.Equal(10, Assert.Single(os.Killed));

        // Single use.
        Assert.IsType<Outcome.NeedsConfirm>(await feature.Execute(item, Act(ActionKind.Kill, token), TestContext.Current.CancellationToken));
        Assert.Single(os.Killed);
    }

    [Fact]
    public async Task AnExpiredTokenOrAnotherPidDoesNotKill()
    {
        var (feature, os, clock) = Setup();
        var a = ProcessRow(10, "a");
        var b = ProcessRow(11, "b");

        var token = TokenOf(await feature.Execute(a, Act(ActionKind.Kill), TestContext.Current.CancellationToken));
        Assert.IsType<Outcome.NeedsConfirm>(await feature.Execute(b, Act(ActionKind.Kill, token), TestContext.Current.CancellationToken));

        token = TokenOf(await feature.Execute(a, Act(ActionKind.Kill), TestContext.Current.CancellationToken));
        clock.Now = 1000 + 3100;
        Assert.IsType<Outcome.NeedsConfirm>(await feature.Execute(a, Act(ActionKind.Kill, token), TestContext.Current.CancellationToken));
        Assert.Empty(os.Killed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task APidBelowTwoIsNeverKilled(int pid)
    {
        var (feature, os, _) = Setup();

        await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(ProcessRow(pid, "init"), Act(ActionKind.Kill), TestContext.Current.CancellationToken));
        Assert.Empty(os.Killed);
    }

    [Theory]
    [InlineData("Denied", "may need admin rights")]
    [InlineData("Gone", "no longer running")]
    [InlineData("Failed", "Could not end a")]
    public async Task AFailedKillSaysWhy(string result, string expected)
    {
        var (feature, _, _) = Setup(Enum.Parse<KillResult>(result));
        var item = ProcessRow(10, "a");
        var token = TokenOf(await feature.Execute(item, Act(ActionKind.Kill), TestContext.Current.CancellationToken));

        var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(item, Act(ActionKind.Kill, token), TestContext.Current.CancellationToken));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }
}
