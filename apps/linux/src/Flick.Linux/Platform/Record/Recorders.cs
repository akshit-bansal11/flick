namespace Flick.Platform;

/// <summary>The recorder backend for a session: ffmpeg on X11, the ScreenCast portal and GStreamer on Wayland, none with no display.</summary>
internal static class Recorders
{
    private static readonly Lazy<IRecorder?> Running = new(() => For(Session.Current));

    private static readonly Lazy<string?> Absent = new(() => Session.Current switch
    {
        SessionKind.X11 => AppCatalog.OnPath("ffmpeg") ? null : FfmpegRecorder.Missing,
        SessionKind.Wayland => AppCatalog.OnPath("gst-launch-1.0") && AppCatalog.OnPath("gst-inspect-1.0") ? null : GstRecorder.Missing,
        _ => Session.HotkeyNoDisplay,
    });

    /// <summary>The running session's recorder, made once so its tool checks are cached; null with no display.</summary>
    public static IRecorder? Current => Running.Value;

    /// <summary>
    /// Why this session cannot record (its encoder tool is not on <c>PATH</c>, or there is no display), or null when it can try. Looked up
    /// once a run, like tesseract; the full check (encoders, sound sources) runs when a recording starts.
    /// </summary>
    public static string? Missing => Absent.Value;

    /// <summary>The recorder for a session of <paramref name="kind"/>, or null when nothing can be recorded (<see cref="Session.HotkeyNoDisplay"/>).</summary>
    public static IRecorder? For(SessionKind kind) => kind switch
    {
        SessionKind.X11 => new FfmpegRecorder(),
        SessionKind.Wayland => new GstRecorder(),
        _ => null,
    };
}
