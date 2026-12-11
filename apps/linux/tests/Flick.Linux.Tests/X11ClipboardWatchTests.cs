using Flick.Platform;

namespace Flick;

/// <summary>The X11 side of clipboard history that runs without a display: the concealed-content check and the owner's program name.</summary>
public class X11ClipboardWatchTests
{
    [Fact]
    public void AConcealedTargetOnOfferExcludesTheContent()
    {
        nuint[] offered = [10, 11, 12];
        Assert.True(X11ClipboardWatch.Conceals(offered, [99, 11]));
        Assert.False(X11ClipboardWatch.Conceals(offered, [99, 98]));

        // An atom nobody interned comes back 0 and never matches.
        Assert.False(X11ClipboardWatch.Conceals([0, 10], [0]));
    }

    [Fact]
    public void ACopyDuringTheReadIsDropped()
    {
        (long Events, nuint Owner, nuint Time) stamp = (1, 5, 100);
        Assert.Equal("text", X11ClipboardWatch.Unchanged(() => stamp, () => "text"));

        // The same owner copying again sends a new XFixes event, even with the same time.
        Assert.Null(X11ClipboardWatch.Unchanged(
            () => stamp,
            () =>
            {
                stamp = (2, 5, 100);
                return "password";
            }));

        // A new owner.
        stamp = (1, 5, 100);
        Assert.Null(X11ClipboardWatch.Unchanged(
            () => stamp,
            () =>
            {
                stamp = (2, 6, 101);
                return "password";
            }));

        // No event yet (or the watcher stopped), or the selection has no owner: nothing is trusted.
        Assert.Null(X11ClipboardWatch.Unchanged<string>(() => default, () => "text"));
        Assert.Null(X11ClipboardWatch.Unchanged<string>(() => (1, 0, 100), () => "text"));
    }

    [Fact]
    public void AnOwnerThatDoesNotAnswerTimestampIsStillRecorded()
    {
        // xclip, kitty and Alacritty do not answer TIMESTAMP; the stamp comes from the XFixes event, so their copies are kept.
        var asked = 0;
        Assert.Equal("text", X11ClipboardWatch.Unchanged(
            () =>
            {
                asked++;
                return (1L, (nuint)5, (nuint)100);
            },
            () => "text"));
        Assert.Equal(2, asked);
    }

    [Fact]
    public void FlicksOwnClipboardWindowIsKnownByItsClientId()
    {
        // Xorg's usual mask: the low 21 bits number one client's resources, the bits above name the client.
        const uint mask = 0x1FFFFF;
        Assert.True(X11ClipboardWatch.SameClient(0x3A00007, 0x3A00001, mask));
        Assert.False(X11ClipboardWatch.SameClient(0x3C00007, 0x3A00001, mask));

        // An unknown bar window or mask matches nothing.
        Assert.False(X11ClipboardWatch.SameClient(0x3A00007, 0, mask));
        Assert.False(X11ClipboardWatch.SameClient(0x3A00007, 0x3A00001, 0));
    }

    [Fact]
    public void TheKdePasswordManagerHintIsConcealed() =>
        Assert.Contains("x-kde-passwordManagerHint", X11ClipboardWatch.ConcealedTargets);

    [Fact]
    public void TheAppIsTheWindowClassElseEmpty()
    {
        var fake = new X11WindowsTests.FakeProperties();
        fake.SetText(5, "WM_CLASS", "keepassxc\0KeePassXC\0");
        Assert.Equal("KeePassXC", X11ClipboardWatch.App(fake, 5, 0));
        Assert.Equal(string.Empty, X11ClipboardWatch.App(fake, 6, 0));
    }

    [Fact]
    public void ClipboardHistoryIsNotAvailableOnWayland()
    {
        Assert.True(Session.Clipboard(SessionKind.X11).IsAvailable);
        var wayland = Session.Clipboard(SessionKind.Wayland);
        Assert.False(wayland.IsAvailable);
        Assert.Equal(ClipboardFeature.WaylandReason, wayland.Reason);
        Assert.False(Session.Clipboard(SessionKind.Unknown).IsAvailable);
    }
}
