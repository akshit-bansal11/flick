namespace Flick;

/// <summary>A mode reachable by a typed prefix. Declaration order is tab order (<c>MODES</c> in <c>apps/desktop/src/launcher/reducer.ts</c>).</summary>
internal enum Mode
{
    /// <summary>Open apps, files and folders (<c>/</c>).</summary>
    Find,

    /// <summary>Commands and web shortcuts (<c>&gt;</c>).</summary>
    Commands,

    /// <summary>Calculator and developer utilities (<c>=</c>).</summary>
    Calc,

    /// <summary>Ask a model (<c>?</c>).</summary>
    Query,

    /// <summary>Translate text (<c>?=</c>).</summary>
    Translate,

    /// <summary>Open windows (<c>@</c>).</summary>
    Windows,

    /// <summary>Text snippets (<c>;</c>).</summary>
    Snippets,

    /// <summary>Clipboard history (<c>&lt;</c>).</summary>
    Clipboard,

    /// <summary>Emoji and symbols (<c>:</c>).</summary>
    Emoji,
}

/// <summary>How a mode searches: the wire mode and sources a search request carries, and the sources that must be live for its prefix to be offered.</summary>
/// <param name="Wire">Wire mode sent to the search; Ask and Translate never search.</param>
/// <param name="Sources">Source ids sent to the search; empty for Ask and Translate.</param>
/// <param name="Needs">Live source ids; the prefix is offered while one of them is live.</param>
/// <param name="Limit">Rows the search may return, when it caps them.</param>
internal sealed record ModeSearch(SearchMode Wire, IReadOnlyList<string> Sources, IReadOnlyList<string> Needs, int? Limit);

/// <summary>Plain text typed with no prefix: apps plus every feature that answers the command wire.</summary>
internal static class PlainSearch
{
    /// <summary>Wire mode.</summary>
    public static SearchMode Wire => SearchMode.Command;

    /// <summary>Source ids.</summary>
    public static IReadOnlyList<string> Sources { get; } = ["apps", "features"];
}

/// <summary>The one prefix table: how each <see cref="Mode"/> is typed, shown and searched.</summary>
internal static class ModeTable
{
    private static readonly string[] CommandSources = ["syscmd", "web", "media", "ports", "capture", "links", "syssettings"];

    private static readonly Dictionary<Mode, ModeSearch> Searches = new()
    {
        [Mode.Find] = new(SearchMode.Find, ["apps", "files", "nlfind", "recent"], ["apps"], null),
        [Mode.Commands] = new(SearchMode.Command, CommandSources, [.. CommandSources.Where(s => s != "links")], null),
        [Mode.Calc] = new(SearchMode.Calc, ["math", "devutils"], ["math", "devutils"], null),
        [Mode.Query] = new(SearchMode.Query, [], ["ask"], null),
        [Mode.Translate] = new(SearchMode.Query, [], ["translate"], null),
        [Mode.Windows] = new(SearchMode.Windows, ["windows"], ["windows"], null),
        [Mode.Snippets] = new(SearchMode.Snippets, ["snippets"], ["snippets"], null),
        [Mode.Clipboard] = new(SearchMode.Clipboard, ["clipboard"], ["clipboard"], null),
        [Mode.Emoji] = new(SearchMode.Emoji, ["emoji"], ["emoji"], 16),
    };

    /// <summary>Every mode, in tab order.</summary>
    public static IReadOnlyList<Mode> All { get; } = Enum.GetValues<Mode>();

    private static volatile IReadOnlyDictionary<Mode, string> custom = new Dictionary<Mode, string>();

    /// <summary>Makes the config's <c>[prefixes]</c> (mode id to symbol, already checked by <see cref="PrefixRules"/>) the prefixes in use; an empty map restores the defaults.</summary>
    public static void SetPrefixes(IReadOnlyDictionary<string, string> overrides) =>
        custom = All.Where(m => overrides.ContainsKey(PrefixRules.IdOf(m))).ToDictionary(m => m, m => overrides[PrefixRules.IdOf(m)]);

    /// <summary>The text that enters the mode now: the user's own, else the default.</summary>
    public static string Prefix(this Mode mode) => custom.TryGetValue(mode, out var own) ? own : mode.DefaultPrefix();

    /// <summary>The default prefix. The tour and the quick start teach these.</summary>
    public static string DefaultPrefix(this Mode mode) => mode switch
    {
        Mode.Find => "/",
        Mode.Commands => ">",
        Mode.Calc => "=",
        Mode.Query => "?",
        Mode.Translate => "?=",
        Mode.Windows => "@",
        Mode.Snippets => ";",
        Mode.Clipboard => "<",
        _ => ":",
    };

    /// <summary>The tab label.</summary>
    public static string Label(this Mode mode) => mode switch
    {
        Mode.Find => "Open",
        Mode.Commands => "Commands",
        Mode.Calc => "Calc",
        Mode.Query => "Ask",
        Mode.Translate => "Translate",
        Mode.Windows => "Windows",
        Mode.Snippets => "Snippets",
        Mode.Clipboard => "Clipboard",
        _ => "Emoji",
    };

    /// <summary>The input placeholder while the mode is active.</summary>
    public static string Placeholder(this Mode mode) => mode switch
    {
        Mode.Find => "Open an app, file or folder",
        Mode.Commands => "Run a command or web shortcut",
        Mode.Calc => "Math, units, currency or time zones",
        Mode.Query => "Ask anything",
        Mode.Translate => "Text to translate",
        Mode.Windows => "Switch to an open window",
        Mode.Snippets => "Paste a saved snippet",
        Mode.Clipboard => "Paste from clipboard history",
        _ => "Find an emoji or symbol",
    };

    /// <summary>What the prefix does, shown after it the first time it is typed (<c>hint</c> in <c>reducer.ts</c>; Commands cannot run a typed program here).</summary>
    public static string Hint(this Mode mode) => mode switch
    {
        Mode.Find => "finds apps, files and folders",
        Mode.Commands => "runs commands and web shortcuts",
        Mode.Calc => "does math and converts units, currency and time zones",
        Mode.Query => "asks your AI provider",
        Mode.Translate => "translates what you type",
        Mode.Windows => "searches open windows",
        Mode.Snippets => "pastes a saved snippet",
        Mode.Clipboard => "pastes from your clipboard history",
        _ => "finds emojis and symbols",
    };

    /// <summary>The line shown once under the bar when the prefix is first typed: <c>@ searches open windows. Press backspace to go back.</c></summary>
    public static string HintLine(this Mode mode) => $"{mode.Prefix()} {mode.Hint()}. Press backspace to go back.";

    /// <summary>The word beside the prefix in the empty bar; null for a mode the bar is too short to name.</summary>
    public static string? Word(this Mode mode) => mode switch
    {
        Mode.Find => "files",
        Mode.Commands => "commands",
        Mode.Calc => "math",
        Mode.Query => "ask",
        Mode.Windows => "windows",
        _ => null,
    };

    /// <summary>The placeholder of the plain bar: <c>Search, or type / files · &gt; commands</c> for the modes in <paramref name="available"/> that have a word, else <c>Search</c>.</summary>
    public static string PlainPlaceholder(IEnumerable<Mode> available)
    {
        var named = available.Where(m => m.Word() is not null).Select(m => m.Prefix() + " " + m.Word()).ToList();
        return named.Count > 0 ? "Search, or type " + string.Join(" · ", named) : "Search";
    }

    /// <summary>How this mode searches. The sources are the Windows ones with <c>syssettings</c> (the desktop settings feature) in place of <c>winsettings</c>.</summary>
    public static ModeSearch Search(this Mode mode) => Searches[mode];

    /// <summary>Ask and Translate: typed text is a message, sent on Enter, never searched.</summary>
    public static bool IsConversational(this Mode mode) => mode is Mode.Query or Mode.Translate;

    /// <summary>The mode among <paramref name="among"/> (every mode when null) whose prefix starts <paramref name="text"/>; the longest prefix wins (<c>?=</c> over <c>?</c>).</summary>
    public static Mode? Of(string text, IEnumerable<Mode>? among = null) =>
        (among ?? All)
            .Where(mode => text.StartsWith(mode.Prefix(), StringComparison.Ordinal))
            .OrderByDescending(mode => mode.Prefix().Length)
            .Select(mode => (Mode?)mode)
            .FirstOrDefault();

    /// <summary>
    /// The modes the user can enter now, in hint-panel order: those with a live source in <c>Needs</c>. Null (nothing reported yet)
    /// offers every mode. A feature that is not available is not running, so its mode is not offered.
    /// </summary>
    public static IReadOnlyList<Mode> Available(IReadOnlyCollection<string>? enabled) =>
        [.. All.Where(mode => enabled is null || mode.Search().Needs.Any(enabled.Contains))];
}
