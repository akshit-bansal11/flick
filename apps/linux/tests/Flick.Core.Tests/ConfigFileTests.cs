using Flick.Toml;
using Tomlyn;
using Tomlyn.Model;

namespace Flick;

public class ConfigFileTests
{
    private static List<string> Flat(AppConfig config) => TomlFlat.List(TomlSerializer.Deserialize<TomlTable>(config.ToToml())!);

    [Fact]
    public void AMissingFileIsTheDefaultsWithNoNotice()
    {
        using var temp = new TempFolder();

        var load = ConfigFile.Load(temp.File("config.toml"));

        Assert.Null(load.Notice);
        Assert.True(load.SafeToSave);
        Assert.Equal(Flat(new AppConfig()), Flat(load.Config));
    }

    [Fact]
    public void SaveThenLoadIsTheIdentity()
    {
        using var temp = new TempFolder();
        var path = temp.File(Path.Combine("sub", "config.toml"));
        var config = new AppConfig();
        config.Appearance.Scheme = "dark";
        config.Home.Pins = ["app:a"];

        ConfigFile.Save(config, path);
        var load = ConfigFile.Load(path);

        Assert.Null(load.Notice);
        Assert.Equal(Flat(config), Flat(load.Config));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void ASecondSaveReplacesTheFile()
    {
        using var temp = new TempFolder();
        var path = temp.File("config.toml");
        var config = new AppConfig();
        ConfigFile.Save(config, path);

        config.Window.MaxResults = 9;
        ConfigFile.Save(config, path);

        Assert.Equal(9u, ConfigFile.Load(path).Config.Window.MaxResults);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void TheFileIsPrivateAndSoAreTheFoldersMadeForIt()
    {
        using var temp = new TempFolder();
        var folder = temp.File("flick");
        var path = Path.Combine(folder, "config.toml");

        ConfigFile.Save(new AppConfig(), path);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
    }

    [Fact]
    public void AStaleTemporaryFileDoesNotBlockASave()
    {
        using var temp = new TempFolder();
        var path = temp.File("config.toml");
        File.WriteAllText(path + ".tmp", "left over from a crash");

        ConfigFile.Save(new AppConfig(), path);

        Assert.False(File.Exists(path + ".tmp"));
        Assert.Null(ConfigFile.Load(path).Notice);
    }

    [Fact]
    public void ABadFileIsMovedAsideNotLost()
    {
        using var temp = new TempFolder();
        var path = temp.File("config.toml");
        File.WriteAllText(path, "schema_version = [");

        var load = ConfigFile.Load(path);

        Assert.NotNull(load.Notice);
        Assert.Contains("config.toml.bad", load.Notice, StringComparison.Ordinal);
        Assert.True(load.SafeToSave);
        Assert.False(File.Exists(path));
        Assert.Equal("schema_version = [", File.ReadAllText(path + ".bad"));
        Assert.Equal(Flat(new AppConfig()), Flat(load.Config));
    }

    [Fact]
    public void AWrongTypedKeyCountsAsABadFileAndTheNoticeNeverEchoesTheValue()
    {
        using var temp = new TempFolder();
        var path = temp.File("config.toml");
        File.WriteAllText(path, "[general]\nhotkey = 987654321\n");

        var load = ConfigFile.Load(path);

        Assert.NotNull(load.Notice);
        Assert.DoesNotContain("987654321", load.Notice, StringComparison.Ordinal);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void ANewBadFileReplacesTheOlderBackup()
    {
        using var temp = new TempFolder();
        var path = temp.File("config.toml");
        File.WriteAllText(path + ".bad", "older");
        File.WriteAllText(path, "x = [");

        ConfigFile.Load(path);

        Assert.Equal("x = [", File.ReadAllText(path + ".bad"));
    }

    [Fact]
    public void AFolderWhereTheFileShouldBeIsNotSafeToSaveOver()
    {
        using var temp = new TempFolder();
        var path = temp.File("config.toml");
        Directory.CreateDirectory(path);

        var load = ConfigFile.Load(path);

        Assert.NotNull(load.Notice);
        Assert.False(load.SafeToSave);
    }

    [Fact]
    public void AFailedSaveLeavesTheOldFileAndNoTemporaryOne()
    {
        using var temp = new TempFolder();
        var path = temp.File("config.toml");
        ConfigFile.Save(new AppConfig(), path);
        var before = File.ReadAllText(path);
        // A directory in the way of the rename makes the replace fail after the temporary file is written.
        var blocked = temp.File("blocked");
        Directory.CreateDirectory(blocked);

        Assert.ThrowsAny<Exception>(() => PrivateFile.WriteAtomic(blocked, "x"));

        Assert.Equal(before, File.ReadAllText(path));
        Assert.False(File.Exists(blocked + ".tmp"));
    }
}
