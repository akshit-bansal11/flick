namespace Flick;

public class DesktopEntryTests
{
    private static DesktopApp? Parse(string text, string[]? locales = null, string[]? desktops = null) =>
        DesktopEntry.Parse(text.Split('\n'), "x.desktop", "/usr/share/applications/x.desktop", locales ?? [], desktops ?? ["GNOME"]);

    private static DesktopApp App(string exec, string? icon = null, bool terminal = false) =>
        new("x.desktop", "Calc", exec, "/usr/share/applications/x.desktop") { Icon = icon, Terminal = terminal };

    [Fact]
    public void ParsesTheMainGroupOnly()
    {
        var app = Parse("# note\n[Desktop Entry]\nType=Application\nName=Files\nExec=files %U\nIcon=folder\nTerminal=false\n[Desktop Action new]\nName=New window\nExec=files --new\n");

        Assert.NotNull(app);
        Assert.Equal(("Files", "files %U", "folder"), (app.Name, app.Exec, app.Icon));
        Assert.False(app.Terminal);
    }

    [Fact]
    public void LocalisedNameWinsInTheBestLocale()
    {
        var text = "[Desktop Entry]\nType=Application\nName=Files\nName[de]=Dateien\nName[de_AT]=Dateien AT\nExec=f\n";

        Assert.Equal("Dateien AT", Parse(text, ["de_AT", "de"])?.Name);
        Assert.Equal("Dateien", Parse(text, ["de_CH", "de"])?.Name);
        Assert.Equal("Files", Parse(text, ["fr"])?.Name);
    }

    [Fact]
    public void LocalesFollowTheSpecOrder()
    {
        Assert.Equal(["de_AT@euro", "de_AT", "de@euro", "de"], DesktopEntry.Locales("de_AT.UTF-8@euro"));
        Assert.Equal(["en_US", "en"], DesktopEntry.Locales("en_US.UTF-8"));
        Assert.Empty(DesktopEntry.Locales("C"));
        Assert.Empty(DesktopEntry.Locales(null));
    }

    [Theory]
    [InlineData("Type=Application\nNoDisplay=true")]
    [InlineData("Type=Application\nHidden=true")]
    [InlineData("Type=Link")]
    [InlineData("Type=Application\nOnlyShowIn=KDE;")]
    [InlineData("Type=Application\nNotShowIn=GNOME;KDE;")]
    public void HiddenEntriesAreNotListed(string lines) =>
        Assert.Null(Parse("[Desktop Entry]\nName=A\nExec=a\n" + lines + "\n"));

    [Fact]
    public void ShowInListsUseTheCurrentDesktop()
    {
        var text = "[Desktop Entry]\nType=Application\nName=A\nExec=a\nOnlyShowIn=KDE;GNOME;\n";

        Assert.NotNull(Parse(text, desktops: ["ubuntu", "GNOME"]));
        Assert.Null(Parse(text, desktops: []));
    }

    [Fact]
    public void NeedsANameAndAnExec()
    {
        Assert.Null(Parse("[Desktop Entry]\nType=Application\nExec=a\n"));
        Assert.Null(Parse("[Desktop Entry]\nType=Application\nName=A\n"));
    }

    [Fact]
    public void StringEscapesAreUndone()
    {
        var app = Parse("[Desktop Entry]\nType=Application\nName=A\\sB\nExec=a\\\\b\n");

        Assert.Equal(("A B", "a\\b"), (app?.Name, app?.Exec));
    }

    [Fact]
    public void KeywordListsSplitOnSemicolons() => Assert.Equal(["a;b", "c"], DesktopEntry.Items("a\\;b;c;"));

    [Fact]
    public void SplitRemovesQuoting()
    {
        Assert.Equal(["prog", "a b", "c\"d", "$x"], ExecLine.Split("prog \"a b\" \"c\\\"d\" \"\\$x\""));
        Assert.Equal(["prog", string.Empty], ExecLine.Split("prog \"\""));
        Assert.Null(ExecLine.Split("prog \"open"));
    }

    [Fact]
    public void FieldCodesWithNoFilesAreDroppedAndPercentIsKept()
    {
        Assert.Equal(["calc", "--open=", "100%"], ExecLine.Argv(App("calc %U --open=%f 100%%")));
        Assert.Equal(["calc", "Calc", "/usr/share/applications/x.desktop"], ExecLine.Argv(App("calc %c %k")));
    }

    [Fact]
    public void IconCodeIsTwoArgumentsOrNothing()
    {
        Assert.Equal(["calc", "--icon", "calc-icon"], ExecLine.Argv(App("calc %i", "calc-icon")));
        Assert.Equal(["calc"], ExecLine.Argv(App("calc %i")));
    }

    [Fact]
    public void EmptyCommandsAndOpenQuotesAreInvalid()
    {
        Assert.Null(ExecLine.Argv(App("   ")));
        Assert.Null(ExecLine.Argv(App("calc \"open")));
    }

    [Fact]
    public void UnlistedFieldCodesAreDroppedWithAWarning()
    {
        List<string> warnings = [];

        Assert.Equal(["calc", "--x="], ExecLine.Argv(App("calc %x --x=%y"), warnings.Add));
        Assert.Equal(["calc"], ExecLine.Argv(App("calc %"), warnings.Add));

        Assert.Equal(3, warnings.Count);
        Assert.Contains("%x", warnings[0], StringComparison.Ordinal);
        Assert.Contains("%y", warnings[1], StringComparison.Ordinal);
    }

    [Fact]
    public void DeprecatedCodesAreRemoved() => Assert.Equal(["calc"], ExecLine.Argv(App("calc %d %D %n %N %v %m")));

    [Fact]
    public void TerminalAppsRunThroughTheTerminalOrNotAtAll()
    {
        var app = App("htop --tree", terminal: true);

        var with = ExecLine.Plan(app, name => name == "x-terminal-emulator");
        var without = ExecLine.Plan(app, _ => false);

        Assert.Equal(["x-terminal-emulator", "-e", "htop", "--tree"], with.Argv);
        Assert.Null(without.Argv);
        Assert.Equal("This app needs a terminal", without.Error);
    }

    [Theory]
    [InlineData("gnome-terminal", "gnome-terminal|--|htop")]
    [InlineData("konsole", "konsole|-e|htop")]
    [InlineData("xfce4-terminal", "xfce4-terminal|-x|htop")]
    [InlineData("kitty", "kitty|htop")]
    [InlineData("foot", "foot|htop")]
    [InlineData("xdg-terminal-exec", "xdg-terminal-exec|htop")]
    public void ATerminalAppRunsInTheTerminalThatIsInstalled(string installed, string expected)
    {
        var plan = ExecLine.Plan(App("htop", terminal: true), name => name == installed);
        Assert.Equal(expected.Split('|'), plan.Argv);
    }

    [Fact]
    public void TheUsersTerminalComesFirst()
    {
        var app = App("htop", terminal: true);

        // $TERMINAL wins over every installed terminal, with its own flag when Flick knows it and -e otherwise.
        Assert.Equal(["/usr/bin/kitty", "htop"], ExecLine.Plan(app, _ => true, preferred: "/usr/bin/kitty").Argv);
        Assert.Equal(["wezterm", "-e", "htop"], ExecLine.Plan(app, _ => true, preferred: "wezterm").Argv);

        // A $TERMINAL that is not installed is skipped.
        Assert.Equal(["xterm", "-e", "htop"], ExecLine.Plan(app, name => name == "xterm", preferred: "wezterm").Argv);
    }

    [Fact]
    public void APlainAppKeepsItsWorkingDirectory()
    {
        var plan = ExecLine.Plan(App("calc") with { WorkingDirectory = "/tmp" }, _ => false);

        Assert.Equal(["calc"], plan.Argv);
        Assert.Equal("/tmp", plan.WorkingDirectory);
        Assert.Null(plan.Error);
    }
}
