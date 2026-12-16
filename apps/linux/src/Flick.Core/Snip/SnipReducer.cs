namespace Flick;

/// <summary>Where the overlay is: waiting for the capture, picking an area, working, then a result or an error.</summary>
internal enum SnipPhase
{
    /// <summary>No capture yet.</summary>
    Waiting,

    /// <summary>Captured; nothing chosen.</summary>
    Idle,

    /// <summary>A selection is being dragged or moved.</summary>
    Selecting,

    /// <summary>A job runs.</summary>
    Working,

    /// <summary>A job finished.</summary>
    Result,

    /// <summary>A job or the capture failed.</summary>
    Error,
}

/// <summary>What a finished job shows: a toast (<c>SnipResult</c> of <c>apps/desktop/src/snip/types.ts</c>).</summary>
internal abstract record SnipResult
{
    private SnipResult()
    {
    }

    /// <summary>Copy text copied <paramref name="Lines"/> lines.</summary>
    public sealed record Text(int Lines) : SnipResult;

    /// <summary>The screenshot was saved to <paramref name="Path"/>; <paramref name="ClipboardError"/> says why it was not copied, if it was not.</summary>
    public sealed record Shot(string Path, string? ClipboardError) : SnipResult;

    /// <summary>Copy colour copied <paramref name="Copied"/>, the colour <paramref name="Hex"/> in the chosen format.</summary>
    public sealed record Colour(string Hex, string Copied) : SnipResult;

    /// <summary>A recording started; the overlay closes at once and shows no card.</summary>
    public sealed record Record : SnipResult;

    /// <summary>An AI function's answer, shown next to its original on the card.</summary>
    public sealed record Ai(SnipAiResult Answer) : SnipResult;
}

/// <summary>What happens to a finished Recording to AI now.</summary>
internal enum VideoStage
{
    /// <summary>The file is being read.</summary>
    Reading,

    /// <summary>The request is on its way.</summary>
    Sending,
}

/// <summary>What the overlay opens with (<c>SnipSession</c>).</summary>
/// <param name="Fn">The function.</param>
/// <param name="Area">The area it starts with.</param>
/// <param name="ColourFormat">The text Copy colour writes.</param>
/// <param name="Screen">The overlay's size in logical pixels.</param>
/// <param name="Windows">Capturable windows, front first, clipped to the monitor; empty where there is no window list (Wayland).</param>
internal sealed record SnipSession(SnipFn Fn, SnipArea Area, string ColourFormat, SnipSize Screen, IReadOnlyList<SnipRect> Windows);

/// <summary>One piece of work for the shell: the reducer makes it, the overlay runs it.</summary>
/// <param name="Id">Counts jobs, so a late result of an old one is dropped.</param>
/// <param name="Fn">What to do.</param>
/// <param name="Rect">The area to take (a selection, a window's frame or the screen); null for colour.</param>
/// <param name="Point">The pixel, for colour.</param>
/// <param name="ColourFormat">The text Copy colour writes.</param>
/// <param name="Force">Send past a protected or unchecked warning (the error card's Send anyway).</param>
internal sealed record SnipJob(int Id, SnipFn Fn, SnipRect? Rect, SnipPoint? Point, string ColourFormat, bool Force = false);

/// <summary>The overlay's pure state (<c>apps/desktop/src/snip/reducer.ts</c>).</summary>
internal sealed record SnipState
{
    /// <summary>Counts captures.</summary>
    public int Epoch { get; init; }

    /// <summary>Where the overlay is.</summary>
    public SnipPhase Phase { get; init; } = SnipPhase.Waiting;

    /// <summary>The function.</summary>
    public SnipFn Fn { get; init; } = SnipFn.Shot;

    /// <summary>The area being picked.</summary>
    public SnipArea Area { get; init; }

    /// <summary>The text Copy colour writes.</summary>
    public string ColourFormat { get; init; } = "hex";

    /// <summary>The overlay's size in logical pixels.</summary>
    public SnipSize Screen { get; init; }

    /// <summary>Capturable windows, front first.</summary>
    public IReadOnlyList<SnipRect> Windows { get; init; } = [];

    /// <summary>Window area: the window under the pointer.</summary>
    public int? Hover { get; init; }

    /// <summary>The selection; null until a drag or a key makes one.</summary>
    public SnipRect? Rect { get; init; }

    /// <summary>Where the current drag started.</summary>
    public SnipPoint? Anchor { get; init; }

    /// <summary>Colour: the pixel under the pointer or the keyboard cursor.</summary>
    public SnipPoint? Point { get; init; }

    /// <summary>The job running or last run.</summary>
    public SnipJob? Job { get; init; }

    /// <summary>The finished job's result.</summary>
    public SnipResult? Result { get; init; }

    /// <summary>Why the job failed.</summary>
    public SnipError? Error { get; init; }

    /// <summary>Recording to AI: the recording its card is about.</summary>
    public RecordedFile? Video { get; init; }

    /// <summary>Recording to AI: what happens to it now; null once it is done.</summary>
    public VideoStage? Stage { get; init; }

    /// <summary>Esc or Close was pressed: the overlay hides once.</summary>
    public bool Closing { get; init; }

    /// <summary>True while an area or a pixel is being chosen.</summary>
    public bool Picking => Phase is SnipPhase.Idle or SnipPhase.Selecting;

    /// <summary>Whether a card is on screen: a toast, an error, or an AI card (shown while it works too).</summary>
    public bool ShowsCard => Phase is SnipPhase.Result or SnipPhase.Error || (Phase == SnipPhase.Working && (Fn is SnipFn.AiText or SnipFn.AiShot || Video is not null));
}

/// <summary>What the overlay feeds the reducer.</summary>
internal abstract record SnipEvent
{
    private SnipEvent()
    {
    }

    /// <summary>A capture is ready.</summary>
    public sealed record Start(SnipSession Session) : SnipEvent;

    /// <summary>Mouse pressed.</summary>
    public sealed record Down(SnipPoint At) : SnipEvent;

    /// <summary>Mouse moved.</summary>
    public sealed record Move(SnipPoint At) : SnipEvent;

    /// <summary>Mouse released.</summary>
    public sealed record Up : SnipEvent;

    /// <summary>A key press.</summary>
    public sealed record Key(KeyInput Input) : SnipEvent;

    /// <summary>Job <paramref name="Id"/> finished.</summary>
    public sealed record Done(int Id, SnipResult Result) : SnipEvent;

    /// <summary>A job failed, or (with no id) the capture did.</summary>
    public sealed record Fail(SnipError Error, int? Id) : SnipEvent;

    /// <summary>The error card's Snip again.</summary>
    public sealed record Again : SnipEvent;

    /// <summary>Runs the failed job again; <paramref name="Force"/> sends past a protected or unchecked warning.</summary>
    public sealed record Rerun(bool Force) : SnipEvent;

    /// <summary>The card's Close.</summary>
    public sealed record Close : SnipEvent;

    /// <summary>Recording to AI: <paramref name="File"/> is at <paramref name="Stage"/>.</summary>
    public sealed record Video(RecordedFile File, VideoStage Stage) : SnipEvent;

    /// <summary>Recording to AI: <paramref name="File"/> got <paramref name="Answer"/>, or <paramref name="Error"/>.</summary>
    public sealed record VideoDone(RecordedFile File, SnipAiResult? Answer, SnipError? Error) : SnipEvent;
}

/// <summary>
/// The snip overlay's reducer (as the Windows one): idle, selecting, working, then a toast or an error. Arrows move the selection 8 pixels,
/// 1 with Ctrl; Shift resizes; Tab switches between rectangle and window; Enter snips (a centred half-screen rectangle with no selection,
/// the window under the pointer, or the whole screen); Esc closes from every phase.
/// </summary>
internal static class SnipReducer
{
    /// <summary>The state after <paramref name="ev"/>.</summary>
    public static SnipState Reduce(SnipState s, SnipEvent ev)
    {
        switch (ev)
        {
            case SnipEvent.Start start:
                var session = start.Session;

                // Copy colour has no areas; without a window list (Wayland) a window area starts as a rectangle.
                var area = session.Fn == SnipFn.Colour || (session.Area == SnipArea.Window && session.Windows.Count == 0) ? SnipArea.Rectangle : session.Area;
                var next = new SnipState
                {
                    Epoch = s.Epoch + 1,
                    Phase = SnipPhase.Idle,
                    Fn = session.Fn,
                    Area = area,
                    ColourFormat = session.ColourFormat,
                    Screen = session.Screen,
                    Windows = session.Windows,
                    Point = session.Fn == SnipFn.Colour ? Middle(session.Screen) : null,
                };

                // Screenshot to AI of the whole screen sends at once; the overlay shows its answer.
                return session.Fn == SnipFn.AiShot && area == SnipArea.Screen ? OnScreen(next) : next;
            case SnipEvent.Down down:
                return Down(s, down.At);
            case SnipEvent.Move move:
                return Move(s, move.At);
            case SnipEvent.Up when s.Anchor is not null:
                return s.Rect is { } rect && SnipGeometry.IsUsable(rect) ? Work(s, rect) : s with { Phase = SnipPhase.Idle, Anchor = null, Rect = null };
            case SnipEvent.Key key:
                return OnKey(s, key.Input);
            case SnipEvent.Done done when s.Job?.Id == done.Id && s.Phase == SnipPhase.Working:
                // A recording has started: no card, the overlay closes at once.
                return s with { Phase = SnipPhase.Result, Result = done.Result, Closing = done.Result is SnipResult.Record };
            case SnipEvent.Fail fail:
                return fail.Error.Code == SnipError.Cancelled.Code || (fail.Id is { } id && id != s.Job?.Id)
                    ? s
                    : s with { Phase = SnipPhase.Error, Anchor = null, Error = fail.Error };
            case SnipEvent.Rerun rerun when s.Phase == SnipPhase.Error && s.Job is { } failed:
                return s with { Phase = SnipPhase.Working, Error = null, Result = null, Job = failed with { Id = failed.Id + 1, Force = rerun.Force || failed.Force } };
            case SnipEvent.Again:
                return s with { Phase = SnipPhase.Idle, Anchor = null, Rect = null, Hover = null, Result = null, Error = null };
            case SnipEvent.Close:
                return s with { Closing = true };
            case SnipEvent.Video video:
                return VideoCard(s, video.File) with { Phase = SnipPhase.Working, Stage = video.Stage };
            case SnipEvent.VideoDone done:
                // A card closed by the user stays closed.
                if (s.Closing && s.Video?.Path == done.File.Path)
                {
                    return s;
                }

                var card = VideoCard(s, done.File) with { Stage = null };
                return done.Answer is { } answer
                    ? card with { Phase = SnipPhase.Result, Result = new SnipResult.Ai(answer) }
                    : card with { Phase = SnipPhase.Error, Error = done.Error ?? SnipError.Unknown };
            default:
                return s;
        }
    }

    // The Recording to AI card for `file`: the current one, or a fresh card for a new recording.
    private static SnipState VideoCard(SnipState s, RecordedFile file) =>
        s.Video?.Path == file.Path ? s : new SnipState { Epoch = s.Epoch + 1, Fn = SnipFn.AiVideo, Screen = s.Screen, Video = file };

    private static SnipPoint Middle(SnipSize screen) => new(Math.Floor(screen.W / 2), Math.Floor(screen.H / 2));

    // Starts a job on `rect` (the area shown and taken), or on the colour point when `rect` is null.
    private static SnipState Work(SnipState s, SnipRect? rect) => s with
    {
        Phase = SnipPhase.Working,
        Anchor = null,
        Rect = rect,
        Result = null,
        Error = null,
        Job = new SnipJob((s.Job?.Id ?? 0) + 1, s.Fn, rect, rect is null ? s.Point : null, s.ColourFormat),
    };

    private static SnipState OnWindow(SnipState s, int i) => i < s.Windows.Count ? Work(s, s.Windows[i]) : s;

    private static SnipState OnScreen(SnipState s) => Work(s, new SnipRect(0, 0, s.Screen.W, s.Screen.H));

    private static SnipState OnPoint(SnipState s, SnipPoint point) => Work(s with { Point = point }, null);

    private static SnipState Down(SnipState s, SnipPoint p)
    {
        if (!s.Picking)
        {
            return s;
        }

        if (s.Fn == SnipFn.Colour)
        {
            return OnPoint(s, SnipGeometry.ClampPoint(p, s.Screen));
        }

        return s.Area switch
        {
            SnipArea.Screen => OnScreen(s),
            SnipArea.Window => SnipGeometry.WindowAt(s.Windows, p) is { } i ? OnWindow(s, i) : s,
            _ => s with { Phase = SnipPhase.Selecting, Anchor = p, Rect = null },
        };
    }

    private static SnipState Move(SnipState s, SnipPoint p)
    {
        if (s.Anchor is { } anchor)
        {
            return s with { Rect = SnipGeometry.RectBetween(anchor, p, s.Screen) };
        }

        if (!s.Picking)
        {
            return s;
        }

        if (s.Fn == SnipFn.Colour)
        {
            return s with { Point = SnipGeometry.ClampPoint(p, s.Screen) };
        }

        return s.Area == SnipArea.Window ? s with { Hover = SnipGeometry.WindowAt(s.Windows, p) } : s;
    }

    private static SnipState OnKey(SnipState s, KeyInput k)
    {
        if (k.Key == "Esc")
        {
            return s with { Closing = true };
        }

        if (!s.Picking)
        {
            return s;
        }

        if (k.Key == "Tab")
        {
            // Rectangle and window take turns; colour has no areas, and without a window list there is only the rectangle.
            return s.Fn == SnipFn.Colour || s.Windows.Count == 0
                ? s
                : s with { Phase = SnipPhase.Idle, Area = s.Area == SnipArea.Window ? SnipArea.Rectangle : SnipArea.Window, Rect = null, Anchor = null, Hover = null };
        }

        if (k.Key == "Enter")
        {
            if (s.Fn == SnipFn.Colour)
            {
                return OnPoint(s, s.Point ?? Middle(s.Screen));
            }

            return s.Area switch
            {
                SnipArea.Screen => OnScreen(s),
                SnipArea.Window => s.Hover is { } hover ? OnWindow(s, hover) : s,
                _ => Work(s, s.Rect ?? SnipGeometry.Centred(s.Screen)),
            };
        }

        (double X, double Y)? arrow = k.Key switch
        {
            "Left" => (-1, 0),
            "Right" => (1, 0),
            "Up" => (0, -1),
            "Down" => (0, 1),
            _ => null,
        };
        if (arrow is not { } direction || s.Area != SnipArea.Rectangle)
        {
            return s;
        }

        var step = k.Ctrl ? SnipGeometry.StepFine : SnipGeometry.Step;
        var (dx, dy) = (direction.X * step, direction.Y * step);
        if (s.Fn == SnipFn.Colour)
        {
            var p = s.Point ?? Middle(s.Screen);
            return s with { Point = SnipGeometry.ClampPoint(new SnipPoint(p.X + dx, p.Y + dy), s.Screen) };
        }

        var area = s.Rect ?? SnipGeometry.Centred(s.Screen);
        return s with
        {
            Rect = k.Shift ? SnipGeometry.Resized(area, dx, dy, s.Screen) : SnipGeometry.Moved(area, dx, dy, s.Screen),
            Phase = SnipPhase.Selecting,
            Anchor = null,
        };
    }
}

/// <summary>An action on a card; the first is Enter's.</summary>
internal abstract record SnipCardAction
{
    private SnipCardAction()
    {
    }

    /// <summary>The button's name.</summary>
    public abstract string Label { get; }

    /// <summary>An error's fix.</summary>
    public sealed record FixIt(SnipFix Fix) : SnipCardAction
    {
        /// <inheritdoc />
        public override string Label => SnipError.FixLabel(Fix);
    }

    /// <summary>Copy an AI answer.</summary>
    public sealed record CopyResult : SnipCardAction
    {
        /// <inheritdoc />
        public override string Label => "Copy result";
    }

    /// <summary>Stop sending a recording and close its card; the file stays saved.</summary>
    public sealed record Cancel : SnipCardAction
    {
        /// <inheritdoc />
        public override string Label => "Cancel";
    }

    /// <summary>Close the card.</summary>
    public sealed record Dismiss : SnipCardAction
    {
        /// <inheritdoc />
        public override string Label => "Close";
    }
}

/// <summary>What the overlay's hint line and card say (<c>copy.ts</c>).</summary>
internal static class SnipCard
{
    /// <summary>The hint line while picking: what the pointer and keys do for this function and area (<c>hintFor</c>).</summary>
    public static string Hint(SnipFn fn, SnipArea area, bool windows) => (fn, area) switch
    {
        (SnipFn.Colour, _) => "Move to a pixel · Click or Enter copies its colour · Arrows nudge · Esc cancels",
        (SnipFn.Record or SnipFn.AiVideo, SnipArea.Window) => "Recording starts when you choose the area · Point at a window · Click or Enter records it · Tab: rectangle · Esc cancels",
        (SnipFn.Record or SnipFn.AiVideo, _) =>
            "Recording starts when you choose the area · Drag to select · Enter records" + (windows ? " · Tab: window" : string.Empty) + " · Esc cancels",
        (_, SnipArea.Window) => "Point at a window · Click or Enter snips it · Tab: rectangle · Esc cancels",
        (_, SnipArea.Screen) => "Enter snips the whole screen · Esc cancels",
        _ => "Drag to select · Arrows move · Shift+Arrows resize · Enter snips" + (windows ? " · Tab: window" : string.Empty) + " · Esc cancels",
    };

    /// <summary>What a finished snip's toast says (<c>toastText</c>).</summary>
    public static string Toast(SnipResult result) => result switch
    {
        SnipResult.Text { Lines: 1 } => "Copied 1 line.",
        SnipResult.Text text => "Copied " + text.Lines.ToString(System.Globalization.CultureInfo.InvariantCulture) + " lines.",
        SnipResult.Shot { ClipboardError: { } why } shot => "Screenshot saved: " + Path.GetFileName(shot.Path) + ". Not copied: " + why + ".",
        SnipResult.Shot shot => "Screenshot copied and saved: " + Path.GetFileName(shot.Path),
        SnipResult.Colour colour => "Copied " + colour.Copied,
        SnipResult.Record => "Recording started.",
        SnipResult.Ai => "Answer ready.",
        _ => string.Empty,
    };

    /// <summary>The card's actions; the first is Enter's. An answer's is Copy result.</summary>
    public static IReadOnlyList<SnipCardAction> Actions(SnipState s) => s switch
    {
        { Error.Fix: { } fix } => [new SnipCardAction.FixIt(fix), new SnipCardAction.Dismiss()],
        { Result: SnipResult.Ai } => [new SnipCardAction.CopyResult(), new SnipCardAction.Dismiss()],
        { Phase: SnipPhase.Working, Video: not null } => [new SnipCardAction.Cancel()],
        _ => [new SnipCardAction.Dismiss()],
    };

    /// <summary>The card's heading: the error's, the AI function's name, or none for a toast.</summary>
    public static string? Title(SnipState s) => s.Error is not null ? "Snip did not finish" : IsAi(s) ? s.Fn.Label() : null;

    /// <summary>Whether the card is an AI card: the original next to the answer, shown while the model works too.</summary>
    public static bool IsAi(SnipState s) => s.Error is null && (s.Result is SnipResult.Ai || (s.Phase == SnipPhase.Working && s.ShowsCard));

    /// <summary>What the Original column says while the model works.</summary>
    public static string Doing(SnipFn fn) => fn == SnipFn.AiShot ? "Sending the image…" : "Reading the text…";

    /// <summary>What the Result column says while the model works: a recording is read, then sent, then waits like the others.</summary>
    public static string Waiting(VideoStage? stage) => stage switch
    {
        VideoStage.Reading => "Reading the recording…",
        VideoStage.Sending => "Sending the recording to your model…",
        _ => "Waiting for the answer…",
    };

    /// <summary>The card's text.</summary>
    public static string Body(SnipState s) => s.Error is { } error ? error.Message : s.Result is { } result ? Toast(result) : string.Empty;
}
