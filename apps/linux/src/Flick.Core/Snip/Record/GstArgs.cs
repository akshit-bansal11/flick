using System.Globalization;

namespace Flick;

/// <summary>A ScreenCast portal stream: its PipeWire node, its size in compositor pixels when the portal says, and whether it is a monitor.</summary>
/// <param name="Node">The PipeWire node id.</param>
/// <param name="Size">Width and height, if given.</param>
/// <param name="IsMonitor">True for a monitor (source type 1), false for a window.</param>
internal sealed record CastStream(uint Node, (int W, int H)? Size, bool IsMonitor);

/// <summary>
/// The <c>gst-launch-1.0</c> argument list for a Wayland recording: <c>pipewiresrc</c> on the portal's PipeWire fd into a fragmented MP4
/// (<c>mp4mux fragment-duration=1000</c>, a fragment a second). <c>-e</c> turns SIGINT into end-of-stream, so the last fragment is written.
/// Each element and property is its own argument; gst-launch escapes spaces in each, so paths with spaces stay whole. Never a shell string.
/// </summary>
internal static class GstArgs
{
    /// <summary>The H.264 element.</summary>
    public const string H264 = "x264enc";

    /// <summary>The H.265 element.</summary>
    public const string H265 = "x265enc";

    /// <summary>AAC encoder elements, best first: gst-libav, then fdk-aac, then VisualOn.</summary>
    public static IReadOnlyList<string> AacEncoders { get; } = ["avenc_aac", "fdkaacenc", "voaacenc"];

    /// <summary>Elements every recording needs (the video encoder aside).</summary>
    public static IReadOnlyList<string> VideoElements { get; } = ["pipewiresrc", "videoconvert", "videocrop", "mp4mux", "filesink"];

    /// <summary>Elements a recording with sound needs (an AAC encoder aside).</summary>
    public static IReadOnlyList<string> SoundElements { get; } = ["pulsesrc", "audioconvert", "audioresample", "audiomixer"];

    /// <summary>
    /// The arguments that record <paramref name="stream"/> from PipeWire remote <paramref name="fd"/> per <paramref name="config"/>. A rectangle is a
    /// crop of a monitor stream; <paramref name="aac"/>, <paramref name="mic"/> and <paramref name="monitor"/> are needed when the sound asks.
    /// </summary>
    public static IReadOnlyList<string> Build(RecordConfig config, int fd, CastStream stream, string videoEncoder, string? aac, string? mic, string? monitor)
    {
        if (!Path.IsPathRooted(config.Path))
        {
            throw new ArgumentException("The recording path must be absolute.", nameof(config));
        }

        // keepalive-time resends the last frame of a still screen, so fragments keep coming.
        List<string> args = ["-e", "-q", "pipewiresrc", "fd=" + Num(fd), "path=" + Num(stream.Node), "keepalive-time=1000", "!", "queue", "!"];
        if (Crop(config, stream) is { } crop)
        {
            args.AddRange(["videocrop", "left=" + Num(crop.Left), "top=" + Num(crop.Top), "right=" + Num(crop.Right), "bottom=" + Num(crop.Bottom), "!"]);
        }

        args.AddRange(["videoconvert", "!", "video/x-raw,format=I420", "!", videoEncoder, "speed-preset=veryfast", "tune=zerolatency", "key-int-max=30", "!"]);
        args.AddRange([videoEncoder == H265 ? "h265parse" : "h264parse", "!", "queue", "!", "mux."]);
        args.AddRange(["mp4mux", "name=mux", "fragment-duration=1000", "!", "filesink", "location=" + config.Path]);

        List<string> sources = [];
        if (config.Sound.HasMic())
        {
            sources.Add(mic ?? throw new ArgumentException("A microphone source is needed.", nameof(mic)));
        }

        if (config.Sound.HasSystem())
        {
            sources.Add(monitor ?? throw new ArgumentException("A monitor source is needed.", nameof(monitor)));
        }

        if (sources.Count == 0)
        {
            return args;
        }

        var encoder = aac ?? throw new ArgumentException("An AAC encoder is needed.", nameof(aac));
        var into = sources.Count == 1 ? "aenc." : "amix.";
        if (sources.Count > 1)
        {
            args.AddRange(["audiomixer", "name=amix", "!", "aenc."]);
        }

        args.AddRange(["audioconvert", "name=aenc", "!", encoder, "!", "queue", "!", "mux."]);
        foreach (var source in sources)
        {
            args.AddRange(["pulsesrc", "device=" + source, "!", "queue", "!", "audioconvert", "!", "audioresample", "!", "audio/x-raw,rate=48000,channels=2", "!", into]);
        }

        return args;
    }

    /// <summary>
    /// The crop of a rectangle area from a monitor stream of known size, with even sides; null for any other area or stream, or a stream of
    /// unknown size. A stream of odd size loses its last column or row instead, as 4:2:0 video needs even sides.
    /// ponytail: the portal's size is in compositor pixels; on a scaled monitor the frames are larger and the crop lands short. Scale it when an owner device shows it.
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom)? Crop(RecordConfig config, CastStream stream)
    {
        if (stream.Size is not { } size)
        {
            return null;
        }

        if (config.Area is RecordArea.Rect { Pixels: var p } && stream.IsMonitor)
        {
            var left = Math.Clamp(p.X, 0, size.W);
            var top = Math.Clamp(p.Y, 0, size.H);
            var w = FfmpegArgs.Even(Math.Min(p.W, size.W - left));
            var h = FfmpegArgs.Even(Math.Min(p.H, size.H - top));
            return (left, top, size.W - left - w, size.H - top - h);
        }

        return size.W % 2 == 0 && size.H % 2 == 0 ? null : (0, 0, size.W % 2, size.H % 2);
    }

    private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);
}
