using System.Globalization;
using System.Xml;

namespace Flick;

public class RatesTests
{
    private const long Day = 86_400_000;

    /// <summary>The ECB fixture the Rust tests read.</summary>
    internal static string Fixture() => File.ReadAllText(Vectors.Path("crates", "features", "tests", "fixtures", "eurofxref-daily.xml"));

    internal static RateRow[] Rows(MathRates rates) => [.. rates.PerEur.Select(pair => new RateRow(pair.Key, pair.Value, rates.Date, rates.FetchedAt))];

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    [Fact]
    public void ParsesFixture()
    {
        var rates = MathRates.Parse(Fixture(), 0);
        Assert.Equal("2026-10-16", rates.Date);
        Assert.Equal(1.0, rates.PerEur["EUR"]);
        Assert.Equal(1.1253, rates.PerEur["USD"]);
        Assert.True(rates.PerEur.Count > 25);
        Assert.Equal(84.385, rates.Convert(100, "EUR", "GBP") ?? 0, 9);
        Assert.Null(rates.Convert(1, "USD", "XXX"));
    }

    [Fact]
    public void MalformedXml()
    {
        Assert.Throws<XmlException>(() => MathRates.Parse("<a><b></a>", 0));
        Assert.Throws<InvalidDataException>(() => MathRates.Parse(string.Empty, 0));
        Assert.Throws<XmlException>(() => MathRates.Parse("<!DOCTYPE a [<!ENTITY x 'y'>]><a/>", 0));
    }

    [Fact]
    public void RatesVectors()
    {
        var rows = Vectors.Rows("rates.txt");
        MathRates? rates = null;
        var codes = 0;
        List<string> failures = [];
        foreach (var row in rows)
        {
            switch (row[0])
            {
                case "FIXTURE":
                    rates = MathRates.Parse(File.ReadAllText(Vectors.Path(row[1].Split('/'))), long.Parse(row[2], CultureInfo.InvariantCulture));
                    break;
                case "DATE":
                    Assert.Equal(row[1], rates?.Date);
                    break;
                case "RATE":
                    codes++;
                    Assert.True(rates is not null && rates.PerEur.TryGetValue(row[1], out var perEur) && perEur == Number(row[2]), row[1]);
                    break;
                case "ASK":
                    var ask = rates?.Ask(row[1]);
                    if (row[2] == "-")
                    {
                        Assert.True(ask is null, row[1]);
                        break;
                    }

                    var shown = ask is null ? null : rates?.Convert(ask.Amount, ask.From, ask.To);
                    var got = ask is null ? "-" : $"{ask.Amount.ToString(CultureInfo.InvariantCulture)} | {ask.From} | {ask.To} | {(shown is { } amount ? MathRates.Format(amount, ask.To) : "-")}";
                    var want = $"{Number(row[2]).ToString(CultureInfo.InvariantCulture)} | {row[3]} | {row[4]} | {row[5]}";
                    if (got != want)
                    {
                        failures.Add($"{row[1]}: got {got}, Windows shows {want}");
                    }

                    break;
                case "SUB":
                    Assert.Equal(row[3], rates?.Subtitle(row[1], long.Parse(row[2], CultureInfo.InvariantCulture)));
                    break;
                case "FMT":
                    Assert.Equal(row[3], MathRates.Format(Number(row[1]), row[2]));
                    break;
                case "XERR":
                    var kind = "parsed";
                    try
                    {
                        _ = MathRates.Parse(row[1], 0);
                    }
                    catch (InvalidDataException)
                    {
                        kind = "Empty";
                    }
                    catch (XmlException)
                    {
                        kind = "Xml";
                    }

                    Assert.True(kind == row[2], $"{row[1]}: {kind}, Windows {row[2]}");
                    break;
                default:
                    failures.Add("unknown row " + string.Join(" | ", row));
                    break;
            }
        }

        Assert.Empty(failures);
        Assert.Equal(codes, rates?.PerEur.Count);
    }

    [Theory]
    [InlineData("1,234,567 usd in inr", 1_234_567.0)]
    [InlineData("1500 usd in inr", 1500.0)]
    [InlineData("$ 1,000.5 to Rupees", 1000.5)]

    // A decimal comma is not read as a thousands group (1,5 would mean 15).
    [InlineData("1,5 eur in usd", null)]
    [InlineData("1,50 eur in usd", null)]
    [InlineData("12,3456 eur in usd", null)]
    [InlineData("1,,000 usd in inr", null)]
    public void ACommaOnlyGroupsThousands(string text, double? amount) =>
        Assert.Equal(amount, MathRates.Parse(Fixture(), 0).Ask(text)?.Amount);

    [Fact]
    public async Task FetchesOnceThenServesCurrency()
    {
        var xml = Fixture();
        var calls = 0;
        using var store = SqliteStore.OpenInMemory();
        var feature = new MathFeature(
            _ =>
            {
                calls++;
                return Task.FromResult(xml);
            },
            () => CalcTests.January,
            (_, _) => throw new OperationCanceledException());
        await feature.Refresh(store, true, TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);
        store.Flush();
        Assert.True(store.RatesLoad().Count > 25);
        var item = Assert.Single(feature.Query(CalcTests.Req("100 usd in inr")));
        var amount = MathRates.Parse(xml, CalcTests.January).Convert(100, "USD", "INR") ?? 0;
        Assert.Equal(MathRates.Format(amount, "INR"), item.Title);
        Assert.Equal("100 usd in inr · ECB rates 2026-10-16", item.Subtitle);
        Assert.Equal(item.Title, item.Payload?["value"]?.GetValue<string>());
    }

    [Fact]
    public async Task FreshCacheSkipsTheNetwork()
    {
        using var store = SqliteStore.OpenInMemory();
        store.RatesUpsert(Rows(MathRates.Parse(Fixture(), CalcTests.January - 3_600_000)));
        store.Flush();
        var calls = 0;
        List<long> waits = [];
        var feature = new MathFeature(
            _ =>
            {
                calls++;
                throw new HttpRequestException("offline");
            },
            () => CalcTests.January,
            (ms, _) =>
            {
                waits.Add(ms);
                throw new OperationCanceledException();
            });
        await feature.Refresh(store, true, TestContext.Current.CancellationToken);
        Assert.Equal(0, calls);
        Assert.Equal([MathFeature.MaxAgeMs - 3_600_000], waits);
        Assert.NotEmpty(feature.Query(CalcTests.Req("$20 in inr")));
    }

    [Fact]
    public async Task OfflineShowsTheAge()
    {
        using var store = SqliteStore.OpenInMemory();
        store.RatesUpsert(Rows(MathRates.Parse(Fixture(), CalcTests.January - (5 * Day))));
        store.Flush();
        var feature = new MathFeature(null, () => CalcTests.January);
        await feature.Refresh(store, true, TestContext.Current.CancellationToken);
        var item = Assert.Single(feature.Query(CalcTests.Req("100 eur to gbp")));
        Assert.Equal("100 eur to gbp · rates from 5 days ago", item.Subtitle);
        feature.Stop();
        Assert.All(feature.Query(CalcTests.Req("100 eur to gbp")), row => Assert.NotEqual(item.Subtitle, row.Subtitle));
    }

    [Fact]
    public async Task FailedFetchRetriesAfterAMinute()
    {
        var calls = 0;
        List<long> waits = [];
        var feature = new MathFeature(
            _ =>
            {
                calls++;
                throw new HttpRequestException("offline");
            },
            () => CalcTests.January,
            (ms, _) =>
            {
                waits.Add(ms);
                return waits.Count < 3 ? Task.CompletedTask : throw new OperationCanceledException();
            });
        await feature.Refresh(null, true, TestContext.Current.CancellationToken);
        Assert.Equal(3, calls);
        Assert.Equal(MathFeature.RetryMs, waits);
    }

    [Fact]
    public async Task RefreshOffUsesTheCacheOnly()
    {
        using var store = SqliteStore.OpenInMemory();
        store.RatesUpsert(Rows(MathRates.Parse(Fixture(), 0)));
        store.Flush();
        var calls = 0;
        var feature = new MathFeature(
            _ =>
            {
                calls++;
                return Task.FromResult(string.Empty);
            },
            () => CalcTests.January);
        await feature.Refresh(store, false, TestContext.Current.CancellationToken);
        Assert.Equal(0, calls);
        Assert.NotEmpty(feature.Query(CalcTests.Req("100 usd in inr")));
    }
}
