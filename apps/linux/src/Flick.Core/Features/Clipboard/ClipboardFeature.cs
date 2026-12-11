using System.Collections;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Tomlyn.Model;

namespace Flick;

/// <summary>The clipboard as history sees it, read once per change.</summary>
/// <param name="Text">The text; null when the content is excluded (it is then never read) or holds no text.</param>
/// <param name="App">The copying program's name; empty when unknown.</param>
/// <param name="Excluded">Whether the copying app marked it concealed (a password manager) or it is Flick's own copy.</param>
internal sealed record ClipContent(string? Text, string App, bool Excluded);

/// <summary>The desktop clipboard: X11 XFixes in the shell, a fake in tests.</summary>
internal interface IClipboardWatch
{
    /// <summary>
    /// Starts watching: <paramref name="onChange"/> runs on the watcher's own thread each time the clipboard gets new content. Disposing
    /// the result stops and joins that thread. Throws <see cref="FeatureException"/> when watching cannot start.
    /// </summary>
    IDisposable Watch(Action onChange);

    /// <summary>The current clipboard content; null when there is none or it cannot be read. Blocking; never throws.</summary>
    ClipContent? Read();
}

/// <summary>
/// Clipboard history after <c>&lt;</c>, as <c>crates/features/src/clipboard/mod.rs</c>. Off by default. While on and not paused, a
/// watcher stores each copied text locally (the store's <c>clip_history</c>); Enter pastes a row, Ctrl+Shift+C copies it, Delete forgets
/// it. Nothing is stored when the copying app marks the content concealed (password managers), when it is Flick's own copy, when the
/// app is ignored, when paused, or when the text looks like a secret. Row ids are <c>clip:&lt;rowid&gt;</c>, never text; clipboard text
/// and its length are never logged or sent anywhere. A private frecency source, so picks are not recorded.
/// </summary>
/// <param name="watch">The clipboard.</param>
/// <param name="availability">Whether this session can watch the clipboard (X11 only).</param>
/// <param name="log">Gets warnings (exception types only, never text).</param>
internal sealed class ClipboardFeature(IClipboardWatch watch, Availability availability, Action<string>? log = null) : IFeature
{
    /// <summary>Why clipboard history is not available on Wayland.</summary>
    public const string WaylandReason = "Clipboard history cannot watch the clipboard on Wayland";

    private const string DeleteAction = "delete";
    private const int Limit = 16;
    private const int TitleChars = 120;
    private const int DefaultMax = 100;
    private const int MinMax = 20;
    private const int MaxMax = 500;

    // The in-memory list is reloaded from the store when older than this (picks up a clear made from Settings).
    private static readonly TimeSpan Fresh = TimeSpan.FromMilliseconds(750);

    // Rows list pinned clips first, then the rest.
    private static readonly bool[] PinnedFirst = [true, false];

    private readonly Lock gate = new();
    private FeatureCtx? running;
    private int maxItems;

    // Newest first.
    private List<Clip> list = [];
    private long? loaded;
    private IDisposable? watcher;
    private Channel<bool>? changes;

    // Text of the last Query, so the rows shown after a delete keep the user's filter.
    private string lastText = string.Empty;

    /// <inheritdoc />
    public string Id => "clipboard";

    /// <inheritdoc />
    public string Title => "Clipboard history";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "After `<`: paste something you copied earlier. Stored on this PC only; off by default.";

    /// <inheritdoc />
    public bool DefaultEnabled => false;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Clipboard];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema { get; } = new(
    [
        new Field("max_items", "Items kept", new FieldKind.Number(MinMax, MaxMax, 10))
        {
            Help = "Older unpinned items are deleted beyond this number.",
            Default = JsonValue.Create(DefaultMax),
            Restart = true,
        },
        new Field("paused", "Pause", new FieldKind.Bool())
        {
            Help = "Stop recording copies; saved items stay until cleared.",
            Default = JsonValue.Create(false),

            // Restart so the clipboard watcher stops while paused.
            Restart = true,
        },
        new Field("ignored_apps", "Ignored apps", new FieldKind.StringList())
        {
            Help = "Program names whose copies are never saved, such as keepassxc.",
            Default = new JsonArray(),
        },
    ]);

    /// <inheritdoc />
    public Availability Availability => availability;

    /// <summary>"just now", "5 min ago", "3 h ago", "2 d ago" for a row stored at <paramref name="ts"/> (Unix ms).</summary>
    public static string Age(long now, long ts)
    {
        var seconds = Math.Max(now - ts, 0) / 1000;
        return seconds switch
        {
            < 60 => "just now",
            < 3600 => string.Create(CultureInfo.InvariantCulture, $"{seconds / 60} min ago"),
            < 86_400 => string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600} h ago"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{seconds / 86_400} d ago"),
        };
    }

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        var table = ctx.Options(Id);
        SchemaCheck.Validate(SettingsSchema, table);
        var options = ClipOptions.From(table);
        lock (gate)
        {
            running = ctx;
            maxItems = options.MaxItems;
            list = [];
            loaded = null;
        }

        if (options.Paused || ctx.Store is null)
        {
            return;
        }

        // Coalesces bursts: one pending change is enough, the handler reads the latest content.
        var channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        IDisposable started;
        try
        {
            started = watch.Watch(() => channel.Writer.TryWrite(true));
        }
        catch (FeatureException e)
        {
            throw FeatureException.Start(Id, e.Message);
        }

        lock (gate)
        {
            watcher = started;
            changes = channel;
        }

        ctx.Tasks.Spawn(async token =>
        {
            while (await channel.Reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                while (channel.Reader.TryRead(out _))
                {
                }

                await Task.Run(Record, token).ConfigureAwait(false);
            }
        });
    }

    /// <inheritdoc />
    public void Stop()
    {
        IDisposable? stopping;
        Channel<bool>? channel;
        lock (gate)
        {
            stopping = watcher;
            channel = changes;
            running = null;
            watcher = null;
            changes = null;
            list = [];
            loaded = null;
        }

        // Joins the watcher thread, then ends the reading task.
        stopping?.Dispose();
        channel?.Writer.TryComplete();
    }

    /// <inheritdoc />
    public async Task Prepare(Input input, CancellationToken cancellationToken)
    {
        IStore store;
        int cap;
        lock (gate)
        {
            if (running?.Store is not { } open || (loaded is { } at && Stopwatch.GetElapsedTime(at) < Fresh))
            {
                return;
            }

            store = open;
            cap = maxItems;
        }

        if (await Task.Run(() => Load(store, cap), cancellationToken).ConfigureAwait(false) is { } rows)
        {
            Install(rows);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        lock (gate)
        {
            lastText = input.Text;
            return Rows(list, input.Text, NowMs());
        }
    }

    /// <inheritdoc />
    public async Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind == ActionKind.Primary)
        {
            return item.Payload?["value"] is JsonValue value && value.TryGetValue<string>(out var text)
                ? new Outcome.Paste(text, 0)
                : throw FeatureException.Other("no clipboard text");
        }

        if (action.Kind == ActionKind.CopyResult)
        {
            return new Outcome.Copied();
        }

        if (action.Kind == ActionKind.Custom(DeleteAction))
        {
            if (!item.Id.StartsWith("clip:", StringComparison.Ordinal)
                || !long.TryParse(item.Id.AsSpan(5), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id))
            {
                throw FeatureException.Other("not a clipboard row");
            }

            return new Outcome.ShowItems(await Forget(id, cancellationToken).ConfigureAwait(false));
        }

        throw FeatureException.Other("unsupported action");
    }

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // Rows for the text: pinned first, then newest; every query word must appear in the text.
    // ponytail: substring scan over at most 500 stored texts; add an index if queries get slow.
    private static List<Item> Rows(List<Clip> clips, string text, long now)
    {
        var words = text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var rows = new List<Item>(Limit);
        foreach (var pinned in PinnedFirst)
        {
            foreach (var clip in clips)
            {
                if (rows.Count == Limit)
                {
                    return rows;
                }

                if (clip.Row.Pinned == pinned && Array.TrueForAll(words, word => clip.Lower.Contains(word, StringComparison.Ordinal)))
                {
                    rows.Add(Row(clip.Row, 1000 - rows.Count, now));
                }
            }
        }

        return rows;
    }

    private static Item Row(ClipRow row, float score, long now)
    {
        var first = string.Empty;
        foreach (var line in row.Text.Split('\n'))
        {
            if (line.Trim().Length > 0)
            {
                first = line.Trim();
                break;
            }
        }

        var title = new StringBuilder();
        var count = 0;
        foreach (var rune in first.EnumerateRunes())
        {
            if (count++ == TitleChars)
            {
                break;
            }

            title.Append(rune.ToString());
        }

        var when = Age(now, row.Ts);
        return new("clip:" + row.Id.ToString(CultureInfo.InvariantCulture), ItemKind.Clip, title.ToString(), "clipboard")
        {
            Subtitle = row.App.Length == 0 ? when : row.App + " - " + when,
            Score = score,
            Actions = [ActionKind.Primary, ActionKind.CopyResult, ActionKind.Custom(DeleteAction)],
            Payload = new JsonObject { ["value"] = row.Text },
        };
    }

    // The newest rows, or null when the store cannot be read (logged by type only).
    private IReadOnlyList<ClipRow>? Load(IStore store, int cap)
    {
        try
        {
            return store.ClipList(cap);
        }
        catch (Exception e) when (e is DbException or InvalidOperationException or ObjectDisposedException)
        {
            log?.Invoke($"clipboard history not loaded: {e.GetType().Name}");
            return null;
        }
    }

    // Replaces the list while running.
    private void Install(IReadOnlyList<ClipRow> rows)
    {
        var clips = new List<Clip>(rows.Count);
        foreach (var row in rows)
        {
            clips.Add(new Clip(row, row.Text.ToLowerInvariant()));
        }

        lock (gate)
        {
            if (running is not null)
            {
                list = clips;
                loaded = Stopwatch.GetTimestamp();
            }
        }
    }

    // Reads the current clipboard and stores it when the filter keeps it. Blocking (X11 and SQLite).
    private void Record()
    {
        FeatureCtx? ctx;
        int cap;
        lock (gate)
        {
            ctx = running;
            cap = maxItems;
        }

        if (ctx is null || ctx.Store is not { } store)
        {
            return;
        }

        if (watch.Read() is not { } content)
        {
            return;
        }

        var options = ClipOptions.From(ctx.Options(Id));
        var text = content.Text ?? string.Empty;
        if (ClipFilter.Decide(text, content.App, content.Excluded, options.Paused, options.Ignored, SqliteStore.ClipMaxChars) is not null)
        {
            return;
        }

        _ = store.ClipPut(text, content.App, NowMs(), cap);
        store.Flush();
        if (Load(store, cap) is { } rows)
        {
            Install(rows);
        }
    }

    // Forgets one row (store and list) and returns the remaining rows for the last query text. The delete is committed before
    // returning, so the next keystroke's reload cannot bring the row back from the store's write-behind batch.
    private async Task<List<Item>> Forget(long id, CancellationToken cancellationToken)
    {
        IStore store;
        lock (gate)
        {
            store = running?.Store ?? throw FeatureException.Other("clipboard history is off");
        }

        await Task.Run(
            () =>
            {
                _ = store.ClipDelete(id);
                store.Flush();
            },
            cancellationToken).ConfigureAwait(false);
        lock (gate)
        {
            list = list.FindAll(clip => clip.Row.Id != id);
            return Rows(list, lastText, NowMs());
        }
    }

    private sealed record Clip(ClipRow Row, string Lower);

    // Options from [features.clipboard].
    private sealed record ClipOptions(int MaxItems, bool Paused, IReadOnlyList<string> Ignored)
    {
        public static ClipOptions From(TomlTable table)
        {
            var max = table.TryGetValue("max_items", out var raw)
                ? raw switch
                {
                    long whole => whole,
                    double real => (long)real,
                    _ => DefaultMax,
                }
                : DefaultMax;
            List<string> ignored = [];
            if (table.TryGetValue("ignored_apps", out var apps) && apps is IEnumerable entries and not string and not TomlTable)
            {
                foreach (var entry in entries)
                {
                    if (entry is string name)
                    {
                        ignored.Add(name);
                    }
                }
            }

            return new ClipOptions((int)Math.Clamp(max, MinMax, MaxMax), table.TryGetValue("paused", out var paused) && paused is true, ignored);
        }
    }
}
