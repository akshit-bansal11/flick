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

    /// <summary>Whether the app can grab a global hotkey in a session of <paramref name="kind"/>.</summary>
    public static Availability Hotkey(SessionKind kind) => kind switch
    {
        SessionKind.X11 => Availability.Yes,
        SessionKind.Wayland => Availability.No(HotkeyOnWayland),
        _ => Availability.No(HotkeyNoDisplay),
    };
}
