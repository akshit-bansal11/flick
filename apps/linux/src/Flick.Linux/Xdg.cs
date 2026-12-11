namespace Flick;

/// <summary>
/// Where the app keeps its files, by the XDG Base Directory spec: config <c>$XDG_CONFIG_HOME/flick</c>, data <c>$XDG_DATA_HOME/flick</c>,
/// state (the log) <c>$XDG_STATE_HOME/flick</c>, cache <c>$XDG_CACHE_HOME/flick</c>, and the single-instance socket in <c>$XDG_RUNTIME_DIR</c>.
/// Files are created 0600 and folders 0700.
/// </summary>
internal static class Xdg
{
    /// <summary>The permissions of every folder the app creates: its owner only.</summary>
    public const UnixFileMode PrivateFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>$XDG_CONFIG_HOME itself: the folder other programs' files (autostart entries) live in.</summary>
    public static string ConfigHome => Resolve(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"), Home, ".config");

    /// <summary>The config folder, <c>$XDG_CONFIG_HOME/flick</c>.</summary>
    public static string ConfigFolder => Path.Combine(ConfigHome, Brand.AppName);

    /// <summary>$XDG_DATA_HOME itself: the folder of other programs' shared files (the recent-files list).</summary>
    public static string DataHome => Resolve(Environment.GetEnvironmentVariable("XDG_DATA_HOME"), Home, ".local/share");

    /// <summary>The data folder, <c>$XDG_DATA_HOME/flick</c>.</summary>
    public static string DataFolder => Path.Combine(DataHome, Brand.AppName);

    /// <summary>The desktop's recent-files list, <c>$XDG_DATA_HOME/recently-used.xbel</c>, which GTK and KDE apps write.</summary>
    public static string RecentFiles => Path.Combine(DataHome, "recently-used.xbel");

    /// <summary>The state folder (the log), <c>$XDG_STATE_HOME/flick</c>.</summary>
    public static string StateFolder => Path.Combine(Resolve(Environment.GetEnvironmentVariable("XDG_STATE_HOME"), Home, ".local/state"), Brand.AppName);

    /// <summary>The cache folder, <c>$XDG_CACHE_HOME/flick</c>.</summary>
    public static string CacheFolder => Path.Combine(Resolve(Environment.GetEnvironmentVariable("XDG_CACHE_HOME"), Home, ".cache"), Brand.AppName);

    /// <summary>
    /// The single-instance socket's folder: <c>$XDG_RUNTIME_DIR</c> when it is set and absolute, else the cache folder (both are
    /// private to the user).
    /// </summary>
    public static string RuntimeFolder => RuntimeFrom(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), CacheFolder);

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// The variable's value when it is set and absolute, else <paramref name="fallback"/> under <paramref name="home"/>. The spec
    /// says a relative path in one of these variables is invalid and is to be ignored.
    /// </summary>
    public static string Resolve(string? value, string home, string fallback) =>
        !string.IsNullOrEmpty(value) && Path.IsPathRooted(value) ? value : Path.Combine(home, fallback);

    /// <summary>The runtime folder given <c>$XDG_RUNTIME_DIR</c>'s value: it, when absolute, else <paramref name="fallback"/>.</summary>
    public static string RuntimeFrom(string? value, string fallback) =>
        !string.IsNullOrEmpty(value) && Path.IsPathRooted(value) ? value : fallback;

    /// <summary>Creates <paramref name="folder"/> (and its parents) readable by the owner only. Harmless when it exists.</summary>
    public static void EnsureFolder(string folder) => Directory.CreateDirectory(folder, PrivateFolder);
}
