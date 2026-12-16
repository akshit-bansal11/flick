namespace Flick.Platform;

/// <summary>
/// X11 recording through <c>ffmpeg</c> (<c>x11grab</c> video, <c>pulse</c> sound) into a fragmented MP4 that grows while it records. ffmpeg is a
/// run-time tool found on <c>PATH</c>, never bundled. Stop writes <c>q</c>, as ffmpeg reads keys from its standard input.
/// </summary>
internal sealed class FfmpegRecorder : IRecorder
{
    /// <summary>Why recording is not available without ffmpeg.</summary>
    public const string Missing = "Install ffmpeg to record the screen.";

    /// <summary>Why system sound cannot be recorded.</summary>
    public const string NoMonitor = "No sound output was found to record. Install pactl (pulseaudio-utils) or choose another sound.";

    private const string Tool = "ffmpeg";

    // The encoder list, read once: null when ffmpeg is not there or does not answer.
    private readonly Lazy<IReadOnlySet<string>?> encoders = new(
        () => Exec.Run(Tool, ["-hide_banner", "-encoders"]) is { ExitCode: 0 } result ? FfmpegArgs.ParseEncoders(result.Output) : null);

    /// <inheritdoc />
    public Availability Check(RecordConfig config)
    {
        if (encoders.Value is not { } names)
        {
            return Availability.No(Missing);
        }

        if (FfmpegArgs.VideoEncoder(config.Format, names) is null)
        {
            return Availability.No(config.Format == RecordFormat.Mp4Hevc
                ? "This ffmpeg has no HEVC encoder (libx265). Choose mp4."
                : "This ffmpeg has no H.264 encoder (libx264). Install your distribution's full ffmpeg package.");
        }

        if (config.Sound != RecordSound.None && !names.Contains("aac"))
        {
            return Availability.No("This ffmpeg has no AAC encoder, so it cannot record sound. Choose no sound.");
        }

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            return Availability.No(Session.HotkeyNoDisplay);
        }

        if (config.Sound.HasMic() && AudioSources.Mic() is null)
        {
            return Availability.No(RecordError.NoAudioDevice.Message);
        }

        return config.Sound.HasSystem() && AudioSources.SystemMonitor() is null
            ? Availability.No(NoMonitor)
            : Availability.Yes;
    }

    /// <inheritdoc />
    public IReadOnlyList<RecordFormat> Formats() => encoders.Value is { } names
        ? [.. Enum.GetValues<RecordFormat>().Where(f => FfmpegArgs.VideoEncoder(f, names) is not null)]
        : [];

    /// <inheritdoc />
    public Task<IRecording> Start(RecordConfig config, CancellationToken cancellationToken) => Task.Run<IRecording>(
        () =>
        {
            Ensure(Check(config));
            var mic = config.Sound.HasMic() ? AudioSources.Mic() : null;
            var monitor = config.Sound.HasSystem() ? AudioSources.SystemMonitor() : null;
            var arguments = FfmpegArgs.Build(config, Environment.GetEnvironmentVariable("DISPLAY")!, FfmpegArgs.VideoEncoder(config.Format, encoders.Value!)!, mic, monitor);
            Folder(config.Path);
            return RecordProcess.Start(Tool, arguments, config.Path, RecordStop.Quit).Guard();
        },
        cancellationToken);

    /// <summary>Throws the start error for an unavailable <paramref name="check"/>.</summary>
    internal static void Ensure(Availability check)
    {
        if (!check.IsAvailable)
        {
            var reason = check.Reason ?? Missing;
            throw new RecordStartException(reason == RecordError.NoAudioDevice.Message ? RecordError.NoAudioDevice : RecordError.NotAvailable(reason));
        }
    }

    /// <summary>Creates the folder of <paramref name="path"/>, so a first recording in a new capture folder does not fail.</summary>
    internal static void Folder(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? "/");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new RecordStartException(RecordError.Failed("the capture folder could not be created (" + e.GetType().Name + ")"));
        }
    }
}
