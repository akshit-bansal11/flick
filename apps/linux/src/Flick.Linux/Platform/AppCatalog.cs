using System.Diagnostics;

namespace Flick.Platform;

/// <summary>
/// The installed apps, read from the <c>applications</c> folders of the XDG data directories (the user's first, so its entry hides a system
/// one, and a <c>Hidden</c> user entry hides the app). The result is cached in <c>$XDG_CACHE_HOME/flick/apps.json</c> and read again only
/// when a folder's modification time, the language or the desktop changed.
/// </summary>
internal sealed class AppCatalog : IAppCatalog
{
    private readonly IReadOnlyList<string> folders;
    private readonly string cacheFile;
    private readonly string lang;
    private readonly IReadOnlyList<string> desktops;

    /// <summary>A catalog over <paramref name="folders"/>, caching in <paramref name="cacheFile"/>; <paramref name="lang"/> and <paramref name="desktops"/> as in <see cref="DesktopEntry.Parse"/>.</summary>
    public AppCatalog(IReadOnlyList<string> folders, string cacheFile, string? lang, IReadOnlyList<string> desktops)
    {
        this.folders = folders;
        this.cacheFile = cacheFile;
        this.lang = lang ?? string.Empty;
        this.desktops = desktops;
    }

    /// <summary>The catalog of this session: the XDG data directories, the system language and <c>$XDG_CURRENT_DESKTOP</c>.</summary>
    public static AppCatalog ForSession()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new List<string> { Xdg.Resolve(Environment.GetEnvironmentVariable("XDG_DATA_HOME"), home, ".local/share") };
        var system = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
        foreach (var dir in (string.IsNullOrEmpty(system) ? "/usr/local/share:/usr/share" : system).Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Path.IsPathRooted(dir))
            {
                dirs.Add(dir);
            }
        }

        var lang = Environment.GetEnvironmentVariable("LC_ALL") is { Length: > 0 } all ? all
            : Environment.GetEnvironmentVariable("LC_MESSAGES") is { Length: > 0 } messages ? messages
            : Environment.GetEnvironmentVariable("LANG");
        var desktops = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? string.Empty).Split(':', StringSplitOptions.RemoveEmptyEntries);
        return new AppCatalog([.. dirs.Select(d => Path.Combine(d, "applications")).Distinct(StringComparer.Ordinal)], Path.Combine(Xdg.CacheFolder, "apps.json"), lang, desktops);
    }

    /// <summary>The data directories the application folders sit in, the user's first; icons are looked up under the same ones.</summary>
    public IReadOnlyList<string> DataDirs => [.. folders.Select(folder => Path.GetDirectoryName(folder) ?? folder)];

    /// <inheritdoc />
    public string Stamp()
    {
        var parts = folders.Select(folder =>
        {
            try
            {
                return Directory.Exists(folder) ? $"{folder}={Directory.GetLastWriteTimeUtc(folder).Ticks}" : $"{folder}=-";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return $"{folder}=-";
            }
        });
        return string.Join(';', parts) + $"|{lang}|{string.Join(':', desktops)}";
    }

    /// <inheritdoc />
    public IReadOnlyList<DesktopApp> Load(string stamp)
    {
        try
        {
            if (File.Exists(cacheFile) && AppCache.Read(File.ReadAllText(cacheFile), stamp) is { } cached)
            {
                return cached;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"The app cache could not be read: {e.Message}");
        }

        var apps = Scan();
        try
        {
            Xdg.EnsureFolder(Path.GetDirectoryName(cacheFile) ?? Xdg.CacheFolder);
            PrivateFile.WriteAtomic(cacheFile, AppCache.Write(stamp, apps));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"The app cache could not be written: {e.Message}");
        }

        return apps;
    }

    /// <summary>True when <paramref name="program"/> is an executable file: a path that is one, or a name found on <c>PATH</c>.</summary>
    public static bool OnPath(string program)
    {
        if (program.Contains('/', StringComparison.Ordinal))
        {
            return IsExecutable(program);
        }

        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Any(dir => Path.IsPathRooted(dir) && IsExecutable(Path.Combine(dir, program)));
    }

    private static bool IsExecutable(string path)
    {
        try
        {
            return File.Exists(path) && (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private List<DesktopApp> Scan()
    {
        var locales = DesktopEntry.Locales(lang);
        HashSet<string> seen = new(StringComparer.Ordinal);
        List<DesktopApp> apps = [];
        foreach (var folder in folders)
        {
            foreach (var file in Files(folder).Order(StringComparer.Ordinal))
            {
                // The desktop file id: the path below the folder, with '-' for each '/'.
                var id = Path.GetRelativePath(folder, file).Replace('/', '-');
                if (!seen.Add(id))
                {
                    continue;
                }

                try
                {
                    var app = DesktopEntry.Parse(File.ReadLines(file), id, file, locales, desktops);
                    if (app is not null && (app.TryExec is null || OnPath(app.TryExec)))
                    {
                        apps.Add(app);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Debug.WriteLine($"{file}: {e.Message}");
                }
            }
        }

        return apps;
    }

    private static List<string> Files(string folder)
    {
        try
        {
            return [.. Directory.EnumerateFiles(folder, "*.desktop", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
