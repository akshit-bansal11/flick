namespace Flick.Platform;

/// <summary>
/// PulseAudio source names for a recording (PipeWire answers the same through pipewire-pulse). The microphone is the server's
/// <c>default</c> source; system sound is the monitor of the default sink, which <c>pactl info</c> names.
/// </summary>
internal static class AudioSources
{
    /// <summary>
    /// The <c>pulse</c> source of the default microphone, or null when the server reports none (no default source, or only a sink monitor,
    /// which PulseAudio falls back to with no microphone). Without <c>pactl</c> the encoder is left to try <c>default</c>.
    /// </summary>
    public static string? Mic()
    {
        if (!AppCatalog.OnPath("pactl"))
        {
            return FfmpegArgs.DefaultMic;
        }

        var source = DefaultName(Exec.Run("pactl", ["info"])?.Output, "Default Source:");
        return source is null || source.EndsWith(".monitor", StringComparison.Ordinal) ? null : FfmpegArgs.DefaultMic;
    }

    /// <summary>The monitor source of the default sink, or null without <c>pactl</c> or a default sink.</summary>
    public static string? SystemMonitor() => DefaultName(Exec.Run("pactl", ["info"])?.Output, "Default Sink:") is { } sink ? sink + ".monitor" : null;

    /// <summary>The value of the <paramref name="label"/> line of <c>pactl info</c> output (run with <c>LC_ALL=C</c>), or null.</summary>
    internal static string? DefaultName(string? info, string label)
    {
        foreach (var line in (info ?? string.Empty).Split('\n'))
        {
            if (line.StartsWith(label, StringComparison.Ordinal))
            {
                var name = line[label.Length..].Trim();
                return name.Length > 0 ? name : null;
            }
        }

        return null;
    }
}
