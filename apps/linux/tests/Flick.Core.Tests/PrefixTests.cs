namespace Flick;

[Collection(PrefixesAlone.Name)]
public sealed class PrefixTests : IDisposable
{
    private static Dictionary<string, string> Map(params (string Mode, string Prefix)[] pairs) => pairs.ToDictionary(p => p.Mode, p => p.Prefix);

    private static LauncherResult R(LauncherState state, LauncherEvent ev) => LauncherReducer.Reduce(state, ev);

    private static LauncherState Loaded(params Mode[] shown) => R(new LauncherState(), new LauncherEvent.HintsLoaded(shown)).State;

    public void Dispose() => ModeTable.SetPrefixes(new Dictionary<string, string>());

    [Fact]
    public void ChangesAreKeptAndBlanksAndDefaultsDropped() =>
        Assert.Equal(
            Map(("emoji", "::"), ("windows", "!")),
            PrefixRules.Validate(Map(("windows", "!"), ("emoji", "::"), ("calc", " "), ("find", "/"))));

    [Fact]
    public void TwoModesNeverShareASymbol()
    {
        foreach (var clash in new[] { Map(("windows", "/")), Map(("find", "@")), Map(("windows", "!"), ("emoji", "!")) })
        {
            Assert.Throws<FeatureException>(() => PrefixRules.Validate(clash));
        }

        // A symbol its mode gave up can be taken, so two modes can swap.
        Assert.Equal(2, PrefixRules.Validate(Map(("windows", "/"), ("find", "@"))).Count);
    }

    [Fact]
    public void LettersSpacesAndLongTextAreRefused()
    {
        foreach (var bad in new[] { "a", "1", "/x", "///", "é", "! !", "😀", "\u00ad" })
        {
            Assert.Throws<FeatureException>(() => PrefixRules.Validate(Map(("find", bad))));
        }

        foreach (var good in new[] { "§", "£", "€", "\\", "!!" })
        {
            Assert.Single(PrefixRules.Validate(Map(("find", good))));
        }

        Assert.Throws<FeatureException>(() => PrefixRules.Validate(Map(("nope", "!"))));
    }

    [Fact]
    public void ABadHandEditPutsEveryPrefixBackToItsDefault()
    {
        Assert.Empty(PrefixRules.Sanitize(Map(("windows", "/"), ("emoji", "!"))));
        Assert.Single(PrefixRules.Sanitize(Map(("windows", "!"))));
        Assert.Empty(AppConfig.Parse("[prefixes]\nwindows = \"/\"\nemoji = \"!\"\n").Prefixes);
    }

    [Fact]
    public void OnlyChangesAreWrittenAndRead()
    {
        var config = new AppConfig();
        Assert.DoesNotContain("[prefixes]", config.ToToml());
        PrefixRules.Set(config, Mode.Windows, "!");
        Assert.Equal(Map(("windows", "!")), AppConfig.Parse(config.ToToml()).Prefixes);
        PrefixRules.Set(config, Mode.Windows, string.Empty);
        Assert.Empty(config.Prefixes);
    }

    [Fact]
    public void AChangedPrefixEntersItsModeAndTheOldOneIsText()
    {
        ModeTable.SetPrefixes(Map(("windows", "!")));
        Assert.Equal(("!", "@"), (Mode.Windows.Prefix(), Mode.Windows.DefaultPrefix()));
        var entered = R(new LauncherState(), new LauncherEvent.Text("!ab")).State;
        Assert.Equal((Mode.Windows, "ab"), (entered.Mode, entered.Input));
        Assert.Null(R(new LauncherState(), new LauncherEvent.Text("@")).State.Mode);
    }

    [Fact]
    public void ATwoSymbolPrefixWorksNextToAOneSymbolOneThatStartsTheSame()
    {
        ModeTable.SetPrefixes(Map(("emoji", "!!"), ("windows", "!")));
        var one = R(new LauncherState(), new LauncherEvent.Text("!")).State;
        Assert.Equal(Mode.Windows, one.Mode);
        Assert.Equal(Mode.Emoji, R(one, new LauncherEvent.Text("!")).State.Mode);
        var two = R(new LauncherState(), new LauncherEvent.Text("!!")).State;
        Assert.Equal((Mode.Emoji, string.Empty), (two.Mode, two.Input));
    }

    [Fact]
    public void TheHintShowsOnceWhenAPrefixIsTypedAndStaysWhileTheModeIsOpen()
    {
        var typed = R(Loaded(Mode.Find), new LauncherEvent.Text("@"));
        Assert.Equal(Mode.Windows, typed.State.FirstHint);
        Assert.Equal([Mode.Find, Mode.Windows], Assert.Single(typed.Effects.OfType<LauncherEffect.SaveHinted>()).Modes);
        Assert.Equal("@ searches open windows. Press backspace to go back.", typed.State.FirstHint?.HintLine());
        var typing = R(typed.State, new LauncherEvent.Text("no")).State;
        Assert.Equal(Mode.Windows, typing.FirstHint);

        var left = R(typing with { Input = string.Empty }, new LauncherEvent.Tab(null)).State;
        Assert.Null(left.FirstHint);
        Assert.Null(R(left, new LauncherEvent.Text("@")).State.FirstHint);

        var hidden = R(R(typed.State, new LauncherEvent.Hidden()).State, new LauncherEvent.Shown()).State;
        Assert.Null(hidden.FirstHint);
        Assert.Null(R(hidden, new LauncherEvent.Text("@")).State.FirstHint);
    }

    [Fact]
    public void NoHintForAPrefixSeenBeforeForATabClickOrBeforeTheListIsLoaded()
    {
        Assert.Null(R(Loaded(Mode.Find), new LauncherEvent.Text("/")).State.FirstHint);
        Assert.Null(R(Loaded(Mode.Find), new LauncherEvent.Tab(Mode.Calc)).State.FirstHint);
        Assert.Null(R(new LauncherState(), new LauncherEvent.Text("@")).State.FirstHint);
    }

    [Fact]
    public void ThePlaceholderNamesTheAvailableModesThatHaveAWordByTheirCurrentPrefix()
    {
        Assert.Equal("Search, or type / files · > commands · = math · ? ask · @ windows", ModeTable.PlainPlaceholder(ModeTable.All));
        Assert.Equal("Search, or type / files · = math", ModeTable.PlainPlaceholder(ModeTable.Available(["apps", "math"])));
        Assert.Equal("Search", ModeTable.PlainPlaceholder(ModeTable.Available([])));
        ModeTable.SetPrefixes(Map(("find", "!")));
        Assert.Equal("Search, or type ! files · = math", ModeTable.PlainPlaceholder(ModeTable.Available(["apps", "math"])));
    }

    [Fact]
    public void ThePrefixesInUseNeverChangeTheDefaultsTheTourTeaches()
    {
        ModeTable.SetPrefixes(Map(("find", "!")));
        Assert.Equal("/", Mode.Find.DefaultPrefix());
    }

    [Fact]
    public void RowShortcutsDoNothingWhilePendingThenActOnTheNewRow()
    {
        var old = new Item("w1", ItemKind.Window, "old", "windows") { Actions = [ActionKind.Primary] };
        var pending = R(new LauncherState { Mode = Mode.Windows, Items = [old] }, new LauncherEvent.Text("fire")).State;
        Assert.True(pending.Pending);
        var close = new LauncherEvent.Key(new KeyInput("W", true, false, false));
        Assert.Empty(R(pending, close).Effects);
        Assert.Empty(R(pending, new LauncherEvent.Key(new KeyInput("Enter", true, false, false))).Effects);

        var fresh = new Item("w2", ItemKind.Window, "Firefox", "windows") { Actions = [ActionKind.Primary] };
        var landed = R(pending, new LauncherEvent.Results(pending.Seq, [fresh])).State;
        Assert.Equal(new LauncherEffect.Act("w2", "close"), Assert.Single(R(landed, close).Effects));
    }
}
