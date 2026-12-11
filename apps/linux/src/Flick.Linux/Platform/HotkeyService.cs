using Flick.Native;

namespace Flick.Platform;

/// <summary>
/// The global hotkey on X11: a passive <c>XGrabKey</c> on the root window for the chord and each Num Lock and Caps Lock variant,
/// and one thread that sleeps on the connection's descriptor and on a wake descriptor <see cref="Dispose"/> signals. It wakes once per
/// event; no polling of the keyboard. The callback runs on that thread.
/// </summary>
internal sealed class HotkeyService : IDisposable
{
    /// <summary>The error when another client already holds the chord.</summary>
    public const string Taken = "That shortcut is already used by another app. Pick another shortcut.";

    // How long Dispose waits for the thread to release its grabs; the wake makes it milliseconds unless the callback is busy.
    private const int JoinMs = 2000;

    // The bits of an event's modifier state that name the chord; the lock bits and the button bits are left out.
    private const uint ChordBits = KeySyms.ShiftMask | KeySyms.ControlMask | KeySyms.Mod1Mask | KeySyms.Mod4Mask;

    private readonly nint display;
    private readonly byte keycode;
    private readonly uint mask;
    private readonly List<uint> grabbed;
    private readonly Action pressed;
    private readonly int wake;
    private readonly Thread thread;
    private volatile bool stopped;

    private HotkeyService(nint display, byte keycode, uint mask, List<uint> grabbed, int wake, Action pressed)
    {
        this.display = display;
        this.keycode = keycode;
        this.mask = mask;
        this.grabbed = grabbed;
        this.wake = wake;
        this.pressed = pressed;
        thread = new Thread(Run) { IsBackground = true, Name = "flick-hotkey" };
    }

    /// <summary>
    /// Grabs <paramref name="chord"/> and calls <paramref name="pressed"/> on each press. Null with <paramref name="error"/> set when
    /// there is no display, the key has no keycode on this keyboard, or another client holds the chord (<see cref="Taken"/>).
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

        // The plain chord must be ours; a lock variant another client holds only costs that variant.
        var mask = KeySyms.Mask(chord.Modifiers);
        List<uint> grabbed = [];
        var taken = false;
        foreach (var variant in KeySyms.LockVariants(mask))
        {
            if (X11.GrabKey(display, keycode, variant))
            {
                grabbed.Add(variant);
            }
            else
            {
                taken |= variant == mask;
            }
        }

        var wake = taken ? -1 : Libc.EventFd();
        if (taken || wake < 0)
        {
            Release(display, keycode, grabbed);
            error = taken ? Taken : "The hotkey thread could not be set up.";
            return null;
        }

        var service = new HotkeyService(display, keycode, mask, grabbed, wake, pressed);
        service.thread.Start();
        error = null;
        return service;
    }

    /// <summary>
    /// Stops the thread and waits until it has released its grabs and closed its connection, so the same chord can be grabbed again at
    /// once. Bounded: a thread still busy in the callback after the wait is left to finish on its own.
    /// </summary>
    public void Dispose()
    {
        if (stopped)
        {
            return;
        }

        stopped = true;
        Libc.Signal(wake);
        if (thread.Join(JoinMs))
        {
            _ = Libc.Close(wake);
        }
        else
        {
            Log.Write("The hotkey thread did not stop in time; its grab ends when it does.");
        }
    }

    // Ungrabs, waits until the server has handled it (a close alone is handled later, so a new grab could still be refused), closes.
    private static void Release(nint display, byte keycode, List<uint> grabbed)
    {
        foreach (var variant in grabbed)
        {
            X11.UngrabKey(display, keycode, variant);
        }

        X11.Sync(display);
        X11.Close(display);
    }

    private void Run()
    {
        try
        {
            Span<Libc.PollFd> polls = [new(X11.ConnectionNumber(display), Libc.PollIn, 0), new(wake, Libc.PollIn, 0)];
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

                _ = Libc.Poll(ref polls[0], (nuint)polls.Length, -1);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Write("Xlib went missing, so the global hotkey stopped.");
        }
        finally
        {
            Release(display, keycode, grabbed);
        }
    }

    private bool IsChord(byte[] message) =>
        BitConverter.ToInt32(message, 0) == X11.KeyPress
        && BitConverter.ToUInt32(message, X11.KeycodeOffset) == keycode
        && (BitConverter.ToUInt32(message, X11.StateOffset) & ChordBits) == mask;
}
