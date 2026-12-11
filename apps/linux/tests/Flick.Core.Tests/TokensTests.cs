namespace Flick;

public class TokensTests
{
    // packages/tokens/scale.css is the one source: the Rust app, the site and this app read it. Every number Tokens holds is
    // checked against it, so a change there fails here.
    [Fact]
    public void ValuesMatchScaleCss()
    {
        var css = File.ReadAllText(Vectors.Path("packages", "tokens", "scale.css"));

        (string Name, double Value)[] expected =
        [
            ("fs-caption", Tokens.FsCaption),
            ("fs-body", Tokens.FsBody),
            ("fs-input", Tokens.FsInput),
            ("fs-title", Tokens.FsTitle),
            ("lh-answer", Tokens.LhAnswer),
            ("sp-1", Tokens.Sp1),
            ("sp-2", Tokens.Sp2),
            ("sp-3", Tokens.Sp3),
            ("sp-4", Tokens.Sp4),
            ("sp-5", Tokens.Sp5),
            ("sp-6", Tokens.Sp6),
            ("sp-7", Tokens.Sp7),
            ("sp-8", Tokens.Sp8),
            ("sp-9", Tokens.Sp9),
            ("r-control", Tokens.RControl),
            ("r-window", Tokens.RWindow),
            ("row", Tokens.Row),
            ("input", Tokens.Input),
            ("foot-h", Tokens.FootHeight),
            ("tab-h", Tokens.TabHeight),
            ("panel-max", Tokens.PanelMax),
            ("panel-w", Tokens.PanelWidth),
            ("dur-press", Tokens.DurPress),
            ("dur-reveal", Tokens.DurReveal),
            ("dur-scene", Tokens.DurScene),
        ];

        foreach (var (name, value) in expected)
        {
            Assert.True(Math.Abs(Css.Number(css, name) - value) < 1e-9, $"--l-{name} differs from Tokens");
        }
    }

    [Fact]
    public void EaseOutIsTheCssCurve()
    {
        var css = File.ReadAllText(Vectors.Path("packages", "tokens", "scale.css"));

        Assert.Equal("cubic-bezier(0.16, 1, 0.3, 1)", Css.Raw(css, "ease-out"));
        Assert.Equal([0.16, 1, 0.3, 1], Tokens.EaseOut);
    }
}
