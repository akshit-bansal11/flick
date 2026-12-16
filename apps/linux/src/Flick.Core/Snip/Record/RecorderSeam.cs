namespace Flick;

/// <summary>
/// A screen recorder backend: ffmpeg on X11, GStreamer through the ScreenCast portal on Wayland. Both run an external encoder found on
/// <c>PATH</c> that writes a fragmented MP4 while it records, so a crash keeps every whole fragment.
/// </summary>
internal interface IRecorder
{
    /// <summary>Whether <paramref name="config"/> can be recorded here; the reason names the tool to install. Blocking: runs the tools once, then caches.</summary>
    Availability Check(RecordConfig config);

    /// <summary>The formats this machine's encoder can write: <see cref="RecordFormat.Mp4"/>, and HEVC only with an HEVC encoder. Blocking, cached.</summary>
    IReadOnlyList<RecordFormat> Formats();

    /// <summary>
    /// Starts recording <paramref name="config"/> (on Wayland after the user picks a source in the share dialog). Throws
    /// <see cref="RecordStartException"/> when it cannot start.
    /// </summary>
    Task<IRecording> Start(RecordConfig config, CancellationToken cancellationToken);
}

/// <summary>A running recording.</summary>
internal interface IRecording
{
    /// <summary>The file being written.</summary>
    string Path { get; }

    /// <summary>Completes when the encoder has exited, by <see cref="Stop"/> or on its own: null for a clean stop, else why it ended.</summary>
    Task<RecordError?> Finished { get; }

    /// <summary>Asks the encoder to finalize the last fragment and waits for it; the same result as <see cref="Finished"/>.</summary>
    Task<RecordError?> Stop();
}

/// <summary>Why a recording did not start or ended early: a stable code and a sentence for the user. The file keeps what was recorded.</summary>
/// <param name="Code">Stable code, such as <c>disk_full</c>.</param>
/// <param name="Message">The notification text.</param>
internal sealed record RecordError(string Code, string Message)
{
    /// <summary>A sound source was asked for and none was found.</summary>
    public static RecordError NoAudioDevice { get; } = new("no_audio_device", "No microphone found.");

    /// <summary>The disk filled up.</summary>
    public static RecordError DiskFull { get; } = new("disk_full", "The disk is full, so the recording stopped. The file keeps what was recorded.");

    /// <summary>The encoder ended by itself without an error: the window closed, or the screen share was stopped.</summary>
    public static RecordError SourceGone { get; } = new("source_gone", "The recording stopped because the window or screen went away. The file keeps what was recorded.");

    /// <summary>The user declined the screen share dialog.</summary>
    public static RecordError Permission { get; } = new("permission", "Screen sharing was not allowed, so nothing was recorded.");

    /// <summary>A tool is missing or cannot record this; <paramref name="reason"/> says what to install.</summary>
    public static RecordError NotAvailable(string reason) => new("not_available", reason);

    /// <summary>Any other failure, with the encoder's own last error line.</summary>
    public static RecordError Failed(string why) => new("failed", "The recording stopped: " + why);

    /// <summary>
    /// The result of an encoder that exited with <paramref name="exitCode"/> after printing <paramref name="lastError"/> (its last stderr line, or
    /// null). A full disk always reports; otherwise a requested stop is clean whatever the exit code (ffmpeg answers SIGINT with 255).
    /// </summary>
    public static RecordError? FromExit(int exitCode, string? lastError, bool stopRequested)
    {
        if (lastError?.Contains("No space left", StringComparison.OrdinalIgnoreCase) == true)
        {
            return DiskFull;
        }

        if (stopRequested)
        {
            return null;
        }

        return exitCode == 0 ? SourceGone : Failed(lastError ?? "the encoder exited with code " + exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}

/// <summary>A recording could not start; <see cref="Error"/> says why.</summary>
/// <param name="error">The reason.</param>
internal sealed class RecordStartException(RecordError error) : Exception(error.Message)
{
    /// <summary>The reason.</summary>
    public RecordError Error { get; } = error;
}
