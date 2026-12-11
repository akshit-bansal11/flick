using System.Text.Json.Nodes;

namespace Flick;

public class SysCmdTests
{
    private sealed class FakeExec(bool hibernate = true, bool trash = true) : ISysExec
    {
        public List<string> Ran { get; } = [];

        public IReadOnlySet<string> Probe()
        {
            HashSet<string> ids = ["lock", "sleep", "restart", "shutdown", "sign_out", "wifi_on", "wifi_off", "bluetooth_on", "bluetooth_off"];
            if (hibernate)
            {
                ids.Add("hibernate");
            }

            if (trash)
            {
                ids.Add("empty_trash");
            }

            return ids;
        }

        public Task<string?> Run(string id, CancellationToken cancellationToken)
        {
            Ran.Add(id);
            return Task.FromResult<string?>(id == "wifi_on" ? "Your desktop refused the command" : null);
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

    private static (SysCmdFeature Feature, FakeExec Exec, Clock Clock) Setup(bool hibernate = true, bool trash = true)
    {
        var exec = new FakeExec(hibernate, trash);
        var clock = new Clock();
        var feature = new SysCmdFeature(exec, () => clock.Now);
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new NullSink(), new TaskScope()));
        return (feature, exec, clock);
    }

    private static Input Req(string text) => new(text, text, SearchMode.Command, 1);

    private static Item First(SysCmdFeature feature, string text) => feature.Query(Req(text))[0];

    private static FeatureAction Act(string? token = null) => new(ActionKind.Primary, token);

    private static string TokenOf(Outcome outcome)
    {
        var confirm = Assert.IsType<Outcome.NeedsConfirm>(outcome);
        Assert.Equal(3000UL, confirm.ExpiresMs);
        return confirm.Token;
    }

    [Fact]
    public async Task TheFirstEnterNeverRunsTheSecondRunsOnce()
    {
        var (feature, exec, clock) = Setup();
        var item = First(feature, "shut");

        var token = TokenOf(await feature.Execute(item, Act(), TestContext.Current.CancellationToken));
        Assert.Empty(exec.Ran);

        clock.Now = 3500;
        Assert.IsType<Outcome.HideLauncher>(await feature.Execute(item, Act(token), TestContext.Current.CancellationToken));
        Assert.Equal("shutdown", Assert.Single(exec.Ran));

        // The token is single use.
        TokenOf(await feature.Execute(item, Act(token), TestContext.Current.CancellationToken));
        Assert.Single(exec.Ran);
    }

    [Fact]
    public async Task AnExpiredTokenNeedsANewConfirm()
    {
        var (feature, exec, clock) = Setup();
        var item = First(feature, "restart");
        var token = TokenOf(await feature.Execute(item, Act(), TestContext.Current.CancellationToken));

        clock.Now = 1000 + 3100;
        TokenOf(await feature.Execute(item, Act(token), TestContext.Current.CancellationToken));
        Assert.Empty(exec.Ran);
    }

    [Fact]
    public async Task ATokenIsBoundToItsCommand()
    {
        var (feature, exec, _) = Setup();
        var restart = First(feature, "reboot");
        var trash = First(feature, "empty trash");
        var token = TokenOf(await feature.Execute(restart, Act(), TestContext.Current.CancellationToken));

        TokenOf(await feature.Execute(trash, Act(token), TestContext.Current.CancellationToken));
        Assert.Empty(exec.Ran);
    }

    [Fact]
    public async Task AGuessedTokenDoesNotRun()
    {
        var (feature, exec, _) = Setup();

        TokenOf(await feature.Execute(First(feature, "shut"), Act("0123456789abcdef0123456789abcdef"), TestContext.Current.CancellationToken));
        Assert.Empty(exec.Ran);
    }

    [Fact]
    public async Task AStoppedFeatureForgetsItsTokensAndOffersNothing()
    {
        var (feature, exec, _) = Setup();
        var item = First(feature, "shut");
        var token = TokenOf(await feature.Execute(item, Act(), TestContext.Current.CancellationToken));

        feature.Stop();

        Assert.Empty(feature.Query(Req("shut")));
        await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(item, Act(token), TestContext.Current.CancellationToken));
        Assert.Empty(exec.Ran);
    }

    [Fact]
    public async Task AnUnguardedCommandRunsOnceAndAnErrorIsReadable()
    {
        var (feature, exec, _) = Setup();

        Assert.IsType<Outcome.HideLauncher>(await feature.Execute(First(feature, "lock"), Act(), TestContext.Current.CancellationToken));
        Assert.Equal("lock", Assert.Single(exec.Ran));

        var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(First(feature, "wifi on"), Act(), TestContext.Current.CancellationToken));
        Assert.Contains("refused", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void QueryMatchesAliasesAndOffersOnlyWhatTheMachineCan()
    {
        var (feature, _, _) = Setup();
        Assert.Equal("Shut down", First(feature, "shut").Title);
        Assert.Equal("Bluetooth off", First(feature, "bt off").Title);
        Assert.Equal("Empty Trash", First(feature, "empty bin").Title);
        Assert.Equal("syscmd", First(feature, "off").Source);
        Assert.Empty(feature.Query(Req("xyz")));
        Assert.Single(feature.Query(Req("hib")));

        var (without, _, _) = Setup(hibernate: false, trash: false);
        Assert.Empty(without.Query(Req("hib")));
        Assert.Empty(without.Query(Req("empty trash")));
    }

    [Fact]
    public void AGuardedRowSaysSo()
    {
        var (feature, _, _) = Setup();

        Assert.Equal("Press Enter twice to confirm", First(feature, "shut").Subtitle);
        Assert.Equal("System command", First(feature, "lock").Subtitle);
    }

    private static string? Top(SysCmdFeature feature, string text) =>
        feature.Query(Req(text)).OrderByDescending(item => item.Score).Select(item => item.Title).FirstOrDefault();

    [Fact]
    public void FuzzyQueriesFindCommands()
    {
        var (feature, _, _) = Setup();

        Assert.Equal("Sleep", Top(feature, "slep"));
        Assert.Equal("Shut down", Top(feature, "shtdwn"));
        Assert.Equal("Bluetooth off", Top(feature, "blutooth off"));
        Assert.Equal("Sleep", Top(feature, "sleeo"));
        Assert.Equal("Lock", Top(feature, "lock"));
        Assert.All(feature.Query(Req("ab")), item => Assert.True(item.Score >= 0.6f));
    }

    [Fact]
    public void QueryStaysWithinBudget()
    {
        var (feature, _, _) = Setup();
        string[] queries = ["slep", "shtdwn", "blutooth off", "lock", "wifi", "xyzzy"];
        for (var warm = 0; warm < 50; warm++)
        {
            feature.Query(Req(queries[warm % queries.Length]));
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++)
        {
            feature.Query(Req(queries[i % queries.Length]));
        }

        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(500), watch.Elapsed.ToString());
    }
}
