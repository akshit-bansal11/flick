namespace Flick.Platform;

/// <summary>
/// The modes whose one-time prefix hint was shown, kept in <c>$XDG_DATA_HOME/flick/prefix-hints</c> as mode ids, comma-separated. Losing
/// the file only shows a hint again.
/// </summary>
internal static class PrefixHints
{
    /// <summary>Where the file lives.</summary>
    public static string Location => Path.Combine(Xdg.DataFolder, "prefix-hints");

    /// <summary>The modes shown before; empty when the file is missing or cannot be read.</summary>
    public static IReadOnlyList<Mode> Load()
    {
        Volatile.Write(ref latest, modes);
        lock (Gate)
        {
            Write(Volatile.Read(ref latest));
        }
    }

    private static void Write(IReadOnlyList<Mode> modes)
    {
        try
        {
            return File.Exists(Location) ? Parse(File.ReadAllText(Location)) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The modes named in <paramref name="text"/>; unknown names are ignored.</summary>
    public static IReadOnlyList<Mode> Parse(string text) =>
        [.. text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(id => Enum.TryParse<Mode>(id, true, out var mode) ? (Mode?)mode : null).OfType<Mode>().Distinct()];

    private static readonly Lock Gate = new();
    private static IReadOnlyList<Mode> latest = [];

    /// <summary>Remembers the modes shown. Saves run one at a time and each writes the newest list, so the latest call is the one that stays. A write that fails is dropped: the hint then shows again.</summary>
    public static void Save(IReadOnlyList<Mode> modes)
    {
        Volatile.Write(ref latest, modes);
        lock (Gate)
        {
            Write(Volatile.Read(ref latest));
        }
    }

    private static void Write(IReadOnlyList<Mode> modes)
    {
        try
        {
            PrivateFile.WriteAtomic(Location, string.Join(',', modes.Select(PrefixRules.IdOf)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("The prefix hints could not be saved: " + e.GetType().Name);
        }
    }
}
