namespace Flick.Platform;

/// <summary>The user's own folders (Desktop, Documents, Downloads, Pictures, Videos, Music) as <c>$XDG_CONFIG_HOME/user-dirs.dirs</c> names them.</summary>
internal static class UserDirs
{
    /// <summary>The Pictures folder: <c>XDG_PICTURES_DIR</c>, else <c>~/Pictures</c>.</summary>
    public static string Pictures() =>
        Read().TryGetValue("PICTURES", out var dir) ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");

    /// <summary>The Snip capture folder <paramref name="options"/> name: its <c>folder</c>, else <c>Pictures/&lt;App&gt;</c>.</summary>
    public static string CaptureFolder(SnipOptions options) => SnipFiles.Resolve(options.Folder, Pictures());

    /// <summary>The folders in <c>user-dirs.dirs</c>, by key (<c>DOWNLOAD</c>); empty when the file is missing or unreadable, and the folders then default to their names under the home folder.</summary>
    public static IReadOnlyDictionary<string, string> Read()
    {
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return FindRoots.ParseUserDirs(File.ReadAllText(Path.Combine(Xdg.ConfigHome, "user-dirs.dirs")), home);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Dictionary<string, string>();
        }
    }
}
