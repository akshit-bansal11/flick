namespace Flick.Platform;

/// <summary>Empty Trash through <c>gio trash --empty</c> (GLib's own tool, present wherever a desktop file manager is).</summary>
internal static class Trash
{
    /// <summary>Whether <c>gio</c> is on the PATH.</summary>
    public static bool Available => AppCatalog.OnPath("gio");

    /// <summary>Empties the user's trash. Null when it worked, else a sentence for the user.</summary>
    public static string? Empty() => Exec.Run("gio", ["trash", "--empty"], TimeSpan.FromSeconds(60)) switch
    {
        { ExitCode: 0 } => null,
        null => "Could not empty the Trash: gio did not run.",
        _ => "Could not empty the Trash.",
    };
}
