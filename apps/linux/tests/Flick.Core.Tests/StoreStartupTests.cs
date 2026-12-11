namespace Flick;

/// <summary>Opening the store at start-up in a temp folder: private files, a damaged file reset once, and no store (never a crash) when it cannot open.</summary>
public class StoreStartupTests
{
    [Fact]
    public void AFreshStoreOpensPrivateAndSaysNothing()
    {
        using var temp = new TempFolder();
        var folder = temp.File("flick");
        var path = Path.Combine(folder, "store.db");

        var opened = StoreStartup.Open(path);
        using var store = opened.Store;

        Assert.NotNull(store);
        Assert.Null(opened.Notice);
        Assert.Null(opened.LogLine);
        Assert.Equal(PrivateFile.FolderPermissions, File.GetUnixFileMode(folder));
        Assert.Equal(PrivateFile.FilePermissions, File.GetUnixFileMode(path));
    }

    [Fact]
    public void ADamagedFileIsSetAsideAndSaidOnce()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        File.WriteAllText(path, "this is not a database, only text that fills more than one header's worth of bytes.............................");

        var opened = StoreStartup.Open(path);
        using var store = opened.Store;

        Assert.NotNull(store);
        Assert.Equal(StoreStartup.ResetNotice, opened.Notice);
        Assert.Single(Directory.GetFiles(temp.Root, "store.db.corrupt-*"));
    }

    [Fact]
    public void AStoreThatCannotOpenLeavesTheAppWithoutOne()
    {
        using var temp = new TempFolder();
        var blocker = temp.File("data");
        File.WriteAllText(blocker, "a file where the folder should be");

        var opened = StoreStartup.Open(Path.Combine(blocker, "store.db"));

        Assert.Null(opened.Store);
        Assert.Equal(StoreStartup.OffNotice, opened.Notice);
        Assert.StartsWith("The store could not open: ", opened.LogLine, StringComparison.Ordinal);
    }
}
