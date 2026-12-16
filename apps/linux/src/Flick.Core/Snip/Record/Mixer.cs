namespace Flick;

/// <summary>
/// Software audio constants and mixing (<c>crates/snip/src/record/mixer.rs</c>). Samples are interleaved stereo <c>float</c> at 48 kHz;
/// timestamps are in 100-ns units. On Linux the encoder mixes (ffmpeg <c>amix</c>, GStreamer <c>audiomixer</c>); these ports keep
/// the rules pinned by <c>vectors/record.txt</c>.
/// </summary>
internal static class Mixer
{
    /// <summary>Sample rate of every audio stream in a recording.</summary>
    public const int Rate = 48_000;

    /// <summary>Channels of every audio stream (interleaved).</summary>
    public const int Channels = 2;

    /// <summary>100-ns units per second.</summary>
    public const long Hns = 10_000_000;

    /// <summary>Sums two sample buffers and clamps to [-1, 1]; the shorter one counts as silence past its end.</summary>
    public static float[] Mix(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var output = new float[Math.Max(a.Length, b.Length)];
        for (var i = 0; i < output.Length; i++)
        {
            var sum = (i < a.Length ? a[i] : 0f) + (i < b.Length ? b[i] : 0f);
            output[i] = Math.Clamp(sum, -1f, 1f);
        }

        return output;
    }

    /// <summary>Frames to 100-ns units, rounding toward zero.</summary>
    public static long FramesToHns(long frames) => (long)((Int128)frames * Hns / Rate);

    /// <summary>100-ns units to frames, rounding toward zero.</summary>
    public static long HnsToFrames(long hns) => (long)((Int128)hns * Rate / Hns);
}
