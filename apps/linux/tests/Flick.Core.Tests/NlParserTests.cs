using System.Globalization;

namespace Flick;

/// <summary>
/// The offline phrase parser: known answers copied from the tests of <c>crates/decision/src/parser.rs</c> (today is Wednesday 2024-05-15),
/// then every row of <c>vectors/nlparse.txt</c>, written by the Rust test <c>nlparse_vectors</c>. Until the controller commits the file, the
/// vector test fails naming it.
/// </summary>
public class NlParserTests
{
    private const string Img = "jpg jpeg png webp heic gif bmp";
    private const string Sheet = "xlsx xls csv";
    private const string Doc = "docx doc odt rtf txt";
    private const string Slide = "pptx ppt odp";
    private const string Video = "mp4 mkv mov avi webm";
    private const string Audio = "mp3 flac wav m4a ogg";
    private const string Archive = "zip 7z rar tar gz";

    private static readonly DateOnly Wednesday = new(2024, 5, 15);

    /// <summary>Space-separated words, or <c>-</c> for none, as the vector file writes them.</summary>
    internal static string Words(IEnumerable<string> words) => string.Join(' ', words) is { Length: > 0 } joined ? joined : "-";

    /// <summary>A date filter as the vector file writes it.</summary>
    internal static string Range(DateRange? range) =>
        range is { } r ? string.Create(CultureInfo.InvariantCulture, $"{r.Start:yyyy-MM-dd}..{r.End:yyyy-MM-dd}") : "-";

    private static string[] Fields(ParsedPhrase parsed) =>
        [Words(parsed.Terms), Words(parsed.Roots.Select(root => root.ToString())), Words(parsed.Exts), Range(parsed.Modified)];

    [Theory]
    [InlineData("open my pfp from pictures", "-", "Pictures", Img, "-")]
    [InlineData("pdf from yesterday", "-", "-", "pdf", "2024-05-14..2024-05-14")]
    [InlineData("the invoice i downloaded last week", "invoice", "-", "-", "2024-05-06..2024-05-12")]
    [InlineData("screenshots from today", "-", "-", Img, "2024-05-15..2024-05-15")]
    [InlineData("budget sheet", "budget", "-", Sheet, "-")]
    [InlineData("resume.pdf", "resume", "-", "pdf", "-")]
    [InlineData("photos from march", "-", "-", Img, "2024-03-01..2024-03-31")]
    [InlineData("song from downloads", "-", "Downloads", Audio, "-")]
    [InlineData("that deck from last month", "-", "-", Slide, "2024-04-01..2024-04-30")]
    [InlineData("notes on desktop", "notes", "Desktop", "-", "-")]
    [InlineData("video from 3 days ago", "-", "-", Video, "2024-05-12..2024-05-12")]
    [InlineData("files from monday", "-", "-", "-", "2024-05-13..2024-05-13")]
    [InlineData("find tax return in my documents", "tax return", "Documents", "-", "-")]
    [InlineData("show me the report on the desktop", "report", "Desktop", "-", "-")]
    [InlineData("get my music from the music folder", "-", "Music", Audio, "-")]
    [InlineData("downloads folder zip", "-", "Downloads", Archive, "-")]
    [InlineData("archive from this week", "-", "-", Archive, "2024-05-13..2024-05-19")]
    [InlineData("slides from this month", "-", "-", Slide, "2024-05-01..2024-05-31")]
    [InlineData("spreadsheet from last year", "-", "-", Sheet, "2023-01-01..2023-12-31")]
    [InlineData("excel this year", "-", "-", Sheet, "2024-01-01..2024-12-31")]
    [InlineData("document from last 7 days", "-", "-", Doc, "2024-05-08..2024-05-15")]
    [InlineData("movie called inception", "inception", "-", Video, "-")]
    [InlineData("image named logo", "logo", "-", Img, "-")]
    [InlineData("clip from friday", "-", "-", Video, "2024-05-10..2024-05-10")]
    [InlineData("notes from wednesday", "notes", "-", "-", "2024-05-08..2024-05-08")]
    [InlineData("report in june", "report", "-", "-", "2023-06-01..2023-06-30")]
    [InlineData("report in may", "report", "-", "-", "2024-05-01..2024-05-31")]
    [InlineData("report in december", "report", "-", "-", "2023-12-01..2023-12-31")]
    [InlineData("a .pdf", "-", "-", "pdf", "-")]
    [InlineData(".docx contract", "contract", "-", "docx", "-")]
    [InlineData("Notes.TXT", "notes", "-", "txt", "-")]
    [InlineData("PHOTOS FROM PICTURES!", "-", "Pictures", Img, "-")]
    [InlineData("budget, sheet.", "budget", "-", Sheet, "-")]
    [InlineData("pictures folder holiday", "holiday", "Pictures", "-", "-")]
    [InlineData("holiday photos from the pictures folder", "holiday", "Pictures", Img, "-")]
    [InlineData("meeting notes from last month on desktop", "meeting notes", "Desktop", "-", "2024-04-01..2024-04-30")]
    [InlineData("find the pdf called taxes from last year", "taxes", "-", "pdf", "2023-01-01..2023-12-31")]
    [InlineData("pic pdf", "-", "-", Img + " pdf", "-")]
    [InlineData("photo photos", "-", "-", Img, "-")]
    [InlineData("which file was modified yesterday", "-", "-", "-", "2024-05-14..2024-05-14")]
    [InlineData("hello", "hello", "-", "-", "-")]
    [InlineData("", "-", "-", "-", "-")]
    [InlineData("open", "-", "-", "-", "-")]
    [InlineData("last", "-", "-", "-", "-")]
    [InlineData("in videos", "-", "Videos", "-", "-")]
    [InlineData("ppt from the docs", "-", "Documents", Slide, "-")]
    [InlineData("song track 2 days ago", "-", "-", Audio, "2024-05-13..2024-05-13")]
    [InlineData("report today yesterday", "report", "-", "-", "2024-05-14..2024-05-14")]
    [InlineData("last two days", "two days", "-", "-", "-")]
    [InlineData("report.final.pdf", "report.final", "-", "pdf", "-")]
    public void PhrasesParseAsOnWindows(string input, string terms, string roots, string exts, string modified)
    {
        string[] expected = [terms, roots, exts, modified];
        Assert.Equal(expected, Fields(NlParser.Parse(input, Wednesday)));
    }

    [Fact]
    public void ASameWeekdayIsAWeekAgoAndJanuaryRollsBack()
    {
        Assert.Equal("2024-05-06..2024-05-06", Range(NlParser.Parse("monday", new DateOnly(2024, 5, 13)).Modified));
        Assert.Equal("2023-12-01..2023-12-31", Range(NlParser.Parse("last month", new DateOnly(2024, 1, 10)).Modified));
        Assert.Equal("2024-02-01..2024-02-29", Range(NlParser.Parse("last month", new DateOnly(2024, 3, 1)).Modified));
    }

    [Fact]
    public void AHugeDayCountIsNoDate()
    {
        var parsed = NlParser.Parse("99999999 days ago", Wednesday);
        Assert.Null(parsed.Modified);
        Assert.Equal("99999999 days ago", Words(parsed.Terms));
    }

    [Theory]
    [InlineData("open my file")]
    [InlineData("a b c")]
    [InlineData("from x")]
    [InlineData("the x")]
    [InlineData("last")]
    [InlineData("yesterday")]
    [InlineData("invoice.pdf in")]
    [InlineData("My Photo")]
    public void NaturalPhrasesAreDetected(string text) => Assert.True(NlParser.IsNatural(text), text);

    [Theory]
    [InlineData("")]
    [InlineData("budget")]
    [InlineData("budget sheet")]
    [InlineData("notes pdf")]
    [InlineData("Chrome")]
    public void ShortPlainTextIsNotNatural(string text) => Assert.False(NlParser.IsNatural(text), text);

    [Theory]
    [InlineData("pdf", true)]
    [InlineData(".PNG", true)]
    [InlineData("docx", true)]
    [InlineData("mp4", true)]
    [InlineData("md", true)]
    [InlineData("pdf. ", true)]
    [InlineData("exe", false)]
    [InlineData("lnk", false)]
    [InlineData("xlsm", false)]
    [InlineData("zip", false)]
    [InlineData("sh", false)]
    [InlineData("desktop", false)]
    [InlineData("unknownext", false)]
    [InlineData("", false)]
    [InlineData("pdf:evil.exe", false)]
    public void OnlyAllowlistedTypesMayOpen(string ext, bool opens) => Assert.Equal(opens, NlParser.MayAutoOpen(ext));

    [Fact]
    public void EveryNlParseVectorHolds()
    {
        var rows = Vectors.Rows("nlparse.txt");
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var text = string.Join(" | ", row);
            switch (row[0])
            {
                case "P":
                    var today = DateOnly.ParseExact(row[1], "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    string[] parsed = ["P", row[1], row[2], .. Fields(NlParser.Parse(row[2], today))];
                    Assert.Equal(text, string.Join(" | ", parsed));
                    break;
                case "N":
                    Assert.Equal(text, string.Join(" | ", "N", row[1], NlParser.IsNatural(row[1]) ? "1" : "0"));
                    break;
                case "A":
                    Assert.Equal(text, string.Join(" | ", "A", row[1], NlParser.MayAutoOpen(row[1]) ? "1" : "0"));
                    break;
                default:
                    Assert.Fail($"vectors/nlparse.txt: unknown row kind in `{text}`");
                    break;
            }
        }
    }
}
