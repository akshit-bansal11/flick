namespace Flick.Platform;

/// <summary>The model index's cache file, <c>$XDG_CACHE_HOME/flick/models.json</c>: replaced atomically, readable by the owner only. It holds model ids and prices, never a key.</summary>
internal static class ModelCache
{
    /// <summary>Where the file lives.</summary>
    public static string Location => System.IO.Path.Combine(Xdg.CacheFolder, "models.json");

    /// <summary>The file's text; null when it is missing or cannot be read (the index is then empty and fetched again).</summary>
    public static string? Read()
    {
        try
        {
            return File.Exists(Location) ? File.ReadAllText(Location) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("The model cache could not be read: " + e.GetType().Name);
            return null;
        }
    }

    /// <summary>Writes the file.</summary>
    public static void Write(string text) => PrivateFile.WriteAtomic(Location, text);
}
