namespace Flick.Platform;

/// <summary>
/// Wayland recording: the ScreenCast portal shares a screen or window the user picks, and <c>gst-launch-1.0</c> reads its PipeWire remote
/// (handed over as an inherited fd) into a fragmented MP4 (<see cref="GstArgs"/>). GStreamer and its plugins are run-time tools found on
/// <c>PATH</c>, never bundled; each missing element is named. Stop sends SIGINT, which <c>-e</c> turns into end-of-stream.
/// </summary>
internal sealed class GstRecorder : IRecorder
{
    /// <summary>Why recording is not available without GStreamer.</summary>
    public const string Missing = "Install GStreamer (gst-launch-1.0 and gst-inspect-1.0) to record the screen on Wayland.";

    private const string Launch = "gst-launch-1.0";
    private const string Inspect = "gst-inspect-1.0";

    private readonly Dictionary<string, bool> elements = new(StringComparer.Ordinal);
    private readonly Lock gate = new();

    /// <inheritdoc />
    public Availability Check(RecordConfig config)
    {
        if (!AppCatalog.OnPath(Launch) || !AppCatalog.OnPath(Inspect))
        {
            return Availability.No(Missing);
        }

        List<string> needed = [.. GstArgs.VideoElements, config.Format == RecordFormat.Mp4Hevc ? GstArgs.H265 : GstArgs.H264];
        if (config.Sound != RecordSound.None)
        {
            needed.AddRange(GstArgs.SoundElements);
        }

        if (needed.FirstOrDefault(e => !Has(e)) is { } absent)
        {
            return Availability.No("Install the GStreamer element " + absent + " to record the screen on Wayland.");
        }

        if (config.Sound != RecordSound.None && Aac() is null)
        {
            return Availability.No("Install an AAC encoder for GStreamer (avenc_aac from gst-libav) to record sound, or choose no sound.");
        }

        if (config.Sound.HasMic() && AudioSources.Mic() is null)
        {
            return Availability.No(RecordError.NoAudioDevice.Message);
        }

        return config.Sound.HasSystem() && AudioSources.SystemMonitor() is null
            ? Availability.No(FfmpegRecorder.NoMonitor)
            : Availability.Yes;
    }

    /// <inheritdoc />
    public IReadOnlyList<RecordFormat> Formats() => !AppCatalog.OnPath(Inspect)
        ? []
        : [.. Enum.GetValues<RecordFormat>().Where(f => Has(f == RecordFormat.Mp4Hevc ? GstArgs.H265 : GstArgs.H264))];

    /// <inheritdoc />
    public async Task<IRecording> Start(RecordConfig config, CancellationToken cancellationToken)
    {
        FfmpegRecorder.Ensure(await Task.Run(() => Check(config), cancellationToken).ConfigureAwait(false));
        FfmpegRecorder.Folder(config.Path);
        var cast = await PortalScreenCast.Open(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Fd.Inherit(cast.Remote))
            {
                throw new RecordStartException(RecordError.Failed("the screen share could not be handed to GStreamer"));
            }

            var mic = config.Sound.HasMic() ? AudioSources.Mic() : null;
            var monitor = config.Sound.HasSystem() ? AudioSources.SystemMonitor() : null;
            var encoder = config.Format == RecordFormat.Mp4Hevc ? GstArgs.H265 : GstArgs.H264;
            var arguments = GstArgs.Build(config, Fd.Number(cast.Remote), cast.Stream, encoder, Aac(), mic, monitor);
            var recording = RecordProcess.Start(Launch, arguments, config.Path, RecordStop.Interrupt, cast);

            // The encoder has its own copy; this one would leak into every later child, as it is no longer close-on-exec.
            cast.Remote.Dispose();
            return recording;
        }
        catch (Exception e)
        {
            // Disposing twice is harmless: RecordProcess already disposed it when the tool would not start.
            cast.Dispose();
            if (e is RecordStartException)
            {
                throw;
            }

            throw new RecordStartException(RecordError.Failed(e.Message));
        }
    }

    private string? Aac() => GstArgs.AacEncoders.FirstOrDefault(Has);

    // gst-inspect-1.0 --exists answers with its exit code; each element is asked once.
    private bool Has(string element)
    {
        lock (gate)
        {
            if (!elements.TryGetValue(element, out var found))
            {
                found = Exec.Run(Inspect, ["--exists", element]) is { ExitCode: 0 };
                elements[element] = found;
            }

            return found;
        }
    }
}
