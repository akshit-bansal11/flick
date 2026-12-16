namespace Flick;

/// <summary>The kind of desktop session the app runs in.</summary>
internal enum SessionKind
{
    /// <summary>Neither an X11 nor a Wayland display was found (an ssh session, a service).</summary>
    Unknown,

    /// <summary>An X11 session: global hotkeys, window lists and screen capture work.</summary>
    X11,

    /// <summary>A Wayland session. Avalonia 12.2.1 runs as an XWayland client there, and the compositor blocks what X11 allows.</summary>
    Wayland,
}

/// <summary>The detected session, and what depends on it.</summary>
internal static class Session
{
    /// <summary>Why the global hotkey is not available on Wayland, and what to do instead.</summary>
    public const string HotkeyOnWayland =
        "Global hotkeys are not available on Wayland. Bind the command \"flick --toggle\" to a key in your desktop's keyboard settings.";

    /// <summary>Why the global hotkey is not available with no display.</summary>
    public const string HotkeyNoDisplay = "No X11 or Wayland display was found.";

    /// <summary>The session kind from <paramref name="env"/> (a reader of environment variables): <c>XDG_SESSION_TYPE</c> first, then the display variables.</summary>
    public static SessionKind Detect(Func<string, string?> env)
    {
        var type = env("XDG_SESSION_TYPE");
        if (string.Equals(type, "wayland", StringComparison.OrdinalIgnoreCase))
        {
            return SessionKind.Wayland;
        }

        if (string.Equals(type, "x11", StringComparison.OrdinalIgnoreCase))
        {
            return SessionKind.X11;
        }

        if (!string.IsNullOrEmpty(env("WAYLAND_DISPLAY")))
        {
            return SessionKind.Wayland;
        }

        return string.IsNullOrEmpty(env("DISPLAY")) ? SessionKind.Unknown : SessionKind.X11;
    }

    /// <summary>The kind of the running session.</summary>
    public static SessionKind Current { get; } = Detect(Environment.GetEnvironmentVariable);

    /// <summary>Whether Explain this can read the selected text (the X11 PRIMARY selection) in a session of <paramref name="kind"/>.</summary>
    public static Availability Explain(SessionKind kind) => kind switch
    {
        SessionKind.X11 => Availability.Yes,
        SessionKind.Wayland => Availability.No(ExplainFeature.WaylandReason),
        _ => Availability.No(HotkeyNoDisplay),
    };

    /// <summary>Whether the window switcher can list and raise windows (X11 EWMH) in a session of <paramref name="kind"/>.</summary>
    public static Availability Windows(SessionKind kind) => kind switch
    {
        SessionKind.X11 => Availability.Yes,
        SessionKind.Wayland => Availability.No(WindowsFeature.WaylandReason),
        _ => Availability.No(HotkeyNoDisplay),
    };

    /// <summary>Whether clipboard history can watch the clipboard (X11 XFixes) in a session of <paramref name="kind"/>.</summary>
    public static Availability Clipboard(SessionKind kind) => kind switch
    {
        SessionKind.X11 => Availability.Yes,
        SessionKind.Wayland => Availability.No(ClipboardFeature.WaylandReason),
        _ => Availability.No(HotkeyNoDisplay),
    };

    /// <summary>Whether Snip can capture the screen: X11 reads it directly, Wayland asks the screenshot portal; with no display nothing can.</summary>
    public static Availability Snip(SessionKind kind) => kind == SessionKind.Unknown ? Availability.No(HotkeyNoDisplay) : Availability.Yes;

    /// <summary>Why Snip's window area is not offered on Wayland.</summary>
    public const string WindowAreaOnWayland = "Wayland does not share the window list, so the window area is not available. Rectangle and screen work.";

    /// <summary>Why this session cannot run Snip function <paramref name="fn"/> (tesseract or the recorder missing), or null when it can.</summary>
    public static string? SnipUnavailable(SnipFn fn) => TextOcr.Unavailable(fn, Platform.TesseractOcr.Installed, Platform.Recorders.Missing);

    /// <summary>Whether Snip's window area works in a session of <paramref name="kind"/>: X11 lists windows, Wayland does not.</summary>
    public static Availability SnipWindowArea(SessionKind kind) => kind == SessionKind.Wayland ? Availability.No(WindowAreaOnWayland) : Availability.Yes;

    /// <summary>What a Snip hotkey row says on Wayland: the command to bind in the desktop's keyboard settings instead.</summary>
    public static string SnipOnWayland(SnipFn fn) =>
        "Global hotkeys are not available on Wayland. Bind the command \"" + Brand.AppName + " --snip " + fn.Id() + "\" to a key in your desktop's keyboard settings.";

    /// <summary>Whether the app can grab a global hotkey in a session of <paramref name="kind"/>.</summary>
    public static Availability Hotkey(SessionKind kind) => kind switch
    {
        SessionKind.X11 => Availability.Yes,
        SessionKind.Wayland => Availability.No(HotkeyOnWayland),
        _ => Availability.No(HotkeyNoDisplay),
    };
}
