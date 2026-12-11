using Flick.Platform;

namespace Flick;

public class AutostartTests
{
    [Fact]
    public void ExecIsBareForAPlainPath() => Assert.Equal("/usr/bin/flick", Autostart.ExecField("/usr/bin/flick"));

    [Fact]
    public void ExecIsQuotedForASpace() => Assert.Equal("\"/opt/my apps/flick\"", Autostart.ExecField("/opt/my apps/flick"));

    [Fact]
    public void APercentIsDoubled() => Assert.Equal("/opt/50%%/flick", Autostart.ExecField("/opt/50%/flick"));

    [Theory]
    [InlineData("/opt/a\"b/flick")]
    [InlineData("/opt/a$b/flick")]
    [InlineData("/opt/a`b/flick")]
    [InlineData("/opt/a\\b/flick")]
    public void AnAwkwardPathFallsBackToTheCommandName(string path) => Assert.Equal("flick", Autostart.ExecField(path));

    [Fact]
    public void TheEntryStartsTheFileItNames()
    {
        var entry = Autostart.Entry("/opt/my apps/flick");

        Assert.True(Autostart.Starts(entry, "/opt/my apps/flick"));
        Assert.False(Autostart.Starts(entry, "/opt/other/flick"));
        Assert.Contains("[Desktop Entry]", entry, StringComparison.Ordinal);
        Assert.Contains("Terminal=false", entry, StringComparison.Ordinal);
    }

    [Fact]
    public void SetWritesAndRemovesTheEntry()
    {
        using var folder = new TempFolder();
        var autostart = new Autostart(folder.File("autostart"), "/usr/bin/flick");

        Assert.False(autostart.Enabled);
        Assert.True(autostart.Set(true));
        Assert.True(autostart.Enabled);
        Assert.True(autostart.Set(false));
        Assert.False(autostart.Enabled);
    }

    [Fact]
    public void AnEntryForAnotherFileReadsAsOff()
    {
        using var folder = new TempFolder();
        new Autostart(folder.File("autostart"), "/old/place/flick").Set(true);

        Assert.False(new Autostart(folder.File("autostart"), "/new/place/flick").Enabled);
    }
}
