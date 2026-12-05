using Flick.Native;

namespace Flick.Platform;

/// <summary>
/// The global hotkey on X11: a passive <c>XGrabKey</c> on the root window for the chord and each Num Lock and Caps Lock variant,
/// and one thread that sleeps on the connection's descriptor. It wakes once a second only to see whether it was told to stop, and
/// once per event; no polling of the keyboard. The callback runs on that thread.
/// </summary>
internal sealed class HotkeyService : IDisposable
{
    private const int StopCheckMs = 1000;

    // The bits of an event's modifier state that name the chord; the lock bits and the button bits are left out.
    private const uint ChordBits = KeySyms.ShiftMask | KeySyms.ControlMask | KeySyms.Mod1Mask | KeySyms.Mod4Mask;

    private readonly nint display;
    private readonly byte keycode;
    private readonly uint mask;
    private readonly Action pressed;
    private volatile bool stopped;

    private HotkeyService(nint display, byte keycode, uint mask, Action pressed)
    {
        this.display = display;
        this.keycode = keycode;
        this.mask = mask;
        this.pressed = pressed;
    }

    /// <summary>
    /// Grabs <paramref name="chord"/> and calls <paramref name="pressed"/> on each press. Null with <paramref name="error"/> set when
    /// there is no display or the key has no keycode on this keyboard. A chord another client already holds is not detected: the grab
    /// is silently refused (see <see cref="X11.GrabKey"/>), and <c>flick --toggle</c> remains.
    /// </summary>
    public static HotkeyService? Start(Chord chord, Action pressed, out string? error)
    {
        var display = X11.Open();
        if (display == 0)
        {
            error = Session.HotkeyNoDisplay;
            return null;
        }

        var keycode = X11.Keycode(display, KeySyms.Name(chord.Key));
        if (keycode == 0)
        {
            X11.Close(display);
            error = "This keyboard has no key named " + chord.Key + ".";
            return null;
        }

        var mask = KeySyms.Mask(chord.Modifiers);
        foreach (var variant in KeySyms.LockVariants(mask))
        {
            X11.GrabKey(display, keycode, variant);
        }

        var service = new HotkeyService(display, keycode, mask, pressed);
        new Thread(service.Run) { IsBackground = true, Name = "flick-hotkey" }.Start();
        error = null;
        return service;
    }

    /// <summary>Asks the thread to stop. It closes the connection itself, within a second, so this never blocks.</summary>
    public void Dispose() => stopped = true;

    private void Run()
    {
        try
        {
            var poll = new Libc.PollFd(X11.ConnectionNumber(display), Libc.PollIn, 0);
            var message = new byte[X11.EventSize];
            while (!stopped)
            {
                while (X11.Pending(display) > 0)
                {
                    X11.NextEvent(display, message);
                    if (IsChord(message) && !stopped)
                    {
                        pressed();
                    }
                }

                _ = Libc.Poll(ref poll, 1, StopCheckMs);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Write("Xlib went missing, so the global hotkey stopped.");
        }
        finally
        {
            X11.Close(display);
        }
    }

    private bool IsChord(byte[] message) =>
        BitConverter.ToInt32(message, 0) == X11.KeyPress
        && BitConverter.ToUInt32(message, X11.KeycodeOffset) == keycode
        && (BitConverter.ToUInt32(message, X11.StateOffset) & ChordBits) == mask;
}
