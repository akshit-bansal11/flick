namespace Flick;

/// <summary>What <see cref="ConfigFile.Load"/> found.</summary>
/// <param name="Config">The config to run with: the file's, or the defaults.</param>
/// <param name="Notice">A sentence for the user when the file could not be used, else null.</param>
/// <param name="SafeToSave">False when the file exists but could not be read (or moved aside), so saving would replace settings the user may still want.</param>
internal sealed record ConfigLoad(AppConfig Config, string? Notice, bool SafeToSave);

/// <summary>Reads and writes <c>config.toml</c>. Loading never throws and never loses the user's file; saving is atomic and private (0600).</summary>
internal static class ConfigFile
{
    /// <summary>The suffix a file that would not parse is renamed with.</summary>
    public const string BadSuffix = ".bad";

    /// <summary>
    /// The config at <paramref name="path"/>. A missing file gives the defaults. A file that is not valid TOML or has a known key of
    /// the wrong type is renamed to <c>config.toml.bad</c> (replacing an older one), the defaults are used and a notice says so. A file
    /// that cannot be read gives the defaults with a notice and <see cref="ConfigLoad.SafeToSave"/> false.
    /// </summary>
    public static ConfigLoad Load(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (FileNotFoundException)
        {
            return new ConfigLoad(new AppConfig(), null, true);
        }
        catch (DirectoryNotFoundException)
        {
            return new ConfigLoad(new AppConfig(), null, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new ConfigLoad(new AppConfig(), $"The settings file could not be read ({e.GetType().Name}). Defaults are in use and your file was left as it is.", false);
        }

        try
        {
            return new ConfigLoad(AppConfig.Parse(text), null, true);
        }
        catch (InvalidDataException e)
        {
            var notice = MoveAside(path, e.Message, out var moved);
            return new ConfigLoad(new AppConfig(), notice, moved);
        }
    }

    /// <summary>Writes <paramref name="config"/> to <paramref name="path"/> atomically, creating the folder 0700 and the file 0600.</summary>
    public static void Save(AppConfig config, string path) => PrivateFile.WriteAtomic(path, config.ToToml());

    private static string MoveAside(string path, string why, out bool moved)
    {
        var bad = path + BadSuffix;
        moved = true;
        try
        {
            File.Move(path, bad, overwrite: true);
            return $"The settings file could not be used ({why}). It was kept as {bad} and the defaults are in use.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            moved = false;
            return $"The settings file could not be used ({why}) and could not be moved aside. Defaults are in use.";
        }
    }
}
