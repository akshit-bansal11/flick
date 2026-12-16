namespace Flick.Platform;

/// <summary>The recorder backend for a session: ffmpeg on X11, the ScreenCast portal and GStreamer on Wayland, none with no display.</summary>
internal static class Recorders
{
    /// <summary>The recorder for a session of <paramref name="kind"/>, or null when nothing can be recorded (<see cref="Session.HotkeyNoDisplay"/>).</summary>
    public static IRecorder? For(SessionKind kind) => kind switch
    {
        SessionKind.X11 => new FfmpegRecorder(),
        SessionKind.Wayland => new GstRecorder(),
        _ => null,
    };
}
