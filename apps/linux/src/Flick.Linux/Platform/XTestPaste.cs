using System.Runtime.InteropServices;
using Flick.Native;

namespace Flick.Platform;

/// <summary>
/// Paste on X11 (PLAN-linux, Snippets): once the bar is hidden, wait up to 300 ms for another window to become active, else ask the
/// window manager to activate the one recorded when the bar showed, then press Ctrl+V and Left as often as the caret must move back,
/// through the XTEST extension (libXtst). The text is already on the clipboard; nothing here sees it. Wayland never comes here: the
/// compositor blocks synthetic keys, so the bar copies and says "Copied, press Ctrl+V".
/// </summary>
internal static partial class XTestPaste
{
    private const string Xtst = "libXtst.so.6";

    // How long the focus may take to leave the hidden bar, as PASTE_FOCUS_WAIT on Windows, and how often it is looked at.
    private static readonly TimeSpan FocusWait = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan FocusPoll = TimeSpan.FromMilliseconds(15);

    /// <summary>One synthetic key event: which key, and press (true) or release.</summary>
    internal readonly record struct KeyEvent(byte Keycode, bool Press);

    /// <summary>The events of a paste: Ctrl down, V down, V up, Ctrl up, then a Left press and release <paramref name="caretBack"/> times.</summary>
    internal static List<KeyEvent> Sequence(byte ctrl, byte v, byte left, int caretBack)
    {
        List<KeyEvent> events = [new(ctrl, true), new(v, true), new(v, false), new(ctrl, false)];
        for (var i = 0; i < caretBack; i++)
        {
            events.Add(new(left, true));
            events.Add(new(left, false));
        }

        return events;
    }

    /// <summary>
    /// Pastes into the window behind the hidden bar (<paramref name="bar"/> is the bar's own window, <paramref name="previous"/> the one
    /// active before it showed). Null when the keys were sent, else why not, for the log.
    /// </summary>
    public static async Task<string?> Into(nuint bar, nuint previous, int caretBack, CancellationToken cancellationToken)
    {
        var display = X11.Open();
        if (display == 0)
        {
            return "no X display";
        }

        try
        {
            if (XTestQueryExtension(display, out _, out _, out _, out _) == 0)
            {
                return "the XTEST extension is missing";
            }

            if (!await WaitFor(display, active => active != 0 && active != bar, cancellationToken).ConfigureAwait(false) && previous != 0)
            {
                _ = X11.Activate(display, previous);
                _ = await WaitFor(display, active => active == previous, cancellationToken).ConfigureAwait(false);
            }

            var (ctrl, v, left) = (X11.Keycode(display, "Control_L"), X11.Keycode(display, "v"), X11.Keycode(display, "Left"));
            if (ctrl == 0 || v == 0 || left == 0)
            {
                return "a key of the paste is not on this keyboard layout";
            }

            foreach (var key in Sequence(ctrl, v, left, caretBack))
            {
                _ = XTestFakeKeyEvent(display, key.Keycode, key.Press ? 1 : 0, 0);
            }

            return null;
        }
        finally
        {
            // XCloseDisplay sends what is queued first, the key events included.
            X11.Close(display);
        }
    }

    private static async Task<bool> WaitFor(nint display, Func<nuint, bool> done, CancellationToken cancellationToken)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            if (done(X11.ActiveWindow(display)))
            {
                return true;
            }

            if (System.Diagnostics.Stopwatch.GetElapsedTime(start) >= FocusWait)
            {
                return false;
            }

            await Task.Delay(FocusPoll, cancellationToken).ConfigureAwait(false);
        }
    }

    [LibraryImport(Xtst)]
    private static partial int XTestQueryExtension(nint display, out int eventBase, out int errorBase, out int major, out int minor);

    [LibraryImport(Xtst)]
    private static partial int XTestFakeKeyEvent(nint display, uint keycode, int isPress, nuint delay);
}
