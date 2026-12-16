namespace Flick;

/// <summary>The part of the screen to record (<c>Area</c> of <c>crates/snip/src/record/types.rs</c>).</summary>
internal abstract record RecordArea
{
    private RecordArea()
    {
    }

    /// <summary>A rectangle in physical pixels, from the monitor's top-left. On Wayland: a crop of the monitor picked in the share dialog.</summary>
    /// <param name="Pixels">The rectangle.</param>
    public sealed record Rect(SnipPixelRect Pixels) : RecordArea;

    /// <summary>A top-level X11 window and its size in pixels. On Wayland the window is picked in the share dialog instead.</summary>
    /// <param name="Id">The X11 window id.</param>
    /// <param name="W">Width.</param>
    /// <param name="H">Height.</param>
    public sealed record Window(ulong Id, int W, int H) : RecordArea;

    /// <summary>The whole monitor.</summary>
    public sealed record Screen() : RecordArea;
}

/// <summary>Which sound goes into the recording (<c>record_sound</c>).</summary>
internal enum RecordSound
{
    /// <summary>No audio track.</summary>
    None,

    /// <summary>The default microphone.</summary>
    Mic,

    /// <summary>What the default speakers play (the monitor of the default sink).</summary>
    System,

    /// <summary>Microphone and system sound mixed.</summary>
    Both,
}

/// <summary>Container and codecs (<c>record_format</c>). Linux offers no <c>wmv</c>.</summary>
internal enum RecordFormat
{
    /// <summary>Fragmented MP4, H.264 and AAC.</summary>
    Mp4,

    /// <summary>Fragmented MP4, H.265 and AAC; only where an HEVC encoder is installed.</summary>
    Mp4Hevc,
}

/// <summary>Config names of <see cref="RecordSound"/> and <see cref="RecordFormat"/>, as on Windows.</summary>
internal static class RecordNames
{
    /// <summary>The sound for a config value (<c>none mic system both</c>), or null.</summary>
    public static RecordSound? ParseSound(string value) => value switch
    {
        "none" => RecordSound.None,
        "mic" => RecordSound.Mic,
        "system" => RecordSound.System,
        "both" => RecordSound.Both,
        _ => null,
    };

    /// <summary>The config value of <paramref name="sound"/>.</summary>
    public static string Id(this RecordSound sound) => sound switch
    {
        RecordSound.Mic => "mic",
        RecordSound.System => "system",
        RecordSound.Both => "both",
        _ => "none",
    };

    /// <summary>Whether the microphone is captured.</summary>
    public static bool HasMic(this RecordSound sound) => sound is RecordSound.Mic or RecordSound.Both;

    /// <summary>Whether system sound is captured.</summary>
    public static bool HasSystem(this RecordSound sound) => sound is RecordSound.System or RecordSound.Both;

    /// <summary>The format for a config value (<c>mp4 mp4-hevc</c>), or null (<c>wmv</c> included: Linux cannot write it).</summary>
    public static RecordFormat? ParseFormat(string value) => value switch
    {
        "mp4" => RecordFormat.Mp4,
        "mp4-hevc" => RecordFormat.Mp4Hevc,
        _ => null,
    };

    /// <summary>The config value of <paramref name="format"/>.</summary>
    public static string Id(this RecordFormat format) => format == RecordFormat.Mp4Hevc ? "mp4-hevc" : "mp4";
}

/// <summary>Everything a recording needs to start (<c>RecordConfig</c> of types.rs).</summary>
/// <param name="Monitor">The monitor to record, in physical pixels of the virtual desktop (X11). Wayland ignores it: the dialog picks.</param>
/// <param name="Area">What to record.</param>
/// <param name="Sound">Which sound to record.</param>
/// <param name="Format">Container and codecs.</param>
/// <param name="Path">The output file, absolute; written while recording.</param>
internal sealed record RecordConfig(SnipPixelRect Monitor, RecordArea Area, RecordSound Sound, RecordFormat Format, string Path);
