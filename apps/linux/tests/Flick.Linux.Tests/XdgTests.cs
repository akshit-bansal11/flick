namespace Flick;

public class XdgTests
{
    [Fact]
    public void AnAbsoluteVariableIsUsed() => Assert.Equal("/data", Xdg.Resolve("/data", "/home/a", ".local/share"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/path")]
    public void AnUnsetOrRelativeVariableFallsBackUnderHome(string? value) =>
        Assert.Equal(Path.Combine("/home/a", ".config"), Xdg.Resolve(value, "/home/a", ".config"));

    [Fact]
    public void TheRuntimeFolderIsTheVariableOrTheFallback()
    {
        Assert.Equal("/run/user/1000", Xdg.RuntimeFrom("/run/user/1000", "/cache"));
        Assert.Equal("/cache", Xdg.RuntimeFrom(null, "/cache"));
        Assert.Equal("/cache", Xdg.RuntimeFrom("run", "/cache"));
    }

    [Fact]
    public void FoldersAreCreatedPrivate()
    {
        using var folder = new TempFolder();
        var made = folder.File("a/b");

        Xdg.EnsureFolder(made);

        Assert.Equal(Xdg.PrivateFolder, File.GetUnixFileMode(made));
    }
}
