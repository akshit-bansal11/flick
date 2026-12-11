using System.Text.Json.Nodes;

namespace Flick;

public class ReducerTests
{
    private static Item Row(string id, ItemKind kind = ItemKind.App, IReadOnlyList<ActionKind>? actions = null) =>
        new(id, kind, id, "apps") { Score = 1, Actions = actions ?? [ActionKind.Primary] };

    private static Item Located(string id) => Row(id, actions: [ActionKind.Primary, ActionKind.Location]);

    private static LauncherState WithItems(LauncherState state, int count = 3) => state with { Items = [.. Enumerable.Range(0, count).Select(i => Row($"i{i}"))] };

    private static LauncherResult R(LauncherState state, LauncherEvent ev) => LauncherReducer.Reduce(state, ev);

    private static LauncherEvent.Key Key(string name, bool ctrl = false, bool shift = false) => new LauncherEvent.Key(new KeyInput(name, ctrl, false, shift));

    private static LauncherEvent.Text Typed(string text) => new LauncherEvent.Text(text);

    private static void Fx(LauncherResult result, params LauncherEffect[] expected) => Assert.Equal(expected, result.Effects);

    private static List<string> Ids(LauncherState state) => [.. state.Items.Select(i => i.Id)];

    private static void AssertSearch(LauncherResult result, int seq, SearchMode wire, string text, int? limit, IEnumerable<string> sources)
    {
        var search = Assert.IsType<LauncherEffect.Search>(Assert.Single(result.Effects));
        Assert.Equal((seq, wire, text, limit), (search.Seq, search.Mode, search.Text, search.Limit));
        Assert.Equal(sources, search.Sources);
    }

    private static LauncherState Pick(LauncherState state, string id) => state with { Selected = state.Items.ToList().FindIndex(i => i.Id == id) };

    // Show and hide

    [Fact]
    public void ShownResetsToTheAllTabAndLoadsHome()
    {
        var result = R(new LauncherState { Mode = Mode.Find, Input = "x" }, new LauncherEvent.Shown());

        Fx(result, new LauncherEffect.LoadHome());
        Assert.Null(result.State.Mode);
        Assert.Equal(string.Empty, result.State.Input);
        Assert.True(result.State.Visible);
    }

    [Fact]
    public void HiddenKeepsHomePinsAndTheSequence()
    {
        var state = new LauncherState
        {
            Mode = Mode.Find,
            Input = "x",
            Seq = 7,
            Visible = true,
            RequestToken = 3,
            Home = [Row("h")],
            HomeReady = true,
            Pins = ["app:h"],
        };

        var result = R(state, new LauncherEvent.Hidden());

        Assert.Equal(["h"], result.State.Home.Select(i => i.Id));
        Assert.Equal(["h"], Ids(result.State));
        Assert.Equal(["app:h"], result.State.Pins);
        Assert.Equal(7, result.State.Seq);
        Assert.Equal(3, result.State.RequestToken);
        Assert.False(result.State.Visible);
        Assert.Equal(string.Empty, result.State.Input);
        Assert.Empty(result.Effects);
    }

    [Fact]
    public void ShownKeepsTheReportedSources()
    {
        var result = R(new LauncherState { EnabledSources = ["apps"], WebTitle = "Google" }, new LauncherEvent.Shown());

        Assert.Equal(["apps"], result.State.EnabledSources);
        Assert.Equal("Google", result.State.WebTitle);
    }

    // Text and search

    [Fact]
    public void TextChangeSearchesWithAGrowingSeqAndTheModeSources()
    {
        var first = R(new LauncherState { Mode = Mode.Commands }, Typed("ab"));
        var second = R(first.State, Typed("abc"));

        var sources = Mode.Commands.Search().Sources;
        AssertSearch(first, 1, SearchMode.Command, "ab", null, sources);
        AssertSearch(second, 2, SearchMode.Command, "abc", null, sources);
        Assert.True(second.State.Pending);
    }

    [Fact]
    public void PlainTextSearchesAppsAndFeaturesAndShowsFallbackRowsAtOnce()
    {
        var result = R(new LauncherState(), Typed("saf"));

        AssertSearch(result, 1, SearchMode.Command, "saf", null, ["apps", "features"]);
        Assert.Equal(["ui:find", "ui:ask"], Ids(result.State));
    }

    [Fact]
    public void PlainTextKeepsPreviousResultsUnderTheFallbackRows()
    {
        var typed = R(new LauncherState(), Typed("sa")).State;
        var landed = R(typed, new LauncherEvent.Results(1, [Row("app:a")])).State;
        Assert.Equal(["app:a", "ui:find", "ui:ask"], Ids(landed));

        var next = R(landed, Typed("saf")).State;

        Assert.Equal(["app:a", "ui:find", "ui:ask"], Ids(next));
    }

    [Fact]
    public void TheWebRowNamesTheFirstShortcut()
    {
        var rows = R(new LauncherState { EnabledSources = ["apps", "ask", "web"], WebTitle = "Google" }, Typed("cat")).State.Items;

        Assert.Equal(["ui:find", "ui:web", "ui:ask"], rows.Select(r => r.Id));
        Assert.Equal("Search Google for “cat”", rows[1].Title);
    }

    [Fact]
    public void AskRowIsAbsentWhenAskIsOff() =>
        Assert.Equal(["ui:find"], Ids(R(new LauncherState { EnabledSources = ["apps"] }, Typed("cat")).State));

    [Fact]
    public void BlankTextOnTheAllTabListsHomeInsteadOfSearching()
    {
        var result = R(new LauncherState { Home = [Row("h")] }, Typed(string.Empty));

        Assert.Equal(["h"], Ids(result.State));
        Assert.Empty(result.Effects);
    }

    [Fact]
    public void ClearingTheFieldLoadsHomeOnce()
    {
        var typed = R(new LauncherState(), Typed("a")).State;

        var cleared = R(typed, Typed(string.Empty));

        Fx(cleared, new LauncherEffect.LoadHome());
        Assert.Empty(R(cleared.State, Typed(string.Empty)).Effects);
    }

    [Fact]
    public void StaleResultsAreDropped()
    {
        var state = R(new LauncherState { Mode = Mode.Find }, Typed("a")).State;

        Assert.Empty(R(state, new LauncherEvent.Results(5, [Row("x")])).State.Items);
        var landed = R(state, new LauncherEvent.Results(1, [Row("x")])).State;

        Assert.Equal(["x"], Ids(landed));
        Assert.False(landed.Pending);
    }

    [Fact]
    public void ResultsResetSelectionAndArming()
    {
        var state = R(new LauncherState { Mode = Mode.Find }, Typed("a")).State with { Selected = 2, Armed = true };

        var landed = R(state, new LauncherEvent.Results(1, [Row("x"), Row("y")])).State;

        Assert.Equal(0, landed.Selected);
        Assert.False(landed.Armed);
    }

    [Fact]
    public void SearchFailureEndsPendingForTheCurrentSeqOnly()
    {
        var state = R(new LauncherState { Mode = Mode.Find }, Typed("a")).State;

        Assert.True(R(state, new LauncherEvent.SearchFailed(9)).State.Pending);
        Assert.False(R(state, new LauncherEvent.SearchFailed(1)).State.Pending);
    }

    [Fact]
    public void EmojiAsksForSixteenRowsAtMost() =>
        AssertSearch(R(new LauncherState { Mode = Mode.Emoji }, Typed("smi")), 1, SearchMode.Emoji, "smi", 16, ["emoji"]);

    // Prefixes

    [Fact]
    public void APrefixIntoAnEmptyFieldEntersTheMode()
    {
        var result = R(new LauncherState(), Typed(">lock"));

        Assert.Equal(Mode.Commands, result.State.Mode);
        Assert.Equal("lock", result.State.Input);
        AssertSearch(result, 1, SearchMode.Command, "lock", null, Mode.Commands.Search().Sources);
    }

    [Fact]
    public void AskStaysATextModeAndNeverSearches()
    {
        var result = R(new LauncherState(), Typed("?"));
        Assert.Equal(Mode.Query, result.State.Mode);
        Fx(result, new LauncherEffect.LoadThinkingModes());

        var typed = R(result.State, Typed("why"));

        Assert.Equal("why", typed.State.Input);
        Assert.Empty(typed.Effects);
    }

    [Fact]
    public void EqualsAfterQuestionMarkEntersTranslate()
    {
        var ask = R(new LauncherState(), Typed("?")).State;

        var translate = R(ask, Typed("="));

        Assert.Equal(Mode.Translate, translate.State.Mode);
        Assert.Equal(string.Empty, translate.State.Input);
    }

    [Fact]
    public void QuestionThenEqualsTypedIntoTheAllTabAlsoEntersTranslate()
    {
        var first = R(new LauncherState { EnabledSources = ["apps", "translate"] }, Typed("?"));
        Assert.Null(first.State.Mode);
        Assert.Equal("?", first.State.Input);

        var second = R(first.State, Typed("?="));

        Assert.Equal(Mode.Translate, second.State.Mode);
        Assert.Equal(string.Empty, second.State.Input);
    }

    [Fact]
    public void APrefixOfAModeThatIsOffStaysText()
    {
        var result = R(new LauncherState { EnabledSources = ["apps"] }, Typed(">lock"));

        Assert.Null(result.State.Mode);
        Assert.Equal(">lock", result.State.Input);
    }

    [Fact]
    public void PastedPrefixAndTextEnterTheMode()
    {
        var result = R(new LauncherState(), Typed("@slack"));

        Assert.Equal(Mode.Windows, result.State.Mode);
        Assert.Equal("slack", result.State.Input);
    }

    [Fact]
    public void TypingAPrefixCharacterLaterIsJustText()
    {
        var typed = R(new LauncherState(), Typed("a")).State;

        var result = R(typed, Typed("a>"));

        Assert.Null(result.State.Mode);
        Assert.Equal("a>", result.State.Input);
    }

    // Tabs

    [Fact]
    public void GoToATabCarriesTheTypedText()
    {
        var typed = R(new LauncherState(), Typed("lock")).State;

        var result = R(typed, Key("2", ctrl: true));

        Assert.Equal(Mode.Commands, result.State.Mode);
        Assert.Equal("lock", result.State.Input);
        Assert.Single(result.Effects);
    }

    [Fact]
    public void GoToTheCurrentOrADisabledTabDoesNothing()
    {
        Assert.Empty(R(new LauncherState { Mode = Mode.Find }, new LauncherEvent.Tab(Mode.Find)).Effects);
        Assert.Null(R(new LauncherState { EnabledSources = ["apps"] }, new LauncherEvent.Tab(Mode.Windows)).State.Mode);
    }

    [Fact]
    public void ControlTabCyclesAllThenEveryModeAndWraps()
    {
        var state = new LauncherState();
        var seen = new List<Mode?> { state.Mode };
        for (var i = 0; i < ModeTable.All.Count + 1; i++)
        {
            state = R(state, Key("Tab", ctrl: true)).State;
            seen.Add(state.Mode);
        }

        List<Mode?> expected = [null, .. ModeTable.All.Select(m => (Mode?)m), null];
        Assert.Equal(expected, seen);
        Assert.Equal(Mode.Emoji, R(new LauncherState(), Key("Tab", ctrl: true, shift: true)).State.Mode);
    }

    [Fact]
    public void BackspaceOnEmptyInputLeavesTheMode()
    {
        Assert.Null(R(new LauncherState { Mode = Mode.Windows }, Key("Backspace")).State.Mode);
        Assert.Equal(Mode.Windows, R(new LauncherState { Mode = Mode.Windows, Input = "x" }, Key("Backspace")).State.Mode);
    }

    // Selection

    [Fact]
    public void ArrowsMoveAndWrapAndArm()
    {
        var state = WithItems(new LauncherState());

        var down = R(state, Key("Down")).State;

        Assert.Equal(1, down.Selected);
        Assert.True(down.Armed);
        Assert.Equal(2, R(state, Key("Up")).State.Selected);
        Assert.Equal(0, R(new LauncherState(), Key("Down")).State.Selected);
        Assert.False(R(new LauncherState(), Key("Down")).State.Armed);
    }

    [Fact]
    public void AKeyOutsideTheTableEndsArming() =>
        Assert.False(R(WithItems(new LauncherState()) with { Armed = true }, Key("Left")).State.Armed);

    // Enter

    [Fact]
    public void EnterLaunchesTheSelectedRow() =>
        Fx(R(WithItems(new LauncherState()) with { Selected = 1 }, Key("Enter")), new LauncherEffect.Launch("i1"));

    [Fact]
    public void EnterOnAnEmptyListDoesNothing() => Assert.Empty(R(new LauncherState(), Key("Enter")).Effects);

    [Fact]
    public void EnterOnAResultWithACopyActionCopiesItsValue()
    {
        var row = Row("r", ItemKind.Result, [ActionKind.Primary, ActionKind.CopyResult]) with { Payload = new JsonObject { ["value"] = "42" } };

        Fx(R(new LauncherState { Items = [row] }, Key("Enter")), new LauncherEffect.CopyText("42"));
    }

    // Enter while a search is pending

    private static Item Answer(string value) =>
        Row("calc:" + value, ItemKind.Result, [ActionKind.Primary, ActionKind.CopyResult]) with { Payload = new JsonObject { ["value"] = value } };

    // 12*3 shows 36, then 12*34 is typed: its search is pending while the 36 row is still on screen.
    private static LauncherState TypedAgain()
    {
        var first = R(new LauncherState { Mode = Mode.Calc }, Typed("12*3")).State;
        var shown = R(first, new LauncherEvent.Results(first.Seq, [Answer("36")])).State;
        return R(shown, Typed("12*34")).State;
    }

    [Fact]
    public void EnterWhileASearchIsPendingWaitsForTheCurrentResults()
    {
        var state = TypedAgain();
        Assert.True(state.Pending);
        var pressed = R(state, Key("Enter"));
        Assert.Empty(pressed.Effects);
        Assert.True(pressed.State.EnterQueued);

        // Late results of the earlier text do not run it.
        var stale = R(pressed.State, new LauncherEvent.Results(state.Seq - 1, []));
        Assert.Empty(stale.Effects);
        var done = R(stale.State, new LauncherEvent.Results(state.Seq, [Answer("408")]));
        Fx(done, new LauncherEffect.CopyText("408"));
        Assert.False(done.State.EnterQueued);
    }

    [Fact]
    public void AQueuedEnterIsDroppedWhenTheTextChangesOrTheSearchFails()
    {
        var pressed = R(TypedAgain(), Key("Enter")).State;
        var edited = R(pressed, Typed("12*345")).State;
        Assert.False(edited.EnterQueued);
        Assert.Empty(R(edited, new LauncherEvent.Results(edited.Seq, [Answer("4140")])).Effects);

        var failed = R(pressed, new LauncherEvent.SearchFailed(pressed.Seq));
        Assert.False(failed.State.EnterQueued);
        Assert.Empty(failed.Effects);
    }

    [Fact]
    public void PasteKindsLaunchOnEnterAndCopyOnTheCopyChord()
    {
        var row = Row("s", ItemKind.Symbol, [ActionKind.Primary, ActionKind.CopyResult]) with { Payload = new JsonObject { ["value"] = "x" } };
        var state = new LauncherState { Mode = Mode.Emoji, Items = [row] };

        Fx(R(state, Key("Enter")), new LauncherEffect.Launch("s"));
        Fx(R(state, Key("C", ctrl: true, shift: true)), new LauncherEffect.CopyText("x"));
    }

    [Fact]
    public void CtrlEnterRevealsOnlyRowsWithALocation()
    {
        Fx(R(new LauncherState { Items = [Located("a")] }, Key("Enter", ctrl: true)), new LauncherEffect.Reveal("a"));
        Assert.Empty(R(new LauncherState { Items = [Row("b")] }, Key("Enter", ctrl: true)).Effects);
    }

    [Fact]
    public void ClickActivatesTheRowAndCtrlClickReveals()
    {
        var state = new LauncherState { Items = [Located("a"), Located("b")] };

        var click = R(state, new LauncherEvent.Activate(1, false));

        Fx(click, new LauncherEffect.Launch("b"));
        Assert.Equal(1, click.State.Selected);
        Fx(R(state, new LauncherEvent.Activate(0, true)), new LauncherEffect.Reveal("a"));
        Assert.Empty(R(state, new LauncherEvent.Activate(9, false)).Effects);
    }

    [Fact]
    public void CopyPathOnlyForFileRows()
    {
        Fx(R(new LauncherState { Mode = Mode.Find, Items = [Row("file:/a")] }, Key("C", ctrl: true, shift: true)), new LauncherEffect.CopyPath("file:/a"));
        Assert.Empty(R(new LauncherState { Mode = Mode.Find, Items = [Row("app:/a")] }, Key("C", ctrl: true, shift: true)).Effects);
    }

    // Fallback rows

    [Fact]
    public void TheFindRowEntersOpenWithTheTypedText()
    {
        var state = Pick(R(new LauncherState(), Typed("notes")).State, "ui:find");

        var result = R(state, Key("Enter"));

        Assert.Equal(Mode.Find, result.State.Mode);
        Assert.Equal("notes", result.State.Input);
        Assert.Single(result.Effects);
    }

    [Fact]
    public void TheWebRowSearchesTheWeb()
    {
        var state = Pick(R(new LauncherState { WebTitle = "Google" }, Typed(" cats ")).State, "ui:web");

        Fx(R(state, Key("Enter")), new LauncherEffect.WebSearch("cats"));
    }

    [Fact]
    public void TheAskRowAsksAtOnce()
    {
        var state = Pick(R(new LauncherState(), Typed("why")).State, "ui:ask");

        var result = R(state, Key("Enter"));

        Assert.Equal(Mode.Query, result.State.Mode);
        Assert.Equal(new LauncherEffect.Ask(1, "why"), result.Effects[^1]);
    }

    [Fact]
    public void FallbackRowsIgnoreTheRevealChord()
    {
        var state = R(new LauncherState(), Typed("why")).State with { Selected = 0 };

        Assert.Empty(R(state, Key("Enter", ctrl: true)).Effects);
    }

    // Ask and translate

    [Fact]
    public void EnterInAskSendsTheTrimmedTextWithANewToken()
    {
        var first = R(new LauncherState { Mode = Mode.Query, Input = "  hi  " }, Key("Enter"));

        Fx(first, new LauncherEffect.Ask(1, "hi"));
        Fx(R(first.State, Key("Enter")), new LauncherEffect.CancelAsk(1), new LauncherEffect.Ask(2, "hi"));
        Assert.Empty(R(new LauncherState { Mode = Mode.Query }, Key("Enter")).Effects);
    }

    [Fact]
    public void EnterInTranslateSendsATranslateRequest() =>
        Fx(R(new LauncherState { Mode = Mode.Translate, Input = "bonjour" }, Key("Enter")), new LauncherEffect.Translate(1, "bonjour"));

    // Confirm and outcomes

    [Fact]
    public void NeedsConfirmThenEnterAgainConfirmsOnce()
    {
        var state = new LauncherState { Items = [Row("cmd:restart", ItemKind.Command)] };

        var asked = R(state, new LauncherEvent.ActionOutcome("cmd:restart", new Outcome.NeedsConfirm("t", 3000)));

        Assert.Equal(new PendingConfirm("cmd:restart", "t"), asked.State.PendingConfirm);
        var confirmed = R(asked.State, Key("Enter"));
        Fx(confirmed, new LauncherEffect.Confirm("cmd:restart", "t", false));
        Assert.Null(confirmed.State.PendingConfirm);
        Fx(R(confirmed.State, Key("Enter")), new LauncherEffect.Launch("cmd:restart"));
    }

    [Fact]
    public void ConfirmForAProcessRowKills() =>
        Fx(
            R(new LauncherState { Items = [Row("proc:1", ItemKind.Process)], PendingConfirm = new PendingConfirm("proc:1", "t") }, Key("Enter")),
            new LauncherEffect.Confirm("proc:1", "t", true));

    [Fact]
    public void AConfirmForAnotherRowIsNotUsed() =>
        Fx(R(new LauncherState { Items = [Row("a")], PendingConfirm = new PendingConfirm("b", "t") }, Key("Enter")), new LauncherEffect.Launch("a"));

    [Fact]
    public void OutcomesClearTheConfirmAndTheNotice()
    {
        var state = new LauncherState { Notice = "old", PendingConfirm = new PendingConfirm("a", "t") };

        foreach (var outcome in new Outcome[] { new Outcome.Done(), new Outcome.Copied(), new Outcome.Paste("x", 1) })
        {
            var result = R(state, new LauncherEvent.ActionOutcome("a", outcome));
            Assert.Null(result.State.PendingConfirm);
            Assert.Null(result.State.Notice);
            Assert.Empty(result.Effects);
        }

        Fx(R(state, new LauncherEvent.ActionOutcome("a", new Outcome.HideLauncher())), new LauncherEffect.Hide());
    }

    [Fact]
    public void ShowItemsReplacesTheList()
    {
        var state = WithItems(new LauncherState()) with { Selected = 2, Armed = true };

        var result = R(state, new LauncherEvent.ActionOutcome("a", new Outcome.ShowItems([Row("n")])));

        Assert.Equal(["n"], Ids(result.State));
        Assert.Equal(0, result.State.Selected);
        Assert.False(result.State.Armed);
    }

    [Fact]
    public void ActionFailedShowsANoticeAndDropsTheConfirm()
    {
        var result = R(new LauncherState { PendingConfirm = new PendingConfirm("a", "t") }, new LauncherEvent.ActionFailed("boom"));

        Assert.Equal("boom", result.State.Notice);
        Assert.Null(result.State.PendingConfirm);
    }

    [Fact]
    public void TypingClearsTheNotice() => Assert.Null(R(new LauncherState { Notice = "boom" }, Typed("a")).State.Notice);

    // Delete keys

    [Fact]
    public void DeleteEndsAProcessOnlyAfterAnArrow()
    {
        var state = new LauncherState { Mode = Mode.Commands, Items = [Row("p1", ItemKind.Process), Row("p2", ItemKind.Process)] };

        Assert.Empty(R(state, Key("Delete")).Effects);
        var armed = R(state, Key("Down")).State;

        Fx(R(armed, Key("Delete")), new LauncherEffect.Kill("p2"));
    }

    [Fact]
    public void DeleteOnANonProcessDoesNothing()
    {
        var armed = R(new LauncherState { Mode = Mode.Commands, Items = [Row("a"), Row("b")] }, Key("Down")).State;

        Assert.Empty(R(armed, Key("Delete")).Effects);
    }

    [Fact]
    public void DeleteRemovesAClipOnlyAfterAnArrow()
    {
        var state = new LauncherState { Mode = Mode.Clipboard, Items = [Row("c1", ItemKind.Clip), Row("c2", ItemKind.Clip)] };

        Assert.Empty(R(state, Key("Delete")).Effects);
        var armed = R(state, Key("Down")).State;

        Fx(R(armed, Key("Delete")), new LauncherEffect.Act("c2", "delete"));
    }

    [Fact]
    public void CtrlWClosesAWindowRowOnly()
    {
        var state = new LauncherState { Mode = Mode.Windows, Items = [Row("w1", ItemKind.Window), Row("a")] };

        Fx(R(state, Key("W", ctrl: true)), new LauncherEffect.Act("w1", "close"));
        Assert.Empty(R(state with { Selected = 1 }, Key("W", ctrl: true)).Effects);
    }

    // Escape, sheet, settings

    [Fact]
    public void EscapeClearsTheInputThenHides()
    {
        var typed = R(new LauncherState(), Typed("abc")).State;

        var cleared = R(typed, Key("Esc"));

        Assert.Equal(string.Empty, cleared.State.Input);
        Fx(cleared, new LauncherEffect.LoadHome());
        Fx(R(cleared.State, Key("Esc")), new LauncherEffect.Hide());
    }

    [Fact]
    public void EscapeInAModeClearsTextButKeepsTheMode()
    {
        var result = R(new LauncherState { Mode = Mode.Commands, Input = "lo" }, Key("Esc"));

        Assert.Equal(Mode.Commands, result.State.Mode);
        Assert.Equal(string.Empty, result.State.Input);
    }

    [Fact]
    public void TheSheetCoversTheBodyAndOnlyItsKeysAct()
    {
        var state = R(WithItems(new LauncherState()), Key("F1")).State;
        Assert.True(state.Sheet);

        Assert.Equal(0, R(state, Key("Down")).State.Selected);
        Assert.Empty(R(state, Key("Enter")).Effects);
        Assert.False(R(state, Key("Esc")).State.Sheet);
        Assert.False(R(state, Key("/", ctrl: true)).State.Sheet);
        Assert.False(R(state, Key("F1")).State.Sheet);
        Assert.Empty(R(state, Key("Esc")).Effects);
    }

    [Fact]
    public void CtrlCommaOpensSettings() => Fx(R(new LauncherState(), Key(",", ctrl: true)), new LauncherEffect.OpenSettings("general"));

    // Pins and home

    [Fact]
    public void CtrlPPinsAppsAndFilesOnly()
    {
        var state = new LauncherState { Items = [Row("app:a"), Row("cmd:x", ItemKind.Command)] };

        Fx(R(state, Key("P", ctrl: true)), new LauncherEffect.TogglePin("app:a"));
        Assert.Empty(R(state with { Selected = 1 }, Key("P", ctrl: true)).Effects);
    }

    [Fact]
    public void HomeLoadedFillsTheBlankTabAndFollowsTheSelectedRow()
    {
        var state = new LauncherState { Items = [Row("a"), Row("b"), Row("c")], Selected = 1 };

        var result = R(state, new LauncherEvent.HomeLoaded([Row("c"), Row("b"), Row("a")], ["app:b"]));

        Assert.Equal(["c", "b", "a"], Ids(result.State));
        Assert.Equal(1, result.State.Selected);
        Assert.Equal(["app:b"], result.State.Pins);
        Assert.True(result.State.HomeReady);
        Assert.Equal(0, R(state, new LauncherEvent.HomeLoaded([Row("b"), Row("a")], [])).State.Selected);
        Assert.Equal(0, R(state, new LauncherEvent.HomeLoaded([Row("x")], [])).State.Selected);
    }

    [Fact]
    public void HomeLoadedInAModeOnlyStoresHome()
    {
        var result = R(new LauncherState { Mode = Mode.Find, Items = [Row("r")] }, new LauncherEvent.HomeLoaded([Row("h")], []));

        Assert.Equal(["r"], Ids(result.State));
        Assert.Equal(["h"], result.State.Home.Select(i => i.Id));
    }

    [Fact]
    public void EnabledSourcesNarrowTheTabs()
    {
        var result = R(new LauncherState(), new LauncherEvent.EnabledSources(["apps", "math"], null));

        Assert.Equal([Mode.Find, Mode.Calc], ModeTable.Available(result.State.EnabledSources));
    }

    // Copy

    [Fact]
    public void CopyDoneShowsAndClearsTheCopiedFlag()
    {
        var ok = R(new LauncherState(), new LauncherEvent.CopyDone(true));
        Assert.True(ok.State.Copied);
        Assert.False(ok.State.CopyFailed);
        Fx(ok, new LauncherEffect.ClearCopied(LauncherReducer.CopiedMs));

        var failed = R(new LauncherState(), new LauncherEvent.CopyDone(false));
        Assert.True(failed.State.CopyFailed);
        Assert.False(failed.State.Copied);

        var cleared = R(failed.State, new LauncherEvent.CopiedDone());
        Assert.False(cleared.State.CopyFailed);
        Assert.False(cleared.State.Copied);
    }
}
