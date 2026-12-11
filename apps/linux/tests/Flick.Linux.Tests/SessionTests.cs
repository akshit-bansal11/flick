namespace Flick;

public class SessionTests
{
    private static Func<string, string?> Env(params (string Name, string Value)[] vars) =>
        name => vars.Where(v => v.Name == name).Select(v => v.Value).FirstOrDefault();

    [Theory]
    [InlineData("wayland", "Wayland")]
    [InlineData("WAYLAND", "Wayland")]
    [InlineData("x11", "X11")]
    public void TheSessionTypeWins(string type, string expected) =>
        Assert.Equal(Enum.Parse<SessionKind>(expected), Session.Detect(Env(("XDG_SESSION_TYPE", type), ("DISPLAY", ":0"), ("WAYLAND_DISPLAY", "wayland-0"))));

    [Fact]
    public void WaylandDisplayMeansWaylandWithNoSessionType() =>
        Assert.Equal(SessionKind.Wayland, Session.Detect(Env(("WAYLAND_DISPLAY", "wayland-0"), ("DISPLAY", ":0"))));

    [Fact]
    public void DisplayAloneMeansX11() => Assert.Equal(SessionKind.X11, Session.Detect(Env(("DISPLAY", ":0"))));

    [Fact]
    public void NothingMeansUnknown() => Assert.Equal(SessionKind.Unknown, Session.Detect(Env()));

    [Fact]
    public void TheHotkeyNeedsX11()
    {
        Assert.True(Session.Hotkey(SessionKind.X11).IsAvailable);

        var wayland = Session.Hotkey(SessionKind.Wayland);
        Assert.False(wayland.IsAvailable);
        Assert.Contains("flick --toggle", wayland.Reason, StringComparison.Ordinal);

        Assert.False(Session.Hotkey(SessionKind.Unknown).IsAvailable);
    }

    [Fact]
    public void ExplainThisIsNotAvailableOnWayland()
    {
        Assert.True(Session.Explain(SessionKind.X11).IsAvailable);

        var wayland = Session.Explain(SessionKind.Wayland);
        Assert.False(wayland.IsAvailable);
        Assert.Equal("Explain this cannot read selected text on Wayland", wayland.Reason);
        Assert.False(new ExplainFeature(wayland).Availability.IsAvailable);

        Assert.False(Session.Explain(SessionKind.Unknown).IsAvailable);
    }

    [Fact]
    public void SnipCapturesOnX11AndWaylandButNotWithoutADisplay()
    {
        Assert.True(Session.Snip(SessionKind.X11).IsAvailable);
        Assert.True(Session.Snip(SessionKind.Wayland).IsAvailable);
        Assert.False(Session.Snip(SessionKind.Unknown).IsAvailable);
    }
}
