namespace Flick;

public sealed class ModelRefreshTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-15T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void RecordsTrimCapAndDropRepeats()
    {
        var overlong = new string('a', 150);
        var records = ModelRefresh.RecordsFrom([new ModelInfo(" m1 "), new ModelInfo("m1"), new ModelInfo("  "), new ModelInfo(overlong)], local: false);

        Assert.Equal(new[] { "m1", new string('a', 100) }, records.Select(r => r.Id));
    }

    [Fact]
    public void ALocalProviderIsFree()
    {
        var record = Assert.Single(ModelRefresh.RecordsFrom([new ModelInfo("mystery-local")], local: true));

        Assert.Equal(0.0, record.Caps.PriceIn);
        Assert.Equal(0.0, record.Caps.PriceOut);
    }

    [Fact]
    public void AListOlderThanAWeekIsStale()
    {
        Assert.True(ModelRefresh.NeedsRefresh(null, Now));
        Assert.True(ModelRefresh.NeedsRefresh("garbage", Now));
        Assert.True(ModelRefresh.NeedsRefresh("2026-12-07T23:59:00Z", Now));
        Assert.False(ModelRefresh.NeedsRefresh("2026-12-08T00:01:00Z", Now));
    }

    [Fact]
    public void ErrorCodesNameTheCauseOnly()
    {
        Assert.Equal("no_key", ModelRefresh.ErrorCode(ProviderException.NoKey("h")));
        Assert.Equal("host_mismatch", ModelRefresh.ErrorCode(ProviderException.HostMismatch("a", "b")));
        Assert.Equal("network", ModelRefresh.ErrorCode(ProviderException.Status(500)));
        Assert.Equal("no_models", ModelRefresh.ErrorCode(FeatureException.Other("x")));
    }

    [Fact]
    public void ApplyModelsFillsAnEmptyModelAndKeepsTheCheapestOthers()
    {
        var config = new AppConfig();
        var entry = config.Providers.Entries["openai"];
        entry.Model = string.Empty;
        ModelRecord Rec(string id, double? price) => new(id, new ModelCaps([], false, false, price, price));

        ProviderSettings.ApplyModels(config, "openai", [Rec("first", 9), Rec("dear", 5), Rec("cheap", 1), Rec("unknown", null)]);

        entry = config.Providers.Entries["openai"];
        Assert.Equal("first", entry.Model);
        Assert.Equal(new[] { "cheap", "dear", "unknown" }, entry.Models);
    }

    [Fact]
    public void ApplyModelsRefusesAnEmptyList()
    {
        var config = new AppConfig();

        Assert.Throws<FeatureException>(() => ProviderSettings.ApplyModels(config, "openai", []));
    }

    [Fact]
    public void TheStoreReplacesOneProviderAndWritesTheFile()
    {
        string? written = null;
        var store = new ModelStore(() => null, text => written = text);

        Assert.True(store.Replace("openai", [new ModelRecord("m", ModelCaps.Unknown)], "2026-12-15T00:00:00Z"));

        Assert.Equal(new[] { "m" }, store.Current.Providers["openai"].Select(r => r.Id));
        Assert.Equal(new[] { "m" }, ModelIndex.FromJson(written!).Providers["openai"].Select(r => r.Id));
    }

    [Fact]
    public void AFileThatCannotBeWrittenKeepsTheIndexInMemory()
    {
        var store = new ModelStore(() => null, _ => throw new IOException("disk"));

        Assert.False(store.Replace("openai", [new ModelRecord("m", ModelCaps.Unknown)], "2026-12-15T00:00:00Z"));
        Assert.Single(store.Current.Providers["openai"]);
    }

    [Fact]
    public void TheStoreReadsTheFileOnce()
    {
        var index = ModelIndex.Empty.With("openai", [new ModelRecord("m", ModelCaps.Unknown)], "2026-12-15T00:00:00Z");
        var store = new ModelStore(() => index.ToJson(), _ => { });

        Assert.Single(store.Current.Providers["openai"]);
    }

    [Fact]
    public void DueNeedsAnEnabledProviderWithItsKeyAndAStaleList()
    {
        var config = new AppConfig();
        config.Providers.Entries["openai"].Enabled = true;
        config.Providers.Entries["openrouter"].Enabled = true;
        var fresh = ModelIndex.Empty.With("openrouter", [new ModelRecord("m", ModelCaps.Unknown)], Now.ToString("O", System.Globalization.CultureInfo.InvariantCulture));

        Assert.Empty(ModelRefresh.Due(config, ModelIndex.Empty, Now, _ => false));
        Assert.Equal(new[] { "openai", "openrouter" }, ModelRefresh.Due(config, ModelIndex.Empty, Now, _ => true).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "openai" }, ModelRefresh.Due(config, fresh, Now, _ => true));
    }

    [Fact]
    public async Task ARefreshMergesTheListAndRewritesTheShortlist()
    {
        var path = Path.Combine(Path.GetTempPath(), "flick-refresh-" + Guid.NewGuid().ToString("N") + ".toml");
        try
        {
            var settings = new SettingsStore(new ConfigBox(new AppConfig()), path, safeToSave: true);
            var store = new ModelStore(() => null, _ => { });
            var refresher = new ModelRefresher(store, settings, (_, _) => Task.FromResult<IReadOnlyList<ModelInfo>>([new ModelInfo("gpt-x", PriceIn: 1, PriceOut: 2), new ModelInfo("gpt-y")]), _ => { });

            await refresher.Refresh("openai", TestContext.Current.CancellationToken);

            Assert.Equal(new[] { "gpt-x", "gpt-y" }, store.Current.Providers["openai"].Select(r => r.Id));
            Assert.Contains("openai", store.Current.Fetched.Keys);
            Assert.Contains("gpt-x", settings.Box.Current.Providers.Entries["openai"].Models.Append(settings.Box.Current.Providers.Entries["openai"].Model));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AFailedFetchIsKeptAsACodeAndTheListIsLeftAlone()
    {
        var path = Path.Combine(Path.GetTempPath(), "flick-refresh-" + Guid.NewGuid().ToString("N") + ".toml");
        try
        {
            var settings = new SettingsStore(new ConfigBox(new AppConfig()), path, safeToSave: true);
            var store = new ModelStore(() => null, _ => { });
            var done = new TaskCompletionSource();
            var log = new List<string>();
            var refresher = new ModelRefresher(store, settings, (_, _) => throw ProviderException.NoKey("secret-host"), log.Add) { Changed = () => done.TrySetResult() };

            refresher.Spawn("openai", TestContext.Current.CancellationToken);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            Assert.Equal("no_key", refresher.Errors["openai"]);
            Assert.False(refresher.IsBusy("openai"));
            Assert.False(store.Current.Providers.ContainsKey("openai"));
            Assert.DoesNotContain(log, line => line.Contains("secret-host", StringComparison.Ordinal));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
