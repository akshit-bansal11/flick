using System.Globalization;

namespace Flick;

/// <summary>
/// The <c>ffmpeg</c> argument list for an X11 recording (ffmpeg-devices: <c>x11grab</c>, <c>pulse</c>; ffmpeg-formats: mp4 <c>-movflags</c>).
/// A list for <c>ProcessStartInfo.ArgumentList</c>, never a shell string. The file is a fragmented MP4 (<c>frag_keyframe+empty_moov</c>,
/// a keyframe every 30 frames, so about a fragment a second): a killed encoder leaves every whole fragment playable.
/// </summary>
internal static class FfmpegArgs
{
    /// <summary>Frames per second of every recording.</summary>
    public const int Fps = 30;

    /// <summary>The H.264 encoder every <c>mp4</c> recording uses.</summary>
    public const string H264 = "libx264";

    /// <summary>The <c>pulse</c> source name of the default microphone.</summary>
    public const string DefaultMic = "default";

    // HEVC encoders that take system-memory yuv420p frames, best first. ponytail: hevc_vaapi needs a device and hwupload filter; add it when asked for.
    private static readonly string[] HevcEncoders = ["libx265", "hevc_nvenc", "hevc_qsv"];

    /// <summary>
    /// The arguments that record <paramref name="config"/> from X11 display <paramref name="display"/> (the <c>DISPLAY</c> value) with
    /// <paramref name="videoEncoder"/>. <paramref name="mic"/> and <paramref name="monitor"/> are <c>pulse</c> source names, needed when the
    /// sound asks for them.
    /// </summary>
    public static IReadOnlyList<string> Build(RecordConfig config, string display, string videoEncoder, string? mic, string? monitor)
    {
        if (!Path.IsPathRooted(config.Path))
        {
            throw new ArgumentException("The recording path must be absolute.", nameof(config));
        }

        List<string> args = ["-hide_banner", "-nostats", "-loglevel", "error", "-f", "x11grab", "-framerate", Num(Fps), "-draw_mouse", "1"];
        var m = config.Monitor;
        switch (config.Area)
        {
            case RecordArea.Window w:
                args.AddRange(["-window_id", w.Id.ToString(CultureInfo.InvariantCulture), "-video_size", Size(w.W, w.H), "-i", display]);
                break;
            case RecordArea.Rect r:
                var p = r.Pixels;
                args.AddRange(["-video_size", Size(p.W, p.H), "-i", Grab(display, m.X + p.X, m.Y + p.Y)]);
                break;
            default:
                args.AddRange(["-video_size", Size(m.W, m.H), "-i", Grab(display, m.X, m.Y)]);
                break;
        }

        List<string> sources = [];
        if (config.Sound.HasMic())
        {
            sources.Add(mic ?? throw new ArgumentException("A microphone source is needed.", nameof(mic)));
        }

        if (config.Sound.HasSystem())
        {
            sources.Add(monitor ?? throw new ArgumentException("A monitor source is needed.", nameof(monitor)));
        }

        foreach (var source in sources)
        {
            args.AddRange(["-f", "pulse", "-thread_queue_size", "1024", "-sample_rate", Num(Mixer.Rate), "-channels", Num(Mixer.Channels), "-i", source]);
        }

        switch (sources.Count)
        {
            case 0:
                args.AddRange(["-map", "0:v"]);
                break;
            case 1:
                args.AddRange(["-map", "0:v", "-map", "1:a"]);
                break;
            default:
                args.AddRange(["-filter_complex", "[1:a][2:a]amix=inputs=2:duration=longest[a]", "-map", "0:v", "-map", "[a]"]);
                break;
        }

        args.AddRange(["-c:v", videoEncoder]);
        if (videoEncoder is H264 or "libx265")
        {
            args.AddRange(["-preset", "veryfast"]);
        }

        args.AddRange(["-pix_fmt", "yuv420p", "-g", Num(Fps)]);
        if (sources.Count > 0)
        {
            args.AddRange(["-c:a", "aac", "-b:a", "160k"]);
        }

        args.AddRange(["-movflags", "+frag_keyframe+empty_moov+default_base_moof", "-f", "mp4", "-y", config.Path]);
        return args;
    }

    /// <summary>Encoder names from the output of <c>ffmpeg -encoders</c>: the second column of each line after the <c>------</c> rule.</summary>
    public static IReadOnlySet<string> ParseEncoders(string text)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        var listing = false;
        foreach (var line in text.Split('\n'))
        {
            var cells = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (!listing)
            {
                listing = cells.Length == 1 && cells[0].StartsWith("---", StringComparison.Ordinal);
                continue;
            }

            if (cells.Length >= 2)
            {
                names.Add(cells[1]);
            }
        }

        return names;
    }

    /// <summary>The video encoder for <paramref name="format"/> among <paramref name="encoders"/>, or null when this ffmpeg has none.</summary>
    public static string? VideoEncoder(RecordFormat format, IReadOnlySet<string> encoders) => format == RecordFormat.Mp4Hevc
        ? HevcEncoders.FirstOrDefault(encoders.Contains)
        : encoders.Contains(H264) ? H264 : null;

    /// <summary>Rounds down to an even number: 4:2:0 video needs even sides.</summary>
    public static int Even(int value) => Math.Max(value, 0) & ~1;

    private static string Size(int w, int h) => string.Create(CultureInfo.InvariantCulture, $"{Even(w)}x{Even(h)}");

    private static string Grab(string display, int x, int y) => string.Create(CultureInfo.InvariantCulture, $"{display}+{x},{y}");

    private static string Num(int value) => value.ToString(CultureInfo.InvariantCulture);
}
