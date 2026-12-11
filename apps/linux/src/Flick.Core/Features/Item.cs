using System.Text.Json.Nodes;

namespace Flick;

/// <summary>What kind of thing an item is (<c>ItemKind</c> in <c>crates/launcher-core/src/types.rs</c>).</summary>
internal enum ItemKind
{
    /// <summary>Installed application.</summary>
    App,

    /// <summary>Built-in command.</summary>
    Command,

    /// <summary>File.</summary>
    File,

    /// <summary>Folder.</summary>
    Folder,

    /// <summary>Computed result.</summary>
    Result,

    /// <summary>Running process.</summary>
    Process,

    /// <summary>Media control.</summary>
    Media,

    /// <summary>Capture target.</summary>
    Capture,

    /// <summary>Disambiguation choice.</summary>
    Choice,

    /// <summary>Open window.</summary>
    Window,

    /// <summary>Text snippet.</summary>
    Snippet,

    /// <summary>Clipboard history entry.</summary>
    Clip,

    /// <summary>Emoji or symbol.</summary>
    Symbol,
}

/// <summary>The wire mode a search request carries (<c>Mode</c> of <c>types.rs</c>). The UI mode Translate maps to <see cref="Query"/>.</summary>
internal enum SearchMode
{
    /// <summary>Apps and commands.</summary>
    Command,

    /// <summary>File search.</summary>
    Find,

    /// <summary>Ask a model.</summary>
    Query,

    /// <summary>Calculator and developer utilities.</summary>
    Calc,

    /// <summary>Open windows.</summary>
    Windows,

    /// <summary>Text snippets.</summary>
    Snippets,

    /// <summary>Clipboard history.</summary>
    Clipboard,

    /// <summary>Emoji and symbols.</summary>
    Emoji,
}

/// <summary>A reference to an icon: a file on disk, an inline data URL or a named glyph.</summary>
internal abstract record IconRef
{
    /// <summary>An icon file on disk.</summary>
    public sealed record File(string Path) : IconRef;

    /// <summary>An inline data URL.</summary>
    public sealed record DataUrl(string Url) : IconRef;

    /// <summary>An icon the desktop names: a theme icon name or an absolute path, resolved by the shell.</summary>
    public sealed record Named(string Name) : IconRef;

    /// <summary>A named glyph.</summary>
    public sealed record Glyph(string Name) : IconRef;
}

/// <summary>An action that can run on an item. Equal when the ids are.</summary>
internal readonly record struct ActionKind(string Id)
{
    /// <summary>Default action (Enter).</summary>
    public static ActionKind Primary { get; } = new("primary");

    /// <summary>Open the containing folder.</summary>
    public static ActionKind Location { get; } = new("location");

    /// <summary>Copy the path.</summary>
    public static ActionKind CopyPath { get; } = new("copy_path");

    /// <summary>Copy the result text.</summary>
    public static ActionKind CopyResult { get; } = new("copy_result");

    /// <summary>End a process.</summary>
    public static ActionKind Kill { get; } = new("kill");

    /// <summary>A feature-defined action.</summary>
    public static ActionKind Custom(string name) => new("custom:" + name);
}

/// <summary>A request to run an action.</summary>
internal sealed record FeatureAction(ActionKind Kind, string? ConfirmToken = null);

/// <summary>One keystroke's worth of input.</summary>
/// <param name="Raw">Text as typed, prefix included.</param>
/// <param name="Text">Text with the mode prefix removed.</param>
/// <param name="Mode">Active wire mode.</param>
/// <param name="Seq">Monotonic sequence number, used to drop stale results.</param>
internal sealed record Input(string Raw, string Text, SearchMode Mode, ulong Seq);

/// <summary>A result row.</summary>
internal sealed record Item
{
    /// <summary>A row with these values.</summary>
    public Item(string id, ItemKind kind, string title, string source)
    {
        Id = id;
        Kind = kind;
        Title = title;
        Source = source;
    }

    /// <summary>Stable id (<c>app:...</c>, <c>file:...</c>).</summary>
    public string Id { get; init; }

    /// <summary>Kind of item.</summary>
    public ItemKind Kind { get; init; }

    /// <summary>Main line.</summary>
    public string Title { get; init; }

    /// <summary>Feature id, <c>apps</c>, <c>files</c> or <c>ui</c>.</summary>
    public string Source { get; init; }

    /// <summary>Secondary line.</summary>
    public string Subtitle { get; init; } = string.Empty;

    /// <summary>Optional icon.</summary>
    public IconRef? Icon { get; init; }

    /// <summary>Ranking score, higher first.</summary>
    public float Score { get; init; }

    /// <summary>Actions offered; the first is primary.</summary>
    public IReadOnlyList<ActionKind> Actions { get; init; } = [];

    /// <summary>Feature-specific data.</summary>
    public JsonNode? Payload { get; init; }
}

/// <summary>The result of running an action.</summary>
internal abstract record Outcome
{
    /// <summary>Finished, the launcher stays.</summary>
    public sealed record Done : Outcome;

    /// <summary>Finished, hide the launcher.</summary>
    public sealed record HideLauncher : Outcome;

    /// <summary>Text copied to the clipboard.</summary>
    public sealed record Copied : Outcome;

    /// <summary>Needs a second confirm within the window.</summary>
    public sealed record NeedsConfirm(string Token, ulong ExpiresMs) : Outcome;

    /// <summary>Type <paramref name="Text"/> into the window behind the launcher, then press Left <paramref name="CaretBack"/> times.</summary>
    public sealed record Paste(string Text, int CaretBack) : Outcome;

    /// <summary>Replace the list with these items.</summary>
    public sealed record ShowItems(IReadOnlyList<Item> Items) : Outcome;
}
