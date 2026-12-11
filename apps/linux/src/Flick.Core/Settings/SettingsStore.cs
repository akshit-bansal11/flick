namespace Flick;

/// <summary>
/// The live config and the file Settings saves it to (<c>update_config</c> of the Windows app). An edit runs on a copy that is saved
/// first and only then swapped in, so a refused or failed change leaves nothing half applied. When the file existed but could not be
/// read (<see cref="ConfigLoad.SafeToSave"/> false) nothing is ever saved: the user's file is never replaced with defaults.
/// </summary>
/// <param name="box">The live config every feature reads.</param>
/// <param name="path">The <c>config.toml</c> path.</param>
/// <param name="safeToSave">Whether saving may write the file.</param>
internal sealed class SettingsStore(ConfigBox box, string path, bool safeToSave)
{
    /// <summary>Why a change was not saved when the file could not be read.</summary>
    public const string NotSaved =
        "Not saved: the settings file could not be read, so it was left as it is. Fix or remove it, then restart " + Brand.DisplayName + ".";

    /// <summary>The live config.</summary>
    public ConfigBox Box => box;

    /// <summary>Whether a change can be saved.</summary>
    public bool CanSave => safeToSave;

    /// <summary>The config at <paramref name="path"/> (see <see cref="ConfigFile.Load"/>); <paramref name="notice"/> is the sentence for the log, or null.</summary>
    public static SettingsStore Load(string path, out string? notice)
    {
        var loaded = ConfigFile.Load(path);
        notice = loaded.Notice;
        return new SettingsStore(new ConfigBox(loaded.Config), path, loaded.SafeToSave);
    }

    /// <summary>Throws the <see cref="NotSaved"/> error when nothing may be saved; call before a change that applies at once.</summary>
    public void Check()
    {
        if (!safeToSave)
        {
            throw FeatureException.Other(NotSaved);
        }
    }

    /// <summary>
    /// Runs <paramref name="edit"/> on a copy of the config, saves the copy and makes it the live config. When <paramref name="edit"/>
    /// throws or the file cannot be written, the live config is unchanged and the error reaches the caller.
    /// </summary>
    public void Edit(Action<AppConfig> edit)
    {
        Check();
        box.Swap(current =>
        {
            var next = Clone(current);
            edit(next);
            Write(next);
            return next;
        });
    }

    /// <summary>Saves the live config as it is (after the feature registry changed it).</summary>
    public void Save()
    {
        Check();
        box.Swap(current =>
        {
            Write(current);
            return current;
        });
    }

    private static AppConfig Clone(AppConfig config)
    {
        try
        {
            return AppConfig.Parse(config.ToToml());
        }
        catch (InvalidDataException)
        {
            throw FeatureException.Other("Not saved: the settings could not be copied.");
        }
    }

    private void Write(AppConfig config)
    {
        try
        {
            ConfigFile.Save(config, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw FeatureException.Other($"Not saved: the settings file could not be written ({e.GetType().Name}).");
        }
    }
}
