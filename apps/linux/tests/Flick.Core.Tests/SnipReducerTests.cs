namespace Flick;

/// <summary><c>apps/desktop/src/snip/reducer.test.ts</c>, for Linux: Ctrl is the fine step.</summary>
public class SnipReducerTests
{
    private static readonly SnipSize Screen = new(1000, 600);
    private static readonly SnipRect Front = new(100, 100, 300, 200);
    private static readonly SnipRect Back = new(0, 0, 800, 500);

    private static SnipState Run(SnipState s, params SnipEvent[] events) => events.Aggregate(s, SnipReducer.Reduce);

    private static SnipEvent.Key Key(string name, bool ctrl = false, bool shift = false) => new(new KeyInput(name, ctrl, false, shift));

    private static SnipState Started(SnipFn fn = SnipFn.Shot, SnipArea area = SnipArea.Rectangle, params SnipRect[] windows) =>
        SnipReducer.Reduce(new SnipState(), new SnipEvent.Start(new SnipSession(fn, area, "hex", Screen, windows)));

    private static SnipState Dragged() => Run(Started(), new SnipEvent.Down(new SnipPoint(100, 100)), new SnipEvent.Move(new SnipPoint(300, 250)));

    private static SnipState Working() => SnipReducer.Reduce(Started(), Key("Enter"));

    [Fact]
    public void StartsIdleOnTheSessionsFunctionAreaAndSize()
    {
        var s = Started(SnipFn.Text, SnipArea.Window, Front);
        Assert.Equal(SnipPhase.Idle, s.Phase);
        Assert.Equal(SnipFn.Text, s.Fn);
        Assert.Equal(SnipArea.Window, s.Area);
        Assert.Equal(Screen, s.Screen);
        Assert.Null(s.Rect);
        Assert.Equal(1, s.Epoch);
    }

    [Fact]
    public void AWindowAreaWithNoWindowListAndColourStartAsARectangle()
    {
        Assert.Equal(SnipArea.Rectangle, Started(SnipFn.Shot, SnipArea.Window).Area);
        Assert.Equal(SnipArea.Rectangle, Started(SnipFn.Colour, SnipArea.Screen).Area);
    }

    [Fact]
    public void DragsASelectionAndWorksOnRelease()
    {
        var s = Dragged();
        Assert.Equal(SnipPhase.Selecting, s.Phase);
        Assert.Equal(new SnipRect(100, 100, 200, 150), s.Rect);
        var released = SnipReducer.Reduce(s, new SnipEvent.Up());
        Assert.Equal(SnipPhase.Working, released.Phase);
        Assert.Equal(new SnipJob(1, SnipFn.Shot, s.Rect, null, "hex"), released.Job);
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
        Assert.Equal(149, SnipReducer.Reduce(Started(), Key("Up", ctrl: true)).Rect?.Y);
        var grown = Run(Started(), [.. Enumerable.Repeat<SnipEvent>(Key("Right", shift: true), 80)]);
        Assert.Equal(750, grown.Rect?.W);
        var moved = Run(Started(), [.. Enumerable.Repeat<SnipEvent>(Key("Left"), 200)]);
        Assert.Equal(0, moved.Rect?.X);
        Assert.Equal(500, moved.Rect?.W);
    }

    [Fact]
    public void TabSwitchesRectangleAndWindowOnlyWithAWindowList()
    {
        var s = Started(SnipFn.Shot, SnipArea.Rectangle, Front);
        Assert.Equal(SnipArea.Window, SnipReducer.Reduce(s, Key("Tab")).Area);
        Assert.Equal(SnipArea.Rectangle, Run(s, Key("Tab"), Key("Tab")).Area);
        Assert.Equal(SnipArea.Rectangle, SnipReducer.Reduce(Started(), Key("Tab")).Area);
        Assert.Equal(SnipArea.Rectangle, SnipReducer.Reduce(Started(SnipFn.Colour, SnipArea.Rectangle, Front), Key("Tab")).Area);
    }

    [Fact]
    public void AWindowAreaSnipsTheWindowUnderThePointer()
    {
        var s = Started(SnipFn.Shot, SnipArea.Window, Front, Back);
        var hovering = SnipReducer.Reduce(s, new SnipEvent.Move(new SnipPoint(150, 150)));
        Assert.Equal(0, hovering.Hover);
        Assert.Equal(Front, SnipReducer.Reduce(hovering, Key("Enter")).Job?.Rect);
        Assert.Equal(Back, SnipReducer.Reduce(s, new SnipEvent.Down(new SnipPoint(600, 400))).Job?.Rect);
        Assert.Null(SnipReducer.Reduce(s, new SnipEvent.Down(new SnipPoint(900, 550))).Job);
        Assert.Null(SnipReducer.Reduce(s, Key("Enter")).Job);
    }

    [Fact]
    public void AScreenAreaSnipsTheWholeScreen() =>
        Assert.Equal(new SnipRect(0, 0, 1000, 600), SnipReducer.Reduce(Started(SnipFn.Shot, SnipArea.Screen), Key("Enter")).Job?.Rect);

    [Fact]
    public void PicksAColourByHoverArrowsEnterOrClick()
    {
        var s = Started(SnipFn.Colour);
        Assert.Equal(new SnipPoint(500, 300), s.Point);
        Assert.Equal(new SnipPoint(20, 30), SnipReducer.Reduce(s, new SnipEvent.Move(new SnipPoint(20, 30))).Point);
        Assert.Equal(new SnipPoint(492, 300), SnipReducer.Reduce(s, Key("Left")).Point);
        Assert.Equal(new SnipPoint(499, 300), SnipReducer.Reduce(s, Key("Left", ctrl: true)).Point);
        Assert.Equal(new SnipPoint(999, 0), SnipReducer.Reduce(s, new SnipEvent.Move(new SnipPoint(5000, -3))).Point);
        var enter = SnipReducer.Reduce(s, Key("Enter"));
        Assert.Equal(new SnipJob(1, SnipFn.Colour, null, s.Point, "hex"), enter.Job);
        Assert.Equal(new SnipPoint(7, 8), SnipReducer.Reduce(s, new SnipEvent.Down(new SnipPoint(7, 8))).Job?.Point);
    }

    [Fact]
    public void TakesAResultOnlyForTheCurrentJob()
    {
        var working = Working();
        Assert.Equal(SnipPhase.Working, SnipReducer.Reduce(working, new SnipEvent.Done(9, new SnipResult.Text(1))).Phase);
        var taken = SnipReducer.Reduce(working, new SnipEvent.Done(1, new SnipResult.Text(2)));
        Assert.Equal(SnipPhase.Result, taken.Phase);
        Assert.True(taken.ShowsCard);
        Assert.Equal("Copied 2 lines.", SnipCard.Body(taken));
        Assert.Null(SnipCard.Title(taken));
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
    public void AFailureShowsItsFixAndAgainStartsOver()
    {
        var working = Working();
        var failed = SnipReducer.Reduce(working, new SnipEvent.Fail(SnipError.NoText, 1));
        Assert.Equal(SnipPhase.Error, failed.Phase);
        SnipCardAction[] actions = [new SnipCardAction.FixIt(SnipFix.Again), new SnipCardAction.Dismiss()];
        Assert.Equal(actions, SnipCard.Actions(failed));
        Assert.Equal("Snip did not finish", SnipCard.Title(failed));
        var again = SnipReducer.Reduce(failed, new SnipEvent.Again());
        Assert.Equal(SnipPhase.Idle, again.Phase);
        Assert.Null(again.Rect);
        Assert.Null(again.Error);
        Assert.Equal(working, SnipReducer.Reduce(working, new SnipEvent.Fail(SnipError.Cancelled, 1)));
        Assert.Equal(working, SnipReducer.Reduce(working, new SnipEvent.Fail(SnipError.Offline, 7)));
    }

    [Fact]
    public void ToastsSayWhatWasCopiedOrSaved()
    {
        Assert.Equal("Copied 1 line.", SnipCard.Toast(new SnipResult.Text(1)));
        Assert.Equal("Screenshot copied and saved: shot-1.png", SnipCard.Toast(new SnipResult.Shot("/home/a/Pictures/shot-1.png", null)));
        Assert.Equal("Screenshot saved: shot-1.png. Not copied: no xclip.", SnipCard.Toast(new SnipResult.Shot("/p/shot-1.png", "no xclip")));
        Assert.Equal("Copied rgb(1, 2, 3)", SnipCard.Toast(new SnipResult.Colour("#010203", "rgb(1, 2, 3)")));
        SnipCardAction[] close = [new SnipCardAction.Dismiss()];
        Assert.Equal(close, SnipCard.Actions(SnipReducer.Reduce(Working(), new SnipEvent.Done(1, new SnipResult.Text(1)))));
    }

    [Fact]
    public void HintsFollowTheFunctionAndArea()
    {
        Assert.Contains("copies its colour", SnipCard.Hint(SnipFn.Colour, SnipArea.Rectangle, true), StringComparison.Ordinal);
        Assert.Contains("Tab: window", SnipCard.Hint(SnipFn.Shot, SnipArea.Rectangle, true), StringComparison.Ordinal);
        Assert.DoesNotContain("Tab", SnipCard.Hint(SnipFn.Shot, SnipArea.Rectangle, false), StringComparison.Ordinal);
        Assert.Contains("Point at a window", SnipCard.Hint(SnipFn.Text, SnipArea.Window, true), StringComparison.Ordinal);
        Assert.StartsWith("Recording starts when you choose the area · Drag to select · Enter records · Tab: window", SnipCard.Hint(SnipFn.Record, SnipArea.Rectangle, true), StringComparison.Ordinal);
        Assert.Contains("Click or Enter records it", SnipCard.Hint(SnipFn.AiVideo, SnipArea.Window, true), StringComparison.Ordinal);
    }

    [Fact]
    public void RecordTakesARectangleAWindowOrTheScreen()
    {
        var dragged = Run(Started(SnipFn.Record), new SnipEvent.Down(new SnipPoint(100, 100)), new SnipEvent.Move(new SnipPoint(300, 250)), new SnipEvent.Up());
        Assert.Equal(new SnipJob(1, SnipFn.Record, new SnipRect(100, 100, 200, 150), null, "hex"), dragged.Job);
        Assert.Equal(Front, SnipReducer.Reduce(Started(SnipFn.Record, SnipArea.Window, Front), new SnipEvent.Down(new SnipPoint(150, 150))).Job?.Rect);
        Assert.Equal(new SnipRect(0, 0, 1000, 600), SnipReducer.Reduce(Started(SnipFn.AiVideo, SnipArea.Screen), Key("Enter")).Job?.Rect);
    }

    [Fact]
    public void AStartedRecordingClosesTheOverlayAndAStartErrorShowsItsCard()
    {
        var working = SnipReducer.Reduce(Started(SnipFn.Record), Key("Enter"));
        var started = SnipReducer.Reduce(working, new SnipEvent.Done(1, new SnipResult.Record()));
        Assert.True(started.Closing);
        Assert.Equal("Recording started.", SnipCard.Toast(new SnipResult.Record()));

        var refused = SnipReducer.Reduce(working, new SnipEvent.Fail(new SnipError(RecordError.NoAudioDevice.Code, RecordError.NoAudioDevice.Message), 1));
        Assert.False(refused.Closing);
        Assert.Equal(SnipPhase.Error, refused.Phase);
        Assert.Equal("No microphone found.", SnipCard.Body(refused));
    }

    [Fact]
    public void AnAiCardShowsWhileItWorksAndScreenshotToAiOfTheScreenSendsAtOnce()
    {
        Assert.True(SnipReducer.Reduce(Started(SnipFn.AiText), Key("Enter")).ShowsCard);
        Assert.False(Working().ShowsCard);
        var screen = Started(SnipFn.AiShot, SnipArea.Screen);
        Assert.Equal(SnipPhase.Working, screen.Phase);
        Assert.Equal(new SnipJob(1, SnipFn.AiShot, new SnipRect(0, 0, 1000, 600), null, "hex"), screen.Job);
        Assert.Equal(SnipPhase.Idle, Started(SnipFn.Shot, SnipArea.Screen).Phase);
    }

    [Fact]
    public void SendAnywayRerunsTheFailedJobWithForce()
    {
        var working = SnipReducer.Reduce(Started(SnipFn.AiShot), Key("Enter"));
        var gated = SnipReducer.Reduce(working, new SnipEvent.Fail(SnipAi.Unchecked, 1));
        SnipCardAction[] actions = [new SnipCardAction.FixIt(SnipFix.Force), new SnipCardAction.Dismiss()];
        Assert.Equal(actions, SnipCard.Actions(gated));
        Assert.Equal("Send anyway", actions[0].Label);

        var forced = SnipReducer.Reduce(gated, new SnipEvent.Rerun(Force: true));
        Assert.Equal(SnipPhase.Working, forced.Phase);
        Assert.Null(forced.Error);
        Assert.Equal(working.Job! with { Id = 2, Force = true }, forced.Job);

        // A retry keeps an earlier force; a rerun outside the error phase does nothing.
        var again = Run(forced, new SnipEvent.Fail(SnipError.Offline, 2), new SnipEvent.Rerun(Force: false));
        Assert.Equal((3, true), (again.Job?.Id ?? 0, again.Job?.Force ?? false));
        Assert.Equal(working, SnipReducer.Reduce(working, new SnipEvent.Rerun(Force: true)));
    }

    [Fact]
    public void AnAnswerStaysOnItsCard()
    {
        var answer = new SnipAiResult("Hallo", null, "Hello", "openai", "m", true);
        var done = SnipReducer.Reduce(SnipReducer.Reduce(Started(SnipFn.AiText), Key("Enter")), new SnipEvent.Done(1, new SnipResult.Ai(answer)));
        Assert.Equal(SnipPhase.Result, done.Phase);
        Assert.False(done.Closing);
        Assert.Equal(new SnipResult.Ai(answer), done.Result);
        Assert.Equal("Answer ready.", SnipCard.Toast(done.Result!));
    }

    [Fact]
    public void TheAiCardNamesItsFunctionAndCopiesTheAnswerOnEnter()
    {
        var working = SnipReducer.Reduce(Started(SnipFn.AiShot), Key("Enter"));
        Assert.True(SnipCard.IsAi(working));
        Assert.Equal("Screenshot to AI", SnipCard.Title(working));
        Assert.Equal("Sending the image…", SnipCard.Doing(SnipFn.AiShot));
        Assert.Equal("Reading the text…", SnipCard.Doing(SnipFn.AiText));

        var answer = new SnipAiResult(string.Empty, [1, 2], "Hello", "openai", "m", true);
        var done = SnipReducer.Reduce(working, new SnipEvent.Done(1, new SnipResult.Ai(answer)));
        SnipCardAction[] actions = [new SnipCardAction.CopyResult(), new SnipCardAction.Dismiss()];
        Assert.Equal(actions, SnipCard.Actions(done));
        Assert.Equal("Copy result", actions[0].Label);

        var failed = SnipReducer.Reduce(working, new SnipEvent.Fail(SnipError.NoModel("images"), 1));
        Assert.False(SnipCard.IsAi(failed));
        Assert.Equal("Snip did not finish", SnipCard.Title(failed));
        Assert.Equal("Open Models", SnipCard.Actions(failed)[0].Label);
        Assert.False(SnipCard.IsAi(Working()));
        Assert.Null(SnipCard.Title(SnipReducer.Reduce(Working(), new SnipEvent.Done(1, new SnipResult.Text(1)))));
    }

    [Fact]
    public void TheRecordingToAiCardIsReadSentThenAnsweredAndCancelStopsIt()
    {
        var file = new RecordedFile("rec-1.mp4", "/v/rec-1.mp4", 2_400_000, 65_400);
        var reading = SnipReducer.Reduce(new SnipState(), new SnipEvent.Video(file, VideoStage.Reading));
        Assert.Equal((SnipFn.AiVideo, SnipPhase.Working, VideoStage.Reading), (reading.Fn, reading.Phase, reading.Stage ?? VideoStage.Sending));
        Assert.True(reading.ShowsCard);
        Assert.True(SnipCard.IsAi(reading));
        Assert.Equal("Recording to AI", SnipCard.Title(reading));
        Assert.Equal("Reading the recording…", SnipCard.Waiting(reading.Stage));
        SnipCardAction[] cancel = [new SnipCardAction.Cancel()];
        Assert.Equal(cancel, SnipCard.Actions(reading));

        var sending = SnipReducer.Reduce(reading, new SnipEvent.Video(file, VideoStage.Sending));
        Assert.Equal(reading.Epoch, sending.Epoch);
        Assert.Equal("Sending the recording to your model…", SnipCard.Waiting(sending.Stage));

        var answer = new SnipAiResult(string.Empty, null, "A cat.", "gemini", "flash", true);
        var done = SnipReducer.Reduce(sending, new SnipEvent.VideoDone(file, answer, null));
        Assert.Equal((SnipPhase.Result, (VideoStage?)null), (done.Phase, done.Stage));
        Assert.Equal(new SnipResult.Ai(answer), done.Result);

        var tooBig = SnipReducer.Reduce(sending, new SnipEvent.VideoDone(file, null, SnipAi.TooLarge(file.Path)));
        Assert.Equal("too_large", tooBig.Error?.Code);

        // A card the user closed stays closed when the answer arrives.
        var closed = SnipReducer.Reduce(sending, new SnipEvent.Close());
        Assert.Equal(closed, SnipReducer.Reduce(closed, new SnipEvent.VideoDone(file, answer, null)));
    }
}
