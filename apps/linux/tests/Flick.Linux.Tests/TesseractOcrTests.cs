using System.Text;
using Flick.Platform;

namespace Flick;

/// <summary>The tool runner Copy text uses, over ordinary programs: stdin in, stdout out, a missing file, a timeout and a failure.</summary>
public class TesseractOcrTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task PipesStdinToStdout()
    {
        var run = await TesseractOcr.Run("cat", [], Encoding.UTF8.GetBytes("hello"), Limit, TestContext.Current.CancellationToken);
        Assert.Equal(new ToolRun("hello", null), run);
    }

    [Fact]
    public async Task AMissingProgramSaysSo()
    {
        var run = await TesseractOcr.Run("/nonexistent/tesseract", [], [], Limit, TestContext.Current.CancellationToken);
        Assert.Equal("missing", run.Error);
    }

    [Fact]
    public async Task ANonZeroExitFails()
    {
        var run = await TesseractOcr.Run("false", [], [], Limit, TestContext.Current.CancellationToken);
        Assert.Equal("failed", run.Error);
    }

    [Fact]
    public async Task ASlowProgramTimesOut()
    {
        var run = await TesseractOcr.Run("sleep", ["5"], [], TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
        Assert.Equal("timeout", run.Error);
    }

    [Fact]
    public void FindLooksOnlyInThePath()
    {
        Assert.Null(TesseractOcr.Find(null));
        Assert.Null(TesseractOcr.Find("/nonexistent"));
    }
}
