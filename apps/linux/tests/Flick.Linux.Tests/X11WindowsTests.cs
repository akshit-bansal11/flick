using Flick.Native;
using Flick.Platform;

namespace Flick;

/// <summary>The EWMH reading of the window switcher, over a fake property table.</summary>
public class X11WindowsTests
{
    private const int OwnPid = 500;

    private static string ProgramName(int pid) => "prog" + pid.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void ListsTopmostFirstWithTitlesProgramsAndMinimised()
    {
        var fake = new FakeProperties();
        fake.OnRoot("_NET_CLIENT_LIST_STACKING", 10, 11, 12);
        fake.Window(10, "Bottom", pid: 1);
        fake.Window(11, "Middle", pid: 2, states: ["_NET_WM_STATE_HIDDEN"]);
        fake.Window(12, "Top", pid: 3);

        var list = X11Windows.Snapshot(fake, OwnPid, ProgramName);

        Assert.Equal([12UL, 11UL, 10UL], list.Select(w => w.Handle));
        Assert.Equal(["Top", "Middle", "Bottom"], list.Select(w => w.Title));
        Assert.Equal("prog3", list[0].Program);
        Assert.Equal([false, true, false], list.Select(w => w.Minimised));
    }

    [Fact]
    public void FallsBackToTheClientListAndToWmName()
    {
        var fake = new FakeProperties();
        fake.OnRoot("_NET_CLIENT_LIST", 20, 21);
        fake.Window(20, null, pid: 1);
        fake.SetText(20, "WM_NAME", "Legacy");
        fake.Window(21, "Newer", pid: 0);

        var list = X11Windows.Snapshot(fake, OwnPid, ProgramName);

        Assert.Equal(["Newer", "Legacy"], list.Select(w => w.Title));
        Assert.Equal(string.Empty, list[0].Program);
    }

    [Fact]
    public void SkipsUntitledOwnTaskbarlessDocksAndOtherDesktops()
    {
        var fake = new FakeProperties();
        fake.OnRoot("_NET_CLIENT_LIST_STACKING", 1, 2, 3, 4, 5, 6, 7, 8);
        fake.OnRoot("_NET_CURRENT_DESKTOP", 0);
        fake.Window(1, string.Empty, pid: 1);
        fake.Window(2, "Flick", pid: OwnPid);
        fake.Window(3, "Tray", pid: 3, states: ["_NET_WM_STATE_SKIP_TASKBAR"]);
        fake.Window(4, "Panel", pid: 4, types: ["_NET_WM_WINDOW_TYPE_DOCK"]);
        fake.Window(5, "Elsewhere", pid: 5, desktop: 1);
        fake.Window(6, "Sticky", pid: 6, desktop: 0xFFFFFFFF);
        fake.Window(7, "Dialog", pid: 7, types: ["_NET_WM_WINDOW_TYPE_DIALOG"]);
        fake.Window(8, "Here", pid: 8, desktop: 0, types: ["_NET_WM_WINDOW_TYPE_NORMAL"]);

        var list = X11Windows.Snapshot(fake, OwnPid, ProgramName);

        Assert.Equal(["Here", "Dialog", "Sticky"], list.Select(w => w.Title));
    }

    [Fact]
    public void SnipFramesAreFrontFirstWidenedByTheirExtentsAndSkipMinimised()
    {
        var fake = new FakeProperties();
        fake.OnRoot("_NET_CLIENT_LIST_STACKING", 10, 11, 12, 13);
        fake.Window(10, "Back", pid: 1);
        fake.Window(11, "Hidden", pid: 2, states: ["_NET_WM_STATE_HIDDEN"]);
        fake.Window(12, "Front", pid: 3);
        fake.Window(13, "Gone", pid: 4);
        fake.Set(12, "_NET_FRAME_EXTENTS", 2, 2, 30, 2);
        fake.Set(10, "_NET_FRAME_EXTENTS", 9999, 0, 0, 0);
        (int X, int Y, int W, int H)? Geometry(nuint window) => window == 13 ? null : (100, 200, 300, 400);

        var frames = X11Windows.Frames(fake, Geometry, OwnPid);

        SnipPixelRect[] expected = [new(98, 170, 304, 432), new(100, 200, 300, 400)];
        Assert.Equal(expected, frames);
    }

    [Fact]
    public void NoWindowManagerMeansNoWindows() => Assert.Empty(X11Windows.Snapshot(new FakeProperties(), OwnPid, ProgramName));

    [Fact]
    public void TheCloseMessageCarriesThePagerSourceSecond()
    {
        var message = X11.CloseMessage(window: 0x1234, messageType: 0x55);
        Assert.Equal(33, BitConverter.ToInt32(message, 0));
        Assert.Equal(0x1234UL, BitConverter.ToUInt64(message, 32));
        Assert.Equal(0x55UL, BitConverter.ToUInt64(message, 40));
        Assert.Equal(32, BitConverter.ToInt32(message, 48));
        Assert.Equal(0L, BitConverter.ToInt64(message, 56));
        Assert.Equal(2L, BitConverter.ToInt64(message, 64));
    }

    [Fact]
    public void TheSwitcherIsNotAvailableOnWayland()
    {
        Assert.True(Session.Windows(SessionKind.X11).IsAvailable);
        var wayland = Session.Windows(SessionKind.Wayland);
        Assert.False(wayland.IsAvailable);
        Assert.Equal(WindowsFeature.WaylandReason, wayland.Reason);
        Assert.False(Session.Windows(SessionKind.Unknown).IsAvailable);
    }

    internal sealed class FakeProperties : IWindowProperties
    {
        private readonly Dictionary<string, nuint> atoms = new(StringComparer.Ordinal);
        private readonly Dictionary<(nuint, string), nuint[]> values = new();
        private readonly Dictionary<(nuint, string), string> texts = new();

        nuint IWindowProperties.Root => 1000;

        public nuint Atom(string name)
        {
            if (!atoms.TryGetValue(name, out var atom))
            {
                atom = (nuint)(atoms.Count + 1);
                atoms[name] = atom;
            }

            return atom;
        }

        public nuint[] Values(nuint window, string name) => values.TryGetValue((window, name), out var found) ? found : [];

        public string? Text(nuint window, string name) => texts.TryGetValue((window, name), out var found) ? found : null;

        public void OnRoot(string name, params nuint[] items) => values[(1000, name)] = items;

        public void Set(nuint window, string name, params nuint[] items) => values[(window, name)] = items;

        public void SetText(nuint window, string name, string text) => texts[(window, name)] = text;

        public void Window(nuint window, string? title, int pid, string[]? states = null, string[]? types = null, nuint? desktop = null)
        {
            if (title is not null)
            {
                texts[(window, "_NET_WM_NAME")] = title;
            }

            if (pid > 0)
            {
                values[(window, "_NET_WM_PID")] = [(nuint)pid];
            }

            if (states is not null)
            {
                values[(window, "_NET_WM_STATE")] = [.. states.Select(Atom)];
            }

            if (types is not null)
            {
                values[(window, "_NET_WM_WINDOW_TYPE")] = [.. types.Select(Atom)];
            }

            if (desktop is { } on)
            {
                values[(window, "_NET_WM_DESKTOP")] = [on];
            }
        }
    }
}
