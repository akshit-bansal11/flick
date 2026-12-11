using System.Globalization;

namespace Flick.Platform;

/// <summary>An append-only log at <c>$XDG_STATE_HOME/flick/app.log</c>. Never throws: a log that cannot be written is dropped.</summary>
internal static class Log
{
    private static readonly Lock Gate = new();

    /// <summary>The log file's path.</summary>
    public static string FilePath => Path.Combine(Xdg.StateFolder, "app.log");

    /// <summary>Appends one timestamped line, redacted (key patterns and every stored secret, ADR-011 rule 7). <paramref name="message"/> must still not carry user text or secrets.</summary>
    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Xdg.EnsureFolder(Xdg.StateFolder);
                File.AppendAllText(FilePath, string.Create(CultureInfo.InvariantCulture, $"{DateTimeOffset.UtcNow:O} {Redactor.Global.Redact(message)}\n"));
                File.SetUnixFileMode(FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nowhere to report a failing log.
        }
    }
}
