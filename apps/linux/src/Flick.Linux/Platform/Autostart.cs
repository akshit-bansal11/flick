namespace Flick.Platform;

/// <summary>
/// "Start at login": an entry in <c>$XDG_CONFIG_HOME/autostart</c> (the freedesktop Autostart spec), present or not. The launcher's
/// own entry is not copied: its Exec is a bare name, and this one names the file that is running.
/// </summary>
internal sealed class Autostart(string folder, string exec)
{
    // Characters the Exec quoting rules make awkward to escape.
    private static readonly char[] Awkward = ['"', '`', '$', '\\'];

    /// <summary>The entry's path.</summary>
    public string FilePath => Path.Combine(folder, Brand.AppName + ".desktop");

    /// <summary>
    /// Whether an entry that starts this file exists. One left by a copy that moved or was replaced starts something else, or nothing,
    /// so it reads as off, and turning the switch on writes this path.
    /// </summary>
    public bool Enabled
    {
        get
        {
            try
            {
                return File.Exists(FilePath) && Starts(File.ReadAllText(FilePath), exec);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>The entry for the running file.</summary>
    public static Autostart ForCurrentUser() =>
        new(Path.Combine(Xdg.ConfigHome, "autostart"), Environment.ProcessPath ?? Brand.AppName);

    /// <summary>The text of the entry that starts <paramref name="exec"/>.</summary>
    public static string Entry(string exec) =>
        "[Desktop Entry]\nType=Application\n"
        + $"Name={Brand.DisplayName}\nComment=Keyboard-first launcher\n"
        + $"Exec={ExecField(exec)}\nIcon={Brand.AppName}\nTerminal=false\nX-GNOME-Autostart-enabled=true\n";

    /// <summary>
    /// The Exec value: quoted when the path has a space, and a % doubled, since a lone % starts a field code. A path with a quote,
    /// backtick, dollar or backslash falls back to the installed command's name, which is on the PATH.
    /// </summary>
    public static string ExecField(string path)
    {
        if (path.IndexOfAny(Awkward) >= 0)
        {
            return Brand.AppName;
        }

        var escaped = path.Replace("%", "%%", StringComparison.Ordinal);
        return escaped.Contains(' ') ? $"\"{escaped}\"" : escaped;
    }

    /// <summary>Whether <paramref name="entry"/>'s Exec line is the one <see cref="Entry"/> writes for <paramref name="exec"/>.</summary>
    public static bool Starts(string entry, string exec)
    {
        var wanted = $"Exec={ExecField(exec)}";
        return entry.Split('\n').Any(line => line.TrimEnd('\r') == wanted);
    }

    /// <summary>Writes or removes the entry. False, logged, when it could not be changed.</summary>
    public bool Set(bool on)
    {
        try
        {
            if (!on)
            {
                File.Delete(FilePath);
                return true;
            }

            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, Entry(exec));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"The autostart entry {FilePath} could not be changed: {e.Message}");
            return false;
        }
    }
}
