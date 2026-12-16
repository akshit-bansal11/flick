namespace Flick;

/// <summary>What a Record press does (<c>Press</c> of <c>apps/desktop/src-tauri/src/recording.rs</c>).</summary>
internal enum RecordPress
{
    /// <summary>Open the overlay to choose the area (or start the screen at once).</summary>
    Choose,

    /// <summary>Stop the recording.</summary>
    Stop,

    /// <summary>Nothing: the overlay is still choosing.</summary>
    Ignore,
}

/// <summary>Why a recording stopped (<c>Stop</c> of recording.rs).</summary>
internal enum StopCause
{
    /// <summary>The user stopped it: the hotkey, Esc or the tray.</summary>
    User,

    /// <summary>Snip or the recording's function was switched off, or the app is quitting.</summary>
    Off,

    /// <summary>It ended by itself: a write error, a closed window, a stopped screen share.</summary>
    Ended,
}

/// <summary>A finished recording, as the notification and the Recording to AI card show it.</summary>
/// <param name="Name">File name.</param>
/// <param name="Path">Full path.</param>
/// <param name="Bytes">Size in bytes.</param>
/// <param name="DurationMs">Length in milliseconds.</param>
internal sealed record RecordedFile(string Name, string Path, long Bytes, long DurationMs);

/// <summary>
/// The pure rules of a recording in the shell (recording.rs): idle, choosing (the overlay is open), recording, idle again. One recording at
/// a time; the same hotkey, Esc or the tray stops it; Snip or the function switched off, quitting or a recorder error stops and keeps the
/// file. Only a Recording to AI the user stopped is ever sent.
/// </summary>
internal static class RecordFlow
{
    /// <summary>A second recording asked for while one runs.</summary>
    public static RecordError Running { get; } = new("recording", "A recording is already running.");

    /// <summary>What a Record press does while <paramref name="recording"/>, or while the overlay is <paramref name="choosing"/> an area to record.</summary>
    public static RecordPress Press(bool recording, bool choosing) => recording ? RecordPress.Stop : choosing ? RecordPress.Ignore : RecordPress.Choose;

    /// <summary>
    /// Whether a stopped recording goes to the video model: only a Recording to AI (<paramref name="ai"/>) that the user stopped. A recording
    /// stopped by an off switch, by quitting or by an error is saved and never sent.
    /// </summary>
    public static bool Uploads(StopCause cause, bool ai) => ai && cause == StopCause.User;

    /// <summary>The file format: the Record setting (mp4 when Linux cannot write the stored one), always mp4 for Recording to AI.</summary>
    public static RecordFormat Format(SnipOptions options, bool ai) => ai ? RecordFormat.Mp4 : RecordNames.ParseFormat(options.RecordFormat) ?? RecordFormat.Mp4;

    /// <summary>The tray tooltip while recording: the hotkey (when one is bound and grabbed), Esc (where it is held) and the tray menu.</summary>
    public static string Tip(string hotkey, bool esc)
    {
        List<string> keys = [];
        if (hotkey.Trim() is { Length: > 0 } key)
        {
            keys.Add(key);
        }

        if (esc)
        {
            keys.Add("Esc");
        }

        return "Recording. " + (keys.Count == 0 ? string.Empty : string.Join(", ", keys) + " or ") + "Stop recording in this menu stops it.";
    }

    /// <summary>The notification for a saved recording; <paramref name="cause"/> is why it ended early, if it did.</summary>
    public static string Saved(string name, string folder, string? cause) =>
        (cause is null ? string.Empty : cause + " ") + "Saved " + name + " in " + folder;

    /// <summary><c>rec-YYYYMMDD-HHMMSS</c> for <paramref name="at"/>, local time.</summary>
    public static string Stem(DateTime at) => "rec-" + SnipFiles.Stamp(at);
}
