namespace Flick;

/// <summary>The capture folder rules on POSIX paths, the formats Linux saves, the BMP writer and the tesseract output helpers.</summary>
public class SnipFilesTests
{
    [Theory]
    [InlineData("/home/a/Flick", "/home/a/Flick", true)]
    [InlineData("/home/a/Flick/shots", "/home/a/Flick", true)]
    [InlineData("/home/a/Flick/x/../shots", "/home/a/Flick/", true)]
    [InlineData("/home/a/Flick2", "/home/a/Flick", false)]
    [InlineData("/home/a/flick/shots", "/home/a/Flick", false)]
    [InlineData("/home/a/Flick", "/home/a/Flick/shots", false)]
    [InlineData("/home/a/Flick/../Other", "/home/a/Flick", false)]
    [InlineData("/home/a/Flick", "", false)]
    public void InsideIsCaseSensitiveWithDotsResolved(string folder, string other, bool inside) => Assert.Equal(inside, SnipFiles.IsInside(folder, other));

    [Fact]
    public void LinuxWritesPngAndBmpAndFallsBackToPng()
    {
        Assert.Equal("bmp", SnipFiles.Writable("bmp"));
        Assert.Equal("png", SnipFiles.Writable("jpg"));
        Assert.Equal("png", SnipFiles.Writable("webp"));
    }

    [Fact]
    public void TheFolderDefaultsToPicturesAndMustBeAbsolute()
    {
        Assert.Equal(Path.Combine("/home/a/Pictures", Brand.DisplayName), SnipFiles.Resolve("  ", "/home/a/Pictures"));
        Assert.Equal("/srv/caps", SnipFiles.Resolve(" /srv/caps ", "/home/a/Pictures"));
        Assert.Null(SnipFiles.Check(string.Empty));
        Assert.NotNull(SnipFiles.Check("caps"));
        using var dir = new TempFolder();
        var made = dir.File("new");
        Assert.Null(SnipFiles.Check(made));
        Assert.True(Directory.Exists(made));
    }

    [Fact]
    public void BmpIsBottomUpBgrWithPaddedRows()
    {
        // 1 wide, 2 high: red on top, blue below. Each 3-byte row pads to 4.
        byte[] rgba = [255, 0, 0, 255, 0, 0, 255, 255];
        var bmp = SnipFiles.Encode("bmp", rgba, 1, 2);
        Assert.Equal(54 + 8, bmp.Length);
        Assert.Equal((byte)'B', bmp[0]);
        Assert.Equal((byte)'M', bmp[1]);
        Assert.Equal(new byte[] { 255, 0, 0 }, bmp[54..57]);
        Assert.Equal(new byte[] { 0, 0, 255 }, bmp[58..61]);
    }

    [Fact]
    public void TesseractOutputIsTrimmedAndCounted()
    {
        var text = TextOcr.Clean("\n\n  Hello  \r\nworld\n\n\f");
        Assert.Equal("  Hello\nworld", text);
        Assert.Equal(2, TextOcr.Lines(text));
        Assert.Equal(0, TextOcr.Lines(TextOcr.Clean("\f\n")));
    }

    [Fact]
    public void LanguagesSkipTheHeadingAndNonLanguagesWithEnglishFirst()
    {
        var installed = TextOcr.Languages("List of available languages in \"/usr/share/tessdata/\" (4):\ndeu\neng\nosd\nequ\nfra\n");
        string[] expected = ["deu", "eng", "fra"];
        Assert.Equal(expected, installed);
        Assert.Equal("eng+deu+fra", TextOcr.LanguageArgument(installed));
        Assert.Null(TextOcr.LanguageArgument([]));
    }

    [Fact]
    public void CopyTextNeedsTesseractAndRecordItsEncoder()
    {
        Assert.Equal(TextOcr.Missing, TextOcr.Unavailable(SnipFn.Text, tesseract: false, recorder: null));
        Assert.Null(TextOcr.Unavailable(SnipFn.Text, tesseract: true, recorder: "x"));
        Assert.Null(TextOcr.Unavailable(SnipFn.Shot, tesseract: false, recorder: "x"));
        Assert.Equal("Install ffmpeg", TextOcr.Unavailable(SnipFn.Record, tesseract: true, recorder: "Install ffmpeg"));
        Assert.Null(TextOcr.Unavailable(SnipFn.Record, tesseract: false, recorder: null));
        Assert.Equal(TextOcr.Missing, TextOcr.Unavailable(SnipFn.AiText, tesseract: false, recorder: null));
        Assert.Null(TextOcr.Unavailable(SnipFn.AiShot, tesseract: false, recorder: "x"));
        Assert.Equal("Install ffmpeg", TextOcr.Unavailable(SnipFn.AiVideo, tesseract: true, recorder: "Install ffmpeg"));
    }
}
