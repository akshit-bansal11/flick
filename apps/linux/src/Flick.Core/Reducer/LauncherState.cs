namespace Flick;

/// <summary>A confirm waiting for its second Enter.</summary>
/// <param name="CommandId">Id of the row.</param>
/// <param name="Token">Token from the <see cref="Outcome.NeedsConfirm"/> outcome.</param>
internal sealed record PendingConfirm(string CommandId, string Token);

/// <summary>
/// Everything the launcher bar shows and remembers: a plain value, changed only by <see cref="LauncherReducer.Reduce"/>. Ported from
/// <c>State</c> in <c>apps/desktop/src/launcher/reducer.ts</c>. Ask streaming, the translate result, snips, the theme quick pick, the migration
/// notice and the thinking modes belong to the milestones that build those features and are added to this type then.
/// </summary>
internal sealed record LauncherState
{
    /// <summary>Active mode; null is the all tab (plain text, no prefix).</summary>
    public Mode? Mode { get; init; }

    /// <summary>Live source ids reported when the bar is shown; null until reported, then every prefix is offered.</summary>
    public IReadOnlyList<string>? EnabledSources { get; init; }

    /// <summary>Title of the first web shortcut; null when the web feature is off.</summary>
    public string? WebTitle { get; init; }

    /// <summary>True from a search effect until its results arrive; the empty state waits for it.</summary>
    public bool Pending { get; init; }

    /// <summary>The text field.</summary>
    public string Input { get; init; } = string.Empty;

    /// <summary>Sequence number of the latest search; results with another number are stale.</summary>
    public int Seq { get; init; }

    /// <summary>Token of the latest ask or translate request.</summary>
    public int RequestToken { get; init; }

    /// <summary>The rows shown.</summary>
    public IReadOnlyList<Item> Items { get; init; } = [];

    /// <summary>Recent picks for the blank all tab; kept across show and hide.</summary>
    public IReadOnlyList<Item> Home { get; init; } = [];

    /// <summary>Whether <see cref="Home"/> has loaded once.</summary>
    public bool HomeReady { get; init; }

    /// <summary>Ids of pinned items; kept across show and hide.</summary>
    public IReadOnlyList<string> Pins { get; init; } = [];

    /// <summary>Index of the selected row.</summary>
    public int Selected { get; init; }

    /// <summary>The row waiting for a second Enter (restart, kill) and its token.</summary>
    public PendingConfirm? PendingConfirm { get; init; }

    /// <summary>True once an arrow key moved the selection; only then does Delete end a process or clip row.</summary>
    public bool Armed { get; init; }

    /// <summary>True while the shortcut sheet covers the body.</summary>
    public bool Sheet { get; init; }

    /// <summary>True for about 1.2 s after a copy.</summary>
    public bool Copied { get; init; }

    /// <summary>True for the same window after a copy that failed.</summary>
    public bool CopyFailed { get; init; }

    /// <summary>True while the bar is shown.</summary>
    public bool Visible { get; init; }

    /// <summary>One muted line under the bar, for example an action failure.</summary>
    public string? Notice { get; init; }
}

/// <summary>What the shell tells the reducer.</summary>
internal abstract record LauncherEvent
{
    /// <summary>A key press.</summary>
    public sealed record Key(KeyInput Input) : LauncherEvent;

    /// <summary>A click on a row; <paramref name="Reveal"/> (Ctrl-click) shows its location.</summary>
    public sealed record Activate(int Index, bool Reveal) : LauncherEvent;

    /// <summary>The text field changed.</summary>
    public sealed record Text(string Value) : LauncherEvent;

    /// <summary>Search results for sequence <paramref name="Seq"/>.</summary>
    public sealed record Results(int Seq, IReadOnlyList<Item> Items) : LauncherEvent;

    /// <summary>A search failed.</summary>
    public sealed record SearchFailed(int Seq) : LauncherEvent;

    /// <summary>The result of <c>Execute</c>.</summary>
    public sealed record ActionOutcome(string CommandId, Outcome Outcome) : LauncherEvent;

    /// <summary><c>Execute</c> threw; <paramref name="Message"/> is shown.</summary>
    public sealed record ActionFailed(string Message) : LauncherEvent;

    /// <summary>A tab was clicked; null is the all tab.</summary>
    public sealed record Tab(Mode? Mode) : LauncherEvent;

    /// <summary>The blank tab's rows and the pinned ids.</summary>
    public sealed record HomeLoaded(IReadOnlyList<Item> Items, IReadOnlyList<string> Pins) : LauncherEvent;

    /// <summary>The live sources changed.</summary>
    public sealed record EnabledSources(IReadOnlyList<string> Sources, string? WebTitle) : LauncherEvent;

    /// <summary>The clipboard write finished.</summary>
    public sealed record CopyDone(bool Ok) : LauncherEvent;

    /// <summary>The "Copied" window ended.</summary>
    public sealed record CopiedDone : LauncherEvent;

    /// <summary>The bar was shown.</summary>
    public sealed record Shown : LauncherEvent;

    /// <summary>The bar was hidden.</summary>
    public sealed record Hidden : LauncherEvent;
}

/// <summary>What the shell must do after a reduce.</summary>
internal abstract record LauncherEffect
{
    /// <summary>Search for <paramref name="Text"/>.</summary>
    public sealed record Search(int Seq, SearchMode Mode, string Text, IReadOnlyList<string> Sources, int? Limit) : LauncherEffect;

    /// <summary>Run the primary action of a row.</summary>
    public sealed record Launch(string ItemId) : LauncherEffect;

    /// <summary>A feature-defined action on a row: "close" a window, "delete" a clip.</summary>
    public sealed record Act(string ItemId, string Action) : LauncherEffect;

    /// <summary>Send the second Enter of a confirm.</summary>
    public sealed record Confirm(string CommandId, string Token, bool EndProcess) : LauncherEffect;

    /// <summary>End a process row.</summary>
    public sealed record Kill(string ItemId) : LauncherEffect;

    /// <summary>Show a row in the file manager.</summary>
    public sealed record Reveal(string ItemId) : LauncherEffect;

    /// <summary>Copy a row's path.</summary>
    public sealed record CopyPath(string ItemId) : LauncherEffect;

    /// <summary>Copy text.</summary>
    public sealed record CopyText(string Text) : LauncherEffect;

    /// <summary>Clear the "Copied" flag after a delay.</summary>
    public sealed record ClearCopied(int AfterMs) : LauncherEffect;

    /// <summary>Send an Ask message.</summary>
    public sealed record Ask(int Token, string Text) : LauncherEffect;

    /// <summary>Translate text.</summary>
    public sealed record Translate(int Token, string Text) : LauncherEffect;

    /// <summary>Reload the blank tab's rows.</summary>
    public sealed record LoadHome : LauncherEffect;

    /// <summary>Pin or unpin a row.</summary>
    public sealed record TogglePin(string ItemId) : LauncherEffect;

    /// <summary>Open the first web shortcut with this text.</summary>
    public sealed record WebSearch(string Text) : LauncherEffect;

    /// <summary>Hide the bar.</summary>
    public sealed record Hide : LauncherEffect;

    /// <summary>Open Settings at a section.</summary>
    public sealed record OpenSettings(string Section) : LauncherEffect;
}

/// <summary>A reduce: the next state and the effects to run, in order.</summary>
internal sealed record LauncherResult(LauncherState State, IReadOnlyList<LauncherEffect> Effects);
