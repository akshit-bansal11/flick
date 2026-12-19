namespace Flick;

/// <summary>A confirm waiting for its second Enter.</summary>
/// <param name="CommandId">Id of the row.</param>
/// <param name="Token">Token from the <see cref="Outcome.NeedsConfirm"/> outcome.</param>
internal sealed record PendingConfirm(string CommandId, string Token);

/// <summary>
/// Everything the launcher bar shows and remembers: a plain value, changed only by <see cref="LauncherReducer.Reduce"/>. Ported from
/// <c>State</c> in <c>apps/desktop/src/launcher/reducer.ts</c>. The translate result, snips, the theme quick pick and the migration notice
/// belong to the milestones that build those features and are added to this type then.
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

    /// <summary>
    /// True when Enter came while <see cref="Pending"/>: the rows on screen belong to earlier text, so Enter runs on the results of the
    /// current search instead. Dropped when the text changes or the search fails.
    /// </summary>
    public bool EnterQueued { get; init; }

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

    /// <summary>The Ask view: the answer streaming in, its provider and the chosen effort.</summary>
    public QueryState Query { get; init; } = new();

    /// <summary>Text captured by Explain this, shown before it is sent; null when none.</summary>
    public ExplainCapture? Attachment { get; init; }

    /// <summary>The Translate view: the request in flight, its result or its error.</summary>
    public TranslateState Translate { get; init; } = new();

    /// <summary>Thinking modes Ctrl+T cycles through, in fallback order; kept across show and hide.</summary>
    public IReadOnlyList<ThinkingMode> ThinkingModes { get; init; } = [];

    /// <summary>Modes whose one-time prefix hint was shown before; null until loaded, then no hint shows.</summary>
    public IReadOnlyList<Mode>? Hinted { get; init; }

    /// <summary>The mode whose one-time hint is on screen.</summary>
    public Mode? FirstHint { get; init; }

    /// <summary>Id of the chosen thinking mode; null until chosen, then the first counts.</summary>
    public string? ThinkingSelected { get; init; }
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

    /// <summary>The shell has <paramref name="Message"/> to show in the notice line, such as "Copied, press Ctrl+V" after a paste row.</summary>
    public sealed record Say(string Message) : LauncherEvent;

    /// <summary>The bar was shown.</summary>
    public sealed record Shown : LauncherEvent;

    /// <summary>The bar was hidden.</summary>
    public sealed record Hidden : LauncherEvent;

    /// <summary>An event of the ask sent with <paramref name="Token"/>; another token is stale and ignored.</summary>
    public sealed record Ask(int Token, HubEvent Event) : LauncherEvent;

    /// <summary>The translation sent with <paramref name="Token"/> finished; another token is stale and ignored.</summary>
    public sealed record Translated(int Token, SnipTranslated Value) : LauncherEvent;

    /// <summary>The translation sent with <paramref name="Token"/> failed with <paramref name="Code"/> and the sentence <paramref name="Message"/>.</summary>
    public sealed record TranslateFailed(int Token, string Code, string Message) : LauncherEvent;

    /// <summary>Explain this read the selection; null when nothing was selected.</summary>
    public sealed record Captured(ExplainCapture? Attachment) : LauncherEvent;

    /// <summary>The prefix hints shown in earlier sessions.</summary>
    public sealed record HintsLoaded(IReadOnlyList<Mode> Modes) : LauncherEvent;

    /// <summary>The thinking modes, the chosen one and the stored effort, from the config.</summary>
    public sealed record ThinkingModesLoaded(IReadOnlyList<ThinkingMode> Modes, string? Selected, string Effort) : LauncherEvent;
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
    /// <param name="Token">The ask's token.</param>
    /// <param name="Text">The question.</param>
    /// <param name="Attachment">Text captured by Explain this, sent after the question; null when none.</param>
    /// <param name="Effort">The effort level; null is auto.</param>
    /// <param name="ThinkingMode">The chosen thinking mode; null uses the hub's order.</param>
    public sealed record Ask(int Token, string Text, string? Attachment = null, string? Effort = null, string? ThinkingMode = null) : LauncherEffect;

    /// <summary>Cancel the ask with this token.</summary>
    public sealed record CancelAsk(int Token) : LauncherEffect;

    /// <summary>Read the thinking modes from the config.</summary>
    public sealed record LoadThinkingModes : LauncherEffect;

    /// <summary>Remember the modes whose one-time hint was shown.</summary>
    public sealed record SaveHinted(IReadOnlyList<Mode> Modes) : LauncherEffect;

    /// <summary>Remember the chosen thinking mode.</summary>
    public sealed record SetThinkingMode(string Id) : LauncherEffect;

    /// <summary>Remember the chosen effort: <c>auto</c> or a level.</summary>
    public sealed record SetEffort(string Level) : LauncherEffect;

    /// <summary>Translate text.</summary>
    public sealed record Translate(int Token, string Text) : LauncherEffect;

    /// <summary>Cancel the translation in flight.</summary>
    public sealed record CancelTranslate : LauncherEffect;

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
