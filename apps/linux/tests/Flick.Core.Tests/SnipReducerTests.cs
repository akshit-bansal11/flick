namespace Flick;

/// <summary><c>apps/desktop/src/snip/reducer.test.ts</c> and the Mac port, for Linux: Ctrl is the fine step, there is no Copy text mode.</summary>
public class SnipReducerTests
{
    private static readonly SnipSize Screen = new(1000, 600);
    private static readonly SnipTranslated Sample = new("neko", "Japanese", "English", "Cat", "A cat", "openai", "gpt");

    private static SnipState Run(SnipState s, params SnipEvent[] events) => events.Aggregate(s, SnipReducer.Reduce);

    private static SnipEvent.Key Key(string name, bool ctrl = false, bool shift = false) => new(new KeyInput(name, ctrl, false, shift));

    private static SnipState Started(SnipMode mode = SnipMode.Translate) => SnipReducer.Reduce(new SnipState(), new SnipEvent.Start(mode, Screen));

    private static SnipState Dragged() => Run(Started(), new SnipEvent.Down(new SnipPoint(100, 100)), new SnipEvent.Move(new SnipPoint(300, 250)));

    private static SnipState Working() => SnipReducer.Reduce(Started(), Key("Enter"));

    [Fact]
    public void StartsIdleOnTheEventsModeAndSize()
    {
        var s = Started(SnipMode.Ask);
        Assert.Equal(SnipPhase.Idle, s.Phase);
        Assert.Equal(SnipMode.Ask, s.Mode);
        Assert.Equal(Screen, s.Screen);
        Assert.Null(s.Rect);
        Assert.Equal(1, s.Epoch);
    }

    [Fact]
    public void DragsASelectionAndWorksOnRelease()
    {
        var s = Dragged();
        Assert.Equal(SnipPhase.Selecting, s.Phase);
        Assert.Equal(new SnipRect(100, 100, 200, 150), s.Rect);
        var released = SnipReducer.Reduce(s, new SnipEvent.Up());
        Assert.Equal(SnipPhase.Working, released.Phase);
        Assert.Equal(new SnipJob(1, SnipMode.Translate, s.Rect, null, false), released.Job);
    }

    [Fact]
    public void IgnoresASelectionUnder4By4()
    {
        var s = Run(Started(), new SnipEvent.Down(new SnipPoint(10, 10)), new SnipEvent.Move(new SnipPoint(13, 40)), new SnipEvent.Up());
        Assert.Equal(SnipPhase.Idle, s.Phase);
        Assert.Null(s.Rect);
        Assert.Null(s.Job);
    }

    [Fact]
    public void SnipsACentredHalfScreenOnEnterWithNoDrag() => Assert.Equal(new SnipRect(250, 150, 500, 300), Working().Job?.Rect);

    [Fact]
    public void ArrowsMove8OrOneWithCtrlAndShiftResizes()
    {
        Assert.Equal(258, SnipReducer.Reduce(Started(), Key("Right")).Rect?.X);
        var fine = SnipReducer.Reduce(Started(), Key("Up", ctrl: true)).Rect;
        Assert.Equal(149, fine?.Y);
        var grown = Run(Started(), [.. Enumerable.Repeat<SnipEvent>(Key("Right", shift: true), 80)]);
        Assert.Equal(750, grown.Rect?.W);
        var moved = Run(Started(), [.. Enumerable.Repeat<SnipEvent>(Key("Left"), 200)]);
        Assert.Equal(0, moved.Rect?.X);
        Assert.Equal(500, moved.Rect?.W);
    }

    [Fact]
    public void TabCyclesTheFourModesAndColourGetsACursor()
    {
        var s = Started();
        SnipMode[] order = [SnipMode.Ask, SnipMode.Colour, SnipMode.Image, SnipMode.Translate];
        foreach (var mode in order)
        {
            s = SnipReducer.Reduce(s, Key("Tab"));
            Assert.Equal(mode, s.Mode);
        }

        Assert.Equal(SnipMode.Image, SnipReducer.Reduce(Started(), Key("Tab", shift: true)).Mode);
        Assert.Equal(new SnipPoint(500, 300), SnipReducer.Reduce(Started(SnipMode.Ask), Key("Tab")).Point);
    }

    [Fact]
    public void PicksAColourByHoverArrowsEnterOrClick()
    {
        var s = Started(SnipMode.Colour);
        Assert.Equal(new SnipPoint(500, 300), s.Point);
        Assert.Equal(new SnipPoint(20, 30), SnipReducer.Reduce(s, new SnipEvent.Move(new SnipPoint(20, 30))).Point);
        Assert.Equal(new SnipPoint(492, 300), SnipReducer.Reduce(s, Key("Left")).Point);
        Assert.Equal(new SnipPoint(499, 300), SnipReducer.Reduce(s, Key("Left", ctrl: true)).Point);
        Assert.Equal(new SnipPoint(999, 0), SnipReducer.Reduce(s, new SnipEvent.Move(new SnipPoint(5000, -3))).Point);
        var enter = SnipReducer.Reduce(s, Key("Enter"));
        Assert.Equal(SnipMode.Colour, enter.Job?.Mode);
        Assert.Equal(s.Point, enter.Job?.Point);
        Assert.Equal(new SnipPoint(7, 8), SnipReducer.Reduce(s, new SnipEvent.Down(new SnipPoint(7, 8))).Job?.Point);
    }

    [Fact]
    public void TakesAResultOnlyForTheCurrentJob()
    {
        var working = Working();
        Assert.Equal(SnipPhase.Working, SnipReducer.Reduce(working, new SnipEvent.Done(9, new SnipResult.ImageCopied())).Phase);
        var taken = SnipReducer.Reduce(working, new SnipEvent.Done(1, new SnipResult.Translated(Sample)));
        Assert.Equal(SnipPhase.Result, taken.Phase);
        Assert.True(taken.ShowsCard);
        Assert.False(taken.Closing);
    }

    [Fact]
    public void AskClosesTheOverlayAndShowsNoCard()
    {
        var asked = SnipReducer.Reduce(Working(), new SnipEvent.Done(1, new SnipResult.Asked(new PngImage("iVBO"))));
        Assert.True(asked.Closing);
        Assert.False(asked.ShowsCard);
    }

    [Fact]
    public void EscClosesFromEveryPhaseAndOtherKeysWaitWhileWorking()
    {
        var working = Working();
        var failed = SnipReducer.Reduce(working, new SnipEvent.Fail(SnipError.Offline, 1));
        foreach (var s in new[] { Started(), Dragged(), working, failed })
        {
            Assert.True(SnipReducer.Reduce(s, Key("Esc")).Closing);
        }

        foreach (var name in new[] { "Tab", "Left", "Enter" })
        {
            Assert.Equal(working, SnipReducer.Reduce(working, Key(name)));
        }
    }

    [Fact]
    public void AFailureShowsItsFixAndRetryForcesTheSameJob()
    {
        var working = Working();
        var failed = SnipReducer.Reduce(working, new SnipEvent.Fail(SnipError.ProtectedVideo, 1));
        Assert.Equal(SnipPhase.Error, failed.Phase);
        Assert.Equal(new SnipCardAction.FixIt(SnipFix.Force), Assert.Single(SnipCard.Actions(failed)));
        Assert.Equal("Snip did not finish", SnipCard.Title(failed));
        var retried = SnipReducer.Reduce(failed, new SnipEvent.Retry(true));
        Assert.Equal(new SnipJob(2, SnipMode.Translate, working.Rect, null, true), retried.Job);
        Assert.Equal(working, SnipReducer.Reduce(working, new SnipEvent.Fail(SnipError.Cancelled, 1)));
        Assert.Equal(working, SnipReducer.Reduce(working, new SnipEvent.Fail(SnipError.Offline, 7)));
    }

    [Fact]
    public void ATranslationOffersCopiesTheImageAndAsk()
    {
        var done = SnipReducer.Reduce(Working(), new SnipEvent.Done(1, new SnipResult.Translated(Sample)));
        string[] labels = ["Copy natural", "Copy literal", "Copy image", "Save PNG", "Ask about this"];
        Assert.Equal(labels, SnipCard.Actions(done).Select(a => a.Label));
        Assert.Equal(new SnipCardAction.Copy("Copy natural", "A cat"), SnipCard.Actions(done)[0]);
        Assert.Equal("Translation", SnipCard.Title(done));
        Assert.Equal("AI generated · openai · gpt", SnipCard.Disclosure(Sample));
        Assert.Equal("Original · Japanese", SnipCard.OriginalTitle(Sample));
        var asking = SnipReducer.Reduce(done, new SnipEvent.Ask());
        Assert.Equal(SnipMode.Ask, asking.Job?.Mode);
        Assert.Equal(2, asking.Job?.Id);
    }

    [Fact]
    public void APickedColourOffersItsThreeForms()
    {
        var picking = SnipReducer.Reduce(Started(SnipMode.Colour), Key("Enter"));
        var done = SnipReducer.Reduce(picking, new SnipEvent.Done(1, new SnipResult.Picked(new SnipColour(255, 0, 0))));
        Assert.Equal("Picked #FF0000", SnipCard.Title(done));
        Assert.Equal("Copy hex", SnipCard.Actions(done)[0].Label);
        Assert.Equal(3, SnipCard.Actions(done).Count);
    }

    [Fact]
    public void ACopiedImageIsAToastAndAgainStartsOver()
    {
        var done = SnipReducer.Reduce(Working(), new SnipEvent.Done(1, new SnipResult.ImageCopied()));
        Assert.Equal("Image copied.", SnipCard.Toast(done));
        Assert.Empty(SnipCard.Actions(done));
        var again = SnipReducer.Reduce(done, new SnipEvent.Again());
        Assert.Equal(SnipPhase.Idle, again.Phase);
        Assert.Null(again.Rect);
        Assert.Null(again.Result);
    }

    [Fact]
    public void ASavedSnipNeverOverwrites()
    {
        var at = new DateTime(2026, 12, 6, 9, 5, 7, DateTimeKind.Local);
        Assert.Equal(Path.Combine("pics", "snip-20261206-090507.png"), SnipSave.PathFor("pics", at, _ => false));
        HashSet<string> taken = [Path.Combine("pics", "snip-20261206-090507.png"), Path.Combine("pics", "snip-20261206-090507-2.png")];
        Assert.Equal(Path.Combine("pics", "snip-20261206-090507-3.png"), SnipSave.PathFor("pics", at, taken.Contains));
    }
}
