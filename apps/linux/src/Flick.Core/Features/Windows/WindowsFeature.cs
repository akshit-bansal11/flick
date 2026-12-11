using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>One open window (<c>WinInfo</c> of <c>crates/win/src/windows.rs</c>).</summary>
/// <param name="Handle">The X11 window id.</param>
/// <param name="Title">The window title.</param>
/// <param name="Program">The owning program's name; empty when unknown.</param>
/// <param name="Minimised">Whether the window is minimised (hidden).</param>
internal sealed record WinInfo(ulong Handle, string Title, string Program, bool Minimised);

/// <summary>The desktop's windows: X11 EWMH in the shell, a fake in tests. Every call blocks, so the feature runs them on the pool.</summary>
internal interface IWindowSystem
{
    /// <summary>The listable windows in z-order, front first. Throws <see cref="FeatureException"/> when they cannot be read.</summary>
    IReadOnlyList<WinInfo> List();

    /// <summary>Brings the window to the front. Throws <see cref="FeatureException"/> with the text shown when it cannot.</summary>
    void Focus(ulong handle);

    /// <summary>Asks the window to close. Throws <see cref="FeatureException"/> with the text shown when it cannot.</summary>
    void Close(ulong handle);
}

/// <summary>
/// Window switcher after <c>@</c>, as <c>crates/features/src/windows/mod.rs</c>. Enter brings a window to the front, Ctrl+W closes it.
/// The list is refreshed in <see cref="Prepare"/> on the pool (at most every 750 ms); <see cref="Query"/> only reads that snapshot.
/// Row ids are window ids (<c>win:&lt;id&gt;</c>), never titles; windows is a private frecency source, so picks are not recorded.
/// </summary>
/// <param name="system">The window list.</param>
/// <param name="availability">Whether this session can list windows (X11 only).</param>
/// <param name="log">Gets warnings (never titles).</param>
internal sealed class WindowsFeature(IWindowSystem system, Availability availability, Action<string>? log = null) : IFeature
{
    /// <summary>Why the switcher is not available on Wayland.</summary>
    public const string WaylandReason = "The window switcher cannot list windows on Wayland";

    private const int Limit = 16;
    private const string CloseAction = "close";

    // A snapshot younger than this is reused.
    private static readonly TimeSpan Fresh = TimeSpan.FromMilliseconds(750);

    private readonly Lock gate = new();
    private bool active;
    private List<Entry> list = [];
    private long? taken;

    // Text of the last Query, so the rows shown after a close keep the user's filter.
    private string text = string.Empty;

    /// <inheritdoc />
    public string Id => "windows";

    /// <inheritdoc />
    public string Title => "Window switcher";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "After `@`: switch to an open window, or close it with Ctrl+W.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Windows];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <inheritdoc />
    public Availability Availability => availability;

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        lock (gate)
        {
            active = true;
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (gate)
        {
            active = false;
            list = [];
            taken = null;
        }
    }

    /// <inheritdoc />
    public async Task Prepare(Input input, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (!active || (taken is { } at && Stopwatch.GetElapsedTime(at) < Fresh))
            {
                return;
            }
        }

        List<Entry> fresh;
        try
        {
            var windows = await Task.Run(system.List, cancellationToken).ConfigureAwait(false);
            fresh = windows.Select(window => new Entry(window, new Keywords.KeywordForm(window.Title), new Keywords.KeywordForm(window.Program))).ToList();
        }
        catch (FeatureException e)
        {
            log?.Invoke($"window list not refreshed: {e.Message}");
            return;
        }

        lock (gate)
        {
            // Stop may have run while the windows were listed.
            if (active)
            {
                list = fresh;
                taken = Stopwatch.GetTimestamp();
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        lock (gate)
        {
            text = input.Text;
            return Rows(list, input.Text);
        }
    }

    /// <inheritdoc />
    public async Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (item.Payload?["window"] is not JsonValue value || !value.TryGetValue<ulong>(out var handle))
        {
            throw FeatureException.Other("no window");
        }

        if (action.Kind == ActionKind.Primary)
        {
            await Task.Run(() => system.Focus(handle), cancellationToken).ConfigureAwait(false);
            return new Outcome.HideLauncher();
        }

        if (action.Kind == ActionKind.Custom(CloseAction))
        {
            await Task.Run(() => system.Close(handle), cancellationToken).ConfigureAwait(false);
            return new Outcome.ShowItems(Forget(handle));
        }

        throw FeatureException.Other("unsupported action");
    }

    // Rows for the text: every window in z-order when empty, else ranked by title and program name.
    private static List<Item> Rows(List<Entry> list, string text)
    {
        var rows = new List<Item>(Math.Min(list.Count, Limit));
        if (text.Trim().Length == 0)
        {
            for (var i = 0; i < list.Count && i < Limit; i++)
            {
                rows.Add(Row(list[i].Window, 1000 - i));
            }

            return rows;
        }

        var query = new Keywords.QueryForm(text);
        var hits = new List<(int Index, float Score)>(Limit + 1);
        for (var i = 0; i < list.Count; i++)
        {
            var best = Keywords.Score(query, list[i].Title);
            if (Keywords.Score(query, list[i].Program) is { } program && (best is null || program > best))
            {
                best = program;
            }

            if (best is { } found)
            {
                TopHits.Offer(hits, Limit, i, found);
            }
        }

        foreach (var (index, score) in hits)
        {
            rows.Add(Row(list[index].Window, score));
        }

        return rows;
    }

    private static Item Row(WinInfo window, float score) =>
        new("win:" + window.Handle.ToString(CultureInfo.InvariantCulture), ItemKind.Window, window.Title, "windows")
        {
            Subtitle = (window.Program.Length == 0, window.Minimised) switch
            {
                (_, false) => window.Program,
                (true, true) => "Minimised",
                (false, true) => window.Program + " - Minimised",
            },
            Score = score,
            Actions = [ActionKind.Primary, ActionKind.Custom(CloseAction)],
            Payload = new JsonObject { ["window"] = window.Handle },
        };

    // Drops a closed window from the snapshot and returns the remaining rows for the last query text.
    private List<Item> Forget(ulong handle)
    {
        lock (gate)
        {
            list = list.FindAll(entry => entry.Window.Handle != handle);
            return Rows(list, text);
        }
    }

    private sealed record Entry(WinInfo Window, Keywords.KeywordForm Title, Keywords.KeywordForm Program);
}
