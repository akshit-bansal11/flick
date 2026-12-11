using System.Globalization;

namespace Flick;

public class DevUtilsTests
{
    private static Input Calc(string text) => CalcTests.Req(text, SearchMode.Calc);

    private static string? Value(Item item) => item.Payload?["value"]?.GetValue<string>();

    /// <summary>The parse result as one word, as the Rust writer prints it.</summary>
    private static string Parsed(string text) => DevCommand.Parse(text) switch
    {
        null => "-",
        { Op: DevOp.UuidV4 } => "uuid4",
        { Op: DevOp.UuidV7 } => "uuid7",
        { Op: DevOp.Ulid } => "ulid",
        { Op: DevOp.Password } c => string.Create(CultureInfo.InvariantCulture, $"password:{c.Length}"),
        { Op: DevOp.Base64Encode } c => "b64enc:" + c.Argument,
        { Op: DevOp.Base64Decode } c => "b64dec:" + c.Argument,
        { Op: DevOp.UrlEncode } c => "urlenc:" + c.Argument,
        { Op: DevOp.UrlDecode } c => "urldec:" + c.Argument,
        { Op: DevOp.Sha256 } c => "sha256:" + c.Argument,
        { Op: DevOp.Sha512 } c => "sha512:" + c.Argument,
        { Op: DevOp.Timestamp } c => c.Argument is null ? "ts" : "ts:" + c.Argument,
        { } c => "json:" + c.Argument,
    };

    [Fact]
    public void DevUtilsVectors()
    {
        var rows = Vectors.Rows("devutils.txt");
        Assert.True(rows.Count > 80);
        var feature = new DevUtilsFeature(() => CalcTests.January, TimeZoneInfo.Utc);
        List<string> failures = [];
        void Expect(string? got, string want, string what)
        {
            if (got != want)
            {
                failures.Add($"{what}: got {got ?? "null"}, Windows shows {want}");
            }
        }

        foreach (var row in rows)
        {
            switch (row[0])
            {
                case "P":
                    Expect(Parsed(row[1]), row[2], "parse " + row[1]);
                    break;
                case "Q":
                    var items = feature.Query(Calc(row[1]));
                    var index = int.Parse(row[2], CultureInfo.InvariantCulture);
                    if (index >= items.Count)
                    {
                        failures.Add($"{row[1]}: no row {row[2]}");
                        break;
                    }

                    Expect(items[index].Title, row[3], row[1] + " title");
                    Expect(items[index].Subtitle, row[4], row[1] + " subtitle");
                    Expect(Value(items[index]), row[5], row[1] + " value");
                    break;
                case "QN":
                    Expect(feature.Query(Calc(row[1])).Count.ToString(CultureInfo.InvariantCulture), "0", row[1] + " row count");
                    break;
                case "JE":
                    // Only the subtitle: the title is the parser's own message, which differs per platform.
                    Expect(string.Join(",", feature.Query(Calc(row[1])).Select(item => item.Subtitle)), "Invalid JSON", row[1]);
                    break;
                case "U4":
                    Expect(DevIds.UuidV4(Convert.FromHexString(row[1])), row[2], "uuid4 " + row[1]);
                    break;
                case "U7":
                    Expect(DevIds.UuidV7(ulong.Parse(row[1], CultureInfo.InvariantCulture), Convert.FromHexString(row[2])), row[3], "uuid7 " + row[1]);
                    break;
                case "UL":
                    Expect(DevIds.Ulid(ulong.Parse(row[1], CultureInfo.InvariantCulture), Convert.FromHexString(row[2])), row[3], "ulid " + row[1]);
                    break;
                case "PW":
                    var state = ulong.Parse(row[2], CultureInfo.InvariantCulture);
                    var password = DevPassword.Make(int.Parse(row[1], CultureInfo.InvariantCulture), bound =>
                    {
                        state = unchecked((state * 6_364_136_223_846_793_005UL) + 1_442_695_040_888_963_407UL);
                        return (int)((state >> 33) % (ulong)bound);
                    });
                    Expect(password, row[3], $"password length {row[1]}, seed {row[2]}");
                    break;
                case "TU":
                    Expect(Try(() => DevTime.Utc(long.Parse(row[1], CultureInfo.InvariantCulture))), row[2], "utc " + row[1]);
                    break;
                case "TD":
                    Expect(Try(() => DevTime.Unix(row[1]).ToString(CultureInfo.InvariantCulture)), row[2], "unix " + row[1]);
                    break;
                default:
                    failures.Add("unknown row " + string.Join(" | ", row));
                    break;
            }
        }

        Assert.Empty(failures);
    }

    private static string Try(Func<string> body)
    {
        try
        {
            return body();
        }
        catch (DevException)
        {
            return "-";
        }
    }

    [Fact]
    public void KnownAnswers()
    {
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", DevEncode.Sha256("abc"));
        Assert.Equal("aGVsbG8=", DevEncode.Base64Encode("hello"));
        Assert.Equal("hello", DevEncode.Base64Decode("aGVsbG8="));
        Assert.Throws<DevException>(() => DevEncode.Base64Decode("not base64!!"));
        Assert.Equal("result is not UTF-8 text", Assert.Throws<DevException>(() => DevEncode.Base64Decode("/w==")).Message);
        Assert.Equal("a%20b%26c", DevEncode.UrlEncode("a b&c"));
        Assert.Equal("q=rust+lang", DevEncode.UrlDecode("q%3Drust+lang"));
        Assert.StartsWith("01ARYZ6S41", DevIds.Ulid(1_469_918_176_385, new byte[10]), StringComparison.Ordinal);
        Assert.Equal("{\n  \"a\": 1,\n  \"b\": [\n    true,\n    null\n  ]\n}", DevJson.Format("{\"b\":[true,null],\"a\":1}"));
        Assert.Equal("{\n  \"a\": 2\n}", DevJson.Format("{\"a\":1,\"a\":2}"));
        Assert.Equal("[\n  1.0,\n  1e20,\n  1.5e-7,\n  \"\\u0001\\n\"\n]", DevJson.Format("[1.0, 1e20, 15e-8, \"\\u0001\\n\"]"));
        Assert.Throws<DevException>(() => DevJson.Format("{'a':1}"));
        Assert.Throws<DevException>(() => DevJson.Format("[1e400]"));
    }

    [Fact]
    public void QueryRows()
    {
        const long Now = 1_700_000_000_123;
        var kolkata = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        var feature = new DevUtilsFeature(() => Now, kolkata);
        var stamps = feature.Query(Calc("ts"));
        Assert.Equal(["1700000000", "1700000000123", "2023-11-14T22:13:20Z"], stamps.Select(item => item.Title));
        Assert.Equal(["devutils:0", "devutils:1", "devutils:2"], stamps.Select(item => item.Id));
        Assert.Equal([1000f, 999f, 998f], stamps.Select(item => item.Score));
        var local = feature.Query(Calc("ts 1700000000"));
        Assert.Equal("2023-11-15 03:43:20 +05:30", local[^1].Title);
        Assert.Equal("Local time", local[^1].Subtitle);
        Assert.StartsWith("018bcfe5-687b-7", feature.Query(Calc("uuid v7"))[0].Title, StringComparison.Ordinal);
        var password = feature.Query(Calc("pw 32"))[0];
        Assert.Equal(32, password.Title.Length);
        Assert.Equal("Password, 32 characters", password.Subtitle);
        Assert.NotEqual(feature.Query(Calc("uuid"))[0].Title, feature.Query(Calc("uuid"))[0].Title);
        Assert.Equal(26, feature.Query(Calc("ulid"))[0].Title.Length);
        Assert.Empty(feature.Query(Calc("hello")));
        Assert.Equal([SearchMode.Calc], feature.Modes);
    }

    [Fact]
    public async Task CopyAnswersCopied()
    {
        var feature = new DevUtilsFeature(() => CalcTests.January, TimeZoneInfo.Utc);
        var item = feature.Query(Calc("sha256 abc"))[0];
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Value(item));
        Assert.IsType<Outcome.Copied>(await feature.Execute(item, new FeatureAction(ActionKind.CopyResult), TestContext.Current.CancellationToken));
    }
}
