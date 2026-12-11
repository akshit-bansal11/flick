using Microsoft.Data.Sqlite;

namespace Flick;

/// <summary>What opening the store at start-up gave: the store (null when it could not open) and a line to show the user once, if any.</summary>
/// <param name="Store">The open store, or null: the app then runs without usage history, the NL cache or saved rates.</param>
/// <param name="Notice">Said once in the bar: the store was reset or could not open. Null when all went well.</param>
/// <param name="LogLine">Why, for the log only (exception type and SQLite's message; never stored text). Null when all went well.</param>
internal sealed record StoreStartup(SqliteStore? Store, string? Notice, string? LogLine)
{
    /// <summary>Shown when the file was corrupt or unreadable and was set aside for a fresh one.</summary>
    public const string ResetNotice = "Usage history was reset: the data file was damaged and has been set aside.";

    /// <summary>Shown when the store could not open at all (a locked file, a read-only folder).</summary>
    public const string OffNotice = "Usage history is off: " + Brand.DisplayName + " could not open its data file. The log says why.";

    /// <summary>
    /// Opens the store at <paramref name="path"/> (created 0600 in a 0700 folder). Blocks on disk: call it off the UI thread. Never throws
    /// for a store that cannot open; the app starts without one instead, as the result says.
    /// </summary>
    public static StoreStartup Open(string path)
    {
        try
        {
            var (store, report) = SqliteStore.Open(path);
            return report.Reset ? new(store, ResetNotice, "The store was corrupt and was set aside") : new(store, null, null);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new(null, OffNotice, $"The store could not open: {e.GetType().Name}: {e.Message}");
        }
    }
}
