namespace Flick;

public class HomeConfigTests
{
    [Fact]
    public void SanitizeDropsInvalidRepeatsAndCaps()
    {
        var tooLong = "app:" + new string('x', HomeConfig.MaxPinLength);
        var longest = "file:" + new string('y', HomeConfig.MaxPinLength - 5);

        var kept = HomeConfig.Sanitize(["cmd:lock", "app:a", "app:a", "file:b", string.Empty, tooLong, longest]);

        Assert.Equal(["app:a", "file:b", longest], kept);
        var many = HomeConfig.Sanitize(Enumerable.Range(0, 40).Select(i => $"app:{i}"));
        Assert.Equal(HomeConfig.MaxPins, many.Count);
        Assert.Equal("app:0", many[0]);
    }

    [Fact]
    public void TogglePinsThenUnpins()
    {
        var home = new HomeConfig();

        Assert.Equal(new PinResult(true, null), home.Toggle("app:a", known: true));
        Assert.Equal(new PinResult(true, null), home.Toggle("file:b", known: true));
        Assert.Equal(["app:a", "file:b"], home.Pins);

        // Unpinning needs no cache entry.
        Assert.Equal(new PinResult(false, null), home.Toggle("app:a", known: false));
        Assert.Equal(["file:b"], home.Pins);
    }

    [Fact]
    public void ToggleRefusesBadUnknownAndThe25th()
    {
        var home = new HomeConfig();
        Assert.Equal(PinError.Invalid, home.Toggle("cmd:lock", known: true).Error);
        Assert.Equal(PinError.Unavailable, home.Toggle("app:a", known: false).Error);
        for (var i = 0; i < HomeConfig.MaxPins; i++)
        {
            Assert.True(home.Toggle($"app:{i}", known: true).Pinned);
        }

        var full = home.Toggle("app:extra", known: true);

        Assert.Equal(PinError.Full, full.Error);
        Assert.Contains("24", HomeConfig.Message(PinError.Full), StringComparison.Ordinal);
        Assert.Equal(HomeConfig.MaxPins, home.Pins.Count);

        // A full list can still be unpinned from.
        Assert.False(home.Toggle("app:0", known: false).Pinned);
    }

    [Fact]
    public void EveryErrorHasAMessage()
    {
        foreach (var error in Enum.GetValues<PinError>())
        {
            Assert.NotEmpty(HomeConfig.Message(error));
        }
    }
}
