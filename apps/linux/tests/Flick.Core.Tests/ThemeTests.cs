using Flick.Theme;

namespace Flick;

public class ThemeTests
{
    [Theory]
    [InlineData("#fff", 255, 255, 255)]
    [InlineData("#0b0f14", 11, 15, 20)]
    [InlineData("#ABCDEF", 171, 205, 239)]
    public void HexParses(string text, int r, int g, int b) =>
        Assert.Equal(new Rgb((byte)r, (byte)g, (byte)b), Colors.ParseHex(text));

    [Theory]
    [InlineData("12345")]
    [InlineData("#12345")]
    [InlineData("#gggggg")]
    [InlineData("#11223344")]
    [InlineData("red")]
    public void BadHexIsNull(string text) => Assert.Null(Colors.ParseHex(text));

    [Theory]
    [InlineData("oklch(1 0 0)", "#ffffff")]
    [InlineData("oklch(100% 0 0)", "#ffffff")]
    [InlineData("oklch(0 0 0)", "#000000")]
    [InlineData("oklch(0.5 0 0)", "#636363")]
    public void OklchParses(string text, string hex) =>
        Assert.Equal(hex, Colors.ToHex(Colors.ParseOklch(text) ?? throw new InvalidOperationException(text)));

    [Theory]
    [InlineData("oklch(2 0 0)")]
    [InlineData("oklch(0.5 -1 0)")]
    [InlineData("oklch(0.5 0)")]
    [InlineData("oklch(0.5 0 0 0)")]
    [InlineData("oklch 0.5 0 0")]
    public void BadOklchIsNull(string text) => Assert.Null(Colors.ParseOklch(text));

    [Fact]
    public void ContrastOfBlackOnWhiteIs21() =>
        Assert.Equal(21.0, Colors.Ratio(Rgb.Black, Rgb.White), 9);

    [Fact]
    public void LiftRaisesGreyOnWhiteToTheTarget()
    {
        var grey = new Rgb(0xaa, 0xaa, 0xaa);

        var lifted = Colors.Lift(grey, [Rgb.White], 4.5);

        Assert.True(Colors.Ratio(lifted, Rgb.White) >= 4.5);
        Assert.NotEqual(grey, lifted);
    }

    [Fact]
    public void LiftKeepsAColourThatAlreadyHoldsTheTarget() =>
        Assert.Equal(Rgb.Black, Colors.Lift(Rgb.Black, [Rgb.White], 4.5));

    [Fact]
    public void DuskIsDarkAndDayIsLight()
    {
        var registry = Builtin();

        Assert.True(registry.DefaultFor(dark: true).Resolved.Dark);
        Assert.False(registry.DefaultFor(dark: false).Resolved.Dark);
        Assert.Equal("Flick Dusk", registry.DefaultFor(dark: true).Seed.Name);
        Assert.Equal("Flick Day", registry.DefaultFor(dark: false).Seed.Name);
    }

    [Fact]
    public void EveryBundledThemeResolvesWithReadableRoles()
    {
        var registry = Builtin();

        Assert.True(registry.List.Count > 2, "the bundled seed files were not embedded");
        foreach (var theme in registry.List)
        {
            var r = theme.Resolved.Ratios;
            Assert.True(
                new[] { r.Text, r.Muted, r.AccentText, r.OnAccent, r.SelText, r.MutedBg, r.MutedSel }.All(v => v >= 4.5),
                $"{theme.Seed.Id} has a role under 4.5:1");
        }
    }

    [Fact]
    public void BundledIdsAreUnique()
    {
        var ids = Builtin().List.Select(t => t.Seed.Id).ToArray();

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void ABadColourNamesItsField()
    {
        var seed = Registry.DefaultSeed(dark: true) with { Bg = "nope" };

        Assert.Null(Derive.Resolve(seed, out var error));
        Assert.Equal("bad colour in field bg", error);
    }

    [Fact]
    public void ASelEqualToThePanelIsDerivedInstead()
    {
        var seed = Plain("#11161c");

        var resolved = Derive.Resolve(seed, out _) ?? throw new InvalidOperationException("did not resolve");

        Assert.NotEqual(resolved.Roles.Panel, resolved.Roles.Sel);
        Assert.True(Colors.Ratio(Hex(resolved.Roles.Sel), Hex(resolved.Roles.Panel)) >= Derive.MinSelContrast);
        Assert.True(resolved.Ratios.SelText >= 4.5);
    }

    [Fact]
    public void ADistinctSelIsKept()
    {
        var resolved = Derive.Resolve(Plain("#1d2a33"), out _) ?? throw new InvalidOperationException("did not resolve");

        Assert.Equal("#1d2a33", resolved.Roles.Sel);
    }

    // packages/tokens/palette.css and the Rust seeds repeat the same Dusk and Day strings; so does Registry. Equal, or this fails.
    [Fact]
    public void DefaultSeedsMatchPaletteCss()
    {
        var css = File.ReadAllText(Vectors.Path("packages", "tokens", "palette.css"));
        var dusk = Registry.DefaultSeed(dark: true);
        var day = Registry.DefaultSeed(dark: false);

        Assert.Equal(Css.Raw(css, "bg"), dusk.Bg);
        Assert.Equal(Css.Raw(css, "panel"), dusk.Panel);
        Assert.Equal(Css.Raw(css, "surface"), dusk.Surface);
        Assert.Equal(Css.Raw(css, "sel"), dusk.Sel);
        Assert.Equal(Css.Raw(css, "line"), dusk.Line);
        Assert.Equal(Css.Raw(css, "text"), dusk.Text);
        Assert.Equal(Css.Raw(css, "muted"), dusk.Muted);
        Assert.Equal(Css.Raw(css, "accent"), dusk.Accent);

        const string Light = "[data-theme=\"light\"]";
        Assert.Equal(Css.Raw(css, "bg", Light), day.Bg);
        Assert.Equal(Css.Raw(css, "panel", Light), day.Panel);
        Assert.Equal(Css.Raw(css, "surface", Light), day.Surface);
        Assert.Equal(Css.Raw(css, "sel", Light), day.Sel);
        Assert.Equal(Css.Raw(css, "line", Light), day.Line);
        Assert.Equal(Css.Raw(css, "text", Light), day.Text);
        Assert.Equal(Css.Raw(css, "muted", Light), day.Muted);
        Assert.Equal(Css.Raw(css, "accent", Light), day.Accent);
    }

    private static Registry Builtin() =>
        Registry.Builtin(out var error) ?? throw new InvalidOperationException("themes did not load: " + error);

    private static Rgb Hex(string hex) => Colors.ParseHex(hex) ?? throw new InvalidOperationException(hex);

    private static Seed Plain(string sel) =>
        new("t", "T", "imported", "#0b0f14", "#11161c", "#e6edf3", "#9aa7b4", "#5fa8ff", Sel: sel);
}
