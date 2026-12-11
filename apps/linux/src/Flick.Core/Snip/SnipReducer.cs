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

/// <summary>What a finished job shows.</summary>
internal abstract record SnipResult
{
    private SnipResult()
    {
    }

    /// <summary>The image was copied.</summary>
    public sealed record ImageCopied : SnipResult;

    /// <summary>The snip goes to Ask with this image; the overlay closes.</summary>
    public sealed record Asked(PngImage Image) : SnipResult;

    /// <summary>A translation.</summary>
    public sealed record Translated(SnipTranslated Value) : SnipResult;

    /// <summary>A picked colour (its hex is on the clipboard).</summary>
    public sealed record Picked(SnipColour Colour) : SnipResult;
}

/// <summary>One piece of work for the shell: the reducer makes it, the overlay runs it.</summary>
/// <param name="Id">Counts jobs, so a late result of an old one is dropped.</param>
/// <param name="Mode">What to do.</param>
/// <param name="Rect">The selection, for every mode but colour.</param>
/// <param name="Point">The pixel, in colour mode.</param>
/// <param name="Force">Skip the protected-video stop ("Send anyway").</param>
internal sealed record SnipJob(int Id, SnipMode Mode, SnipRect? Rect, SnipPoint? Point, bool Force);

/// <summary>The overlay's pure state (<c>apps/desktop/src/snip/reducer.ts</c>).</summary>
internal sealed record SnipState
{
    /// <summary>Counts captures.</summary>
    public int Epoch { get; init; }

    /// <summary>Where the overlay is.</summary>
    public SnipPhase Phase { get; init; } = SnipPhase.Waiting;

    /// <summary>The chosen mode.</summary>
    public SnipMode Mode { get; init; } = SnipMode.Translate;

    /// <summary>The overlay's size in logical pixels.</summary>
    public SnipSize Screen { get; init; }

    /// <summary>The selection; null until a drag or a key makes one.</summary>
    public SnipRect? Rect { get; init; }

    /// <summary>Where the current drag started.</summary>
    public SnipPoint? Anchor { get; init; }

    /// <summary>Colour mode: the pixel under the pointer or the keyboard cursor.</summary>
    public SnipPoint? Point { get; init; }

    /// <summary>The job running or last run.</summary>
    public SnipJob? Job { get; init; }

    /// <summary>The finished job's result.</summary>
    public SnipResult? Result { get; init; }

    /// <summary>Why the job failed.</summary>
    public SnipError? Error { get; init; }

    /// <summary>Esc or Close was pressed: the overlay hides once.</summary>
    public bool Closing { get; init; }

    /// <summary>True while an area or a pixel is being chosen.</summary>
    public bool Picking => Phase is SnipPhase.Idle or SnipPhase.Selecting;

    /// <summary>Whether a card (skeleton, result, toast or error) is on screen; Ask closes the overlay instead.</summary>
    public bool ShowsCard => Phase switch
    {
        SnipPhase.Error => true,
        SnipPhase.Result => Result is not SnipResult.Asked,
        SnipPhase.Working => Job?.Mode == SnipMode.Translate,
        _ => false,
    };
}

/// <summary>What the overlay feeds the reducer.</summary>
internal abstract record SnipEvent
{
    private SnipEvent()
    {
    }

    /// <summary>A capture of <paramref name="Screen"/> logical pixels is ready.</summary>
    public sealed record Start(SnipMode Mode, SnipSize Screen) : SnipEvent;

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

    /// <summary>The error card's Try again or Send anyway.</summary>
    public sealed record Retry(bool Force) : SnipEvent;

    /// <summary>The card's Ask about this.</summary>
    public sealed record Ask : SnipEvent;

    /// <summary>The card's Snip again.</summary>
    public sealed record Again : SnipEvent;

    /// <summary>The card's Close.</summary>
    public sealed record Close : SnipEvent;
}

/// <summary>
/// The snip overlay's reducer (as the Windows and Mac ones): idle, selecting, working, then result or error. Arrows move the selection 8
/// pixels, 1 with Ctrl; Shift resizes; Tab changes mode; Enter snips (a centred half-screen rectangle with no selection); Esc closes from
/// every phase.
/// </summary>
internal static class SnipReducer
{
    /// <summary>The state after <paramref name="ev"/>.</summary>
    public static SnipState Reduce(SnipState s, SnipEvent ev)
    {
        switch (ev)
        {
            case SnipEvent.Start start:
                return new SnipState
                {
                    Epoch = s.Epoch + 1,
                    Phase = SnipPhase.Idle,
                    Mode = start.Mode,
                    Screen = start.Screen,
                    Point = start.Mode == SnipMode.Colour ? Middle(start.Screen) : null,
                };
            case SnipEvent.Down down when s.Picking:
                return s.Mode == SnipMode.Colour
                    ? Work(s with { Point = SnipGeometry.ClampPoint(down.At, s.Screen) })
                    : s with { Phase = SnipPhase.Selecting, Anchor = down.At, Rect = null };
            case SnipEvent.Move move:
                if (s.Anchor is { } anchor)
                {
                    return s with { Rect = SnipGeometry.RectBetween(anchor, move.At, s.Screen) };
                }

                return s.Mode == SnipMode.Colour && s.Picking ? s with { Point = SnipGeometry.ClampPoint(move.At, s.Screen) } : s;
            case SnipEvent.Up when s.Anchor is not null:
                return s.Rect is { } rect && SnipGeometry.IsUsable(rect) ? Work(s) : s with { Phase = SnipPhase.Idle, Anchor = null, Rect = null };
            case SnipEvent.Key key:
                return OnKey(s, key.Input);
            case SnipEvent.Done done when s.Job?.Id == done.Id && s.Phase == SnipPhase.Working:
                // Ask hands the snip to the bar, so the overlay closes.
                return s with { Phase = SnipPhase.Result, Result = done.Result, Closing = done.Result is SnipResult.Asked };
            case SnipEvent.Fail fail:
                return fail.Error.Code == SnipError.Cancelled.Code || (fail.Id is { } id && id != s.Job?.Id)
                    ? s
                    : s with { Phase = SnipPhase.Error, Anchor = null, Error = fail.Error };
            case SnipEvent.Retry retry when s.Phase == SnipPhase.Error && s.Job is { } job:
                return Work(s, job.Mode, retry.Force);
            case SnipEvent.Ask when s.Phase == SnipPhase.Result && s.Rect is not null:
                return Work(s, SnipMode.Ask);
            case SnipEvent.Again:
                return s with { Phase = SnipPhase.Idle, Anchor = null, Rect = null, Result = null, Error = null };
            case SnipEvent.Close:
                return s with { Closing = true };
            default:
                return s;
        }
    }

    private static SnipPoint Middle(SnipSize screen) => new(Math.Floor(screen.W / 2), Math.Floor(screen.H / 2));

    // Starts a job from the current selection or colour point.
    private static SnipState Work(SnipState s, SnipMode? mode = null, bool force = false) => s with
    {
        Phase = SnipPhase.Working,
        Anchor = null,
        Result = null,
        Error = null,
        Job = new SnipJob((s.Job?.Id ?? 0) + 1, mode ?? s.Mode, s.Rect, s.Point, force),
    };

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
            var mode = s.Mode.Cycled(k.Shift);
            return s with { Mode = mode, Point = mode == SnipMode.Colour ? s.Point ?? Middle(s.Screen) : s.Point };
        }

        if (k.Key == "Enter")
        {
            return Work(s.Mode == SnipMode.Colour ? s with { Point = s.Point ?? Middle(s.Screen) } : s with { Rect = s.Rect ?? SnipGeometry.Centred(s.Screen) });
        }

        (double X, double Y)? arrow = k.Key switch
        {
            "Left" => (-1, 0),
            "Right" => (1, 0),
            "Up" => (0, -1),
            "Down" => (0, 1),
            _ => null,
        };
        if (arrow is not { } direction)
        {
            return s;
        }

        var step = k.Ctrl ? SnipGeometry.StepFine : SnipGeometry.Step;
        var (dx, dy) = (direction.X * step, direction.Y * step);
        if (s.Mode == SnipMode.Colour)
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

    /// <summary>Copy this text.</summary>
    public sealed record Copy(string Name, string Text) : SnipCardAction
    {
        /// <inheritdoc />
        public override string Label => Name;
    }

    /// <summary>Copy the selected pixels.</summary>
    public sealed record CopyImage : SnipCardAction
    {
        /// <inheritdoc />
        public override string Label => "Copy image";
    }

    /// <summary>Save the selected pixels as a PNG.</summary>
    public sealed record SavePng : SnipCardAction
    {
        /// <inheritdoc />
        public override string Label => "Save PNG";
    }

    /// <summary>Ask about the snip.</summary>
    public sealed record AskAbout : SnipCardAction
    {
        /// <inheritdoc />
        public override string Label => "Ask about this";
    }

    /// <summary>An error's fix.</summary>
    public sealed record FixIt(SnipFix Fix) : SnipCardAction
    {
        /// <inheritdoc />
        public override string Label => SnipError.FixLabel(Fix);
    }
}

/// <summary>What the result card shows (<c>ResultCard.tsx</c>): its title, the toast line and its actions. Linux wording, no Copy text.</summary>
internal static class SnipCard
{
    /// <summary>The hint while choosing an area.</summary>
    public const string AreaHint = "Drag to select · Arrows move · Shift+Arrows resize · Enter snips · Tab changes mode · Esc cancels";

    /// <summary>The hint while choosing a pixel.</summary>
    public const string ColourHint = "Move to a pixel · Click or Enter copies its colour · Arrows nudge · Tab changes mode · Esc cancels";

    /// <summary>The status line while a translation runs.</summary>
    public const string Translating = "Translating…";

    /// <summary>Where the original goes when the model gave no transcription.</summary>
    public const string ReadFromImage = "Read from the image.";

    /// <summary>The card's actions; the first is Enter's.</summary>
    public static IReadOnlyList<SnipCardAction> Actions(SnipState s)
    {
        if (s.Error is { } error)
        {
            return error.Fix is { } fix ? [new SnipCardAction.FixIt(fix)] : [];
        }

        return s.Result switch
        {
            SnipResult.Picked picked =>
            [
                new SnipCardAction.Copy("Copy hex", picked.Colour.Hex),
                new SnipCardAction.Copy("Copy rgb", picked.Colour.RgbText),
                new SnipCardAction.Copy("Copy oklch", picked.Colour.OklchText),
            ],
            SnipResult.Translated t when s.Rect is not null =>
            [
                new SnipCardAction.Copy("Copy natural", t.Value.Conversational),
                new SnipCardAction.Copy("Copy literal", t.Value.Strict),
                new SnipCardAction.CopyImage(),
                new SnipCardAction.SavePng(),
                new SnipCardAction.AskAbout(),
            ],
            _ => [],
        };
    }

    /// <summary>The card's heading.</summary>
    public static string Title(SnipState s) => s switch
    {
        { Error: not null } => "Snip did not finish",
        { Phase: SnipPhase.Working } => "Translate",
        { Result: SnipResult.Picked picked } => "Picked " + picked.Colour.Hex,
        _ => "Translation",
    };

    /// <summary>The toast line for Copy image, which shows no dialog; null for every other card.</summary>
    public static string? Toast(SnipState s) => s.Phase == SnipPhase.Result && s.Result is SnipResult.ImageCopied ? "Image copied." : null;

    /// <summary>The disclosure under a translation (UX-09): AI generated, the provider and the model.</summary>
    public static string Disclosure(SnipTranslated t) => t.Model.Length == 0 ? "AI generated · " + t.Provider : "AI generated · " + t.Provider + " · " + t.Model;

    /// <summary>The Original section's heading.</summary>
    public static string OriginalTitle(SnipTranslated t) => t.SourceLanguage.Length == 0 ? "Original" : "Original · " + t.SourceLanguage;
}
