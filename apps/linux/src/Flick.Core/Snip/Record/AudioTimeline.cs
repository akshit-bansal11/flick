namespace Flick;

/// <summary>
/// Places audio chunks on the recording clock (<c>AudioTimeline</c> of mixer.rs): a gap is filled with silence and an overlap is dropped,
/// so the output is one contiguous stream from time 0. Gaps or overlaps up to 480 frames (10 ms) are clock jitter and ignored.
/// </summary>
internal sealed class AudioTimeline
{
    private const long Tolerance = Mixer.Rate / 100;

    // Frames emitted so far (one frame = one sample per channel).
    private long cursor;

    /// <summary>Time of the next sample <see cref="Push"/> returns, in 100-ns units.</summary>
    public long PositionHns => Mixer.FramesToHns(cursor);

    /// <summary>
    /// Takes a chunk captured at <paramref name="tsHns"/> (from the recording start) and returns the samples to append: leading silence for a
    /// gap, minus the part that overlaps what was already emitted. An empty chunk only pads up to <paramref name="tsHns"/>.
    /// </summary>
    public float[] Push(long tsHns, ReadOnlySpan<float> samples)
    {
        var frames = samples.Length / Mixer.Channels;
        var diff = Mixer.HnsToFrames(tsHns) - cursor;
        var silence = diff > Tolerance ? diff : 0;
        var skip = diff < -Tolerance ? (int)Math.Min(-diff, frames) : 0;
        var kept = samples[(skip * Mixer.Channels)..(frames * Mixer.Channels)];
        var output = new float[checked((int)(silence * Mixer.Channels) + kept.Length)];
        kept.CopyTo(output.AsSpan((int)(silence * Mixer.Channels)));
        cursor += output.Length / Mixer.Channels;
        return output;
    }
}
