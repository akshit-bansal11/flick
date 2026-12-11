using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>Emoji and symbols: the Rust tests of <c>crates/features/src/emoji/mod.rs</c>, and the guard on the embedded data.</summary>
public class EmojiTests
{
    private const string Fixture =
        "1F600\tgrinning face\tcheerful grin happy smile\tsmileys & emotion\t\t\n"
        + "1F604\tgrinning face with smiling eyes\tgrin happy smile\tsmileys & emotion\t\t\n"
        + "1F642\tslightly smiling face\tsmile\tsmileys & emotion\t\t\n"
        + "1F468-200D-1F4BB\tman technologist\tcoder developer\tpeople & body\t\t\n"
        + "110000\tbad\tinvalid scalar\tsymbols\t\t\n"
        + "short\tline\n";

    private const string Symbols =
        "00A9\tcopyright sign\tcopy\tlatin-1 supplement\tAlt+0169\n"
        + "2310\treversed not sign\t\tmisc technical\tAlt+169\n"
        + "2192\trightwards arrow\tarrow right\tarrows\t\n";

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    internal static Input Req(string text) => new(text, text, SearchMode.Emoji, 1);

    internal static EmojiFeature Started(Func<string[]>? data = null)
    {
        var feature = new EmojiFeature(data);
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new NullSink(), new TaskScope()));
        return feature;
    }

    private static EmojiFeature Loaded() => Started(() => [Fixture, Symbols]);

    [Fact]
    public void ParsesTheFixtureAndCountsSkippedLines()
    {
        var index = EmojiIndex.Parse(Fixture, Symbols);
        Assert.Equal(7, index.Rows.Count);
        Assert.Equal(2, index.Skipped);
    }

    [Fact]
    public void RanksExactThenPrefixThenKeyword()
    {
        var feature = Loaded();
        var names = feature.Query(Req("grinning face")).Select(item => item.Title).ToList();
        Assert.Equal("\U0001F600 grinning face", names[0]);
        Assert.Equal("\U0001F604 grinning face with smiling eyes", names[1]);
        var grin = feature.Query(Req("grin"));
        Assert.Equal(2, grin.Count);
        Assert.Equal("\U0001F600 grinning face", grin[0].Title);
        Assert.Equal(2, feature.Query(Req("happy")).Count);
        Assert.Equal(3, feature.Query(Req("smile")).Count);
    }

    [Theory]
    [InlineData("alt 169")]
    [InlineData("alt+0169")]
    public void AltCodesFindTheirRow(string text)
    {
        var rows = Loaded().Query(Req(text));
        Assert.Equal("\U000000A9 copyright sign", rows[0].Title);
        Assert.EndsWith("Alt+0169", rows[0].Subtitle, StringComparison.Ordinal);
    }

    [Fact]
    public void ABareFourDigitCodeAndAnUnknownCode()
    {
        var feature = Loaded();
        var bare = feature.Query(Req("0169"));
        Assert.Single(bare);
        Assert.Equal("emoji:00A9", bare[0].Id);
        Assert.Empty(feature.Query(Req("alt 9999")));
    }

    [Fact]
    public void AZwjSequenceStaysWhole()
    {
        var rows = Loaded().Query(Req("technologist"));
        Assert.Equal("\U0001F468\U0000200D\U0001F4BB", rows[0].Payload?["value"]?.GetValue<string>());
        Assert.Equal("emoji:1F468-200D-1F4BB", rows[0].Id);
    }

    [Fact]
    public void AnEmptyQueryShowsSmileysWithRecentPicksFirst()
    {
        var feature = Loaded();
        Assert.Equal(3, feature.Query(Req(string.Empty)).Count);
        var pick = feature.Query(Req("smile"))[^1];
        feature.OnChosen(Req("smile"), pick);
        Assert.Equal(pick.Id, feature.Query(Req(string.Empty))[0].Id);
        Assert.Equal(3, feature.Query(Req(string.Empty)).Count);
    }

    [Fact]
    public void UnknownInputHasNoRows()
    {
        var feature = Loaded();
        Assert.Empty(feature.Query(Req("qqqzzz")));
        Assert.Empty(feature.Query(Req("alt x")));
    }

    [Fact]
    public void StopFreesTheIndex()
    {
        var feature = Loaded();
        Assert.NotEmpty(feature.Query(Req("arrow")));
        feature.Stop();
        Assert.Null(feature.Index);
        Assert.Empty(feature.Query(Req("arrow")));
        Assert.Empty(feature.Query(Req(string.Empty)));
    }

    [Fact]
    public void TheRealDataParsesWithoutSkips()
    {
        var index = Started().Index;
        Assert.NotNull(index);
        Assert.Equal(0, index.Skipped);
        Assert.True(index.Rows.Count > 3000, $"{index.Rows.Count} rows");
    }

    [Fact]
    public void TheEmbeddedDataIsTheWindowsFileByteForByte()
    {
        foreach (var name in EmojiFeature.DataFiles)
        {
            var source = File.ReadAllBytes(Vectors.Path("crates", "features", "data", name["data/".Length..]));
            var embedded = Convert.ToHexStringLower(SHA256.HashData(EmojiFeature.DataBytes(name)));
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(source)), embedded);

            // vectors/data-hashes.txt: F | source under the repo root | its Mac copy | sha256. The same file must hash the same here.
            foreach (var row in Vectors.Rows("data-hashes.txt").Where(row => row[0] == "F" && row[1] == "crates/features/" + name))
            {
                Assert.Equal(row[3], embedded);
            }
        }
    }

    [Fact]
    public async Task EnterPastesAndCtrlShiftCCopies()
    {
        var feature = Loaded();
        var item = feature.Query(Req("copyright"))[0];
        var token = TestContext.Current.CancellationToken;
        Assert.Equal<Outcome>(new Outcome.Paste("\U000000A9", 0), await feature.Execute(item, new FeatureAction(ActionKind.Primary), token));
        Assert.IsType<Outcome.Copied>(await feature.Execute(item, new FeatureAction(ActionKind.CopyResult), token));
    }

    [Fact]
    public void Metadata()
    {
        var feature = new EmojiFeature();
        Assert.Equal("emoji", feature.Id);
        Assert.Equal(SearchMode.Emoji, Assert.Single(feature.Modes));
        Assert.True(feature.DefaultEnabled);
        Assert.True(char.IsUpper(feature.Title[0]));
        Assert.True(char.IsUpper(feature.Summary[0]));
        Assert.True(Frecency.IsPrivateSource(feature.Id));
    }
}
