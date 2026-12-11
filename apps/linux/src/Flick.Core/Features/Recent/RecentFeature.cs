using System.Text.Json.Nodes;

namespace Flick;

/// <summary>
/// Recently opened files on top of the Open (<c>/</c>) list, as <c>crates/features/src/recent</c>. The desktop's
/// <c>recently-used.xbel</c> is read again in <see cref="Prepare"/> when its time stamp changed (newest 300 kept), and the rows a query
/// would show are checked on disk there; <see cref="Query"/> reads memory only and shows the three newest whose name contains every
/// typed word. Off holds nothing. The list is empty when no app writes the file.
/// </summary>
/// <param name="xbelPath">The recent-files list, <c>$XDG_DATA_HOME/recently-used.xbel</c>.</param>
/// <param name="launcher">Opens a file or its folder.</param>
internal sealed class RecentFeature(string xbelPath, IProcessLauncher launcher) : IFeature
{
    /// <summary>Entries kept from the file.</summary>
    public const int Keep = 300;

    /// <summary>Rows shown at most.</summary>
    public const int Shown = 3;

    // Score of the newest row; each rank costs 0.01, so recent rows sort ahead of files.
    private const float TopScore = 2.0f;

    private readonly Lock gate = new();
    private bool active;
    private DateTime? stamp;
    private List<RecentEntry> entries = [];

    /// <summary>What the disk said about an entry's path.</summary>
    internal enum Seen
    {
        /// <summary>Not looked at yet.</summary>
        Unknown,

        /// <summary>Gone: never shown.</summary>
        Missing,

        /// <summary>A file.</summary>
        File,

        /// <summary>A folder.</summary>
        Folder,
    }

    /// <inheritdoc />
    public string Id => "recent";

    /// <inheritdoc />
    public string Title => "Recent files";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Show the files you opened lately at the top of Open when their name matches.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Find];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <summary>Entries held now, for tests.</summary>
    internal int Count
    {
        get
        {
            lock (gate)
            {
                return entries.Count;
            }
        }
    }

    /// <summary>
    /// Indexes of the (at most <see cref="Shown"/>) newest entries whose lower-cased name contains every word of <paramref name="text"/>,
    /// skipping files known to be gone. <paramref name="list"/> is newest first; empty text matches nothing.
    /// </summary>
    internal static List<int> Pick(List<RecentEntry> list, string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word => word.ToLowerInvariant()).ToArray();
        List<int> picked = [];
        if (words.Length == 0)
        {
            return picked;
        }

        for (var i = 0; i < list.Count && picked.Count < Shown; i++)
        {
            if (list[i].State != Seen.Missing && Array.TrueForAll(words, word => list[i].NameLower.Contains(word, StringComparison.Ordinal)))
            {
                picked.Add(i);
            }
        }

        return picked;
    }

    /// <summary>Open's rows without a file hit a recent row already shows (<c>compose_open</c>). Paths compare exactly: Linux names are case-sensitive.</summary>
    public static List<Item> WithoutRepeats(List<Item> rows)
    {
        var recent = rows.Where(row => row.Source == "recent").Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        return recent.Count == 0 ? rows : [.. rows.Where(row => row.Source != "files" || !recent.Contains(row.Id))];
    }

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
            stamp = null;
            entries = [];
        }
    }

    /// <inheritdoc />
    public async Task Prepare(Input input, CancellationToken cancellationToken)
    {
        if (input.Text.Trim().Length == 0)
        {
            return;
        }

        await Task.Run(Refresh, cancellationToken).ConfigureAwait(false);
        await Task.Run(() => Check(input.Text), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        lock (gate)
        {
            var picked = Pick(entries, input.Text);
            var items = new Item[picked.Count];
            for (var rank = 0; rank < picked.Count; rank++)
            {
                var entry = entries[picked[rank]];
                items[rank] = new Item("file:" + entry.Path, entry.State == Seen.Folder ? ItemKind.Folder : ItemKind.File, entry.Name, "recent")
                {
                    Subtitle = Path.GetDirectoryName(entry.Path) ?? string.Empty,
                    Score = TopScore - (0.01f * rank),
                    Actions = [ActionKind.Primary, ActionKind.Location, ActionKind.CopyPath],
                    Payload = new JsonObject { ["path"] = entry.Path },
                };
            }

            return items;
        }
    }

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (item.Payload?["path"] is not JsonValue value || !value.TryGetValue<string>(out var path))
        {
            throw FeatureException.Other("no recent file");
        }

        if (!File.Exists(path) && !Directory.Exists(path))
        {
            throw FeatureException.Other("This file is no longer there");
        }

        string? error;
        if (action.Kind == ActionKind.Primary)
        {
            error = launcher.Start(["xdg-open", path], null);
        }
        else if (action.Kind == ActionKind.Location)
        {
            error = Path.GetDirectoryName(path) is { Length: > 0 } folder ? launcher.Start(["xdg-open", folder], null) : "Flick cannot find where this is";
        }
        else
        {
            throw FeatureException.Other("unsupported action");
        }

        return error is null ? Task.FromResult<Outcome>(new Outcome.HideLauncher()) : throw FeatureException.Other($"Could not open the file: {error}");
    }

    // Reads the list again when the file's time stamp changed; a missing or unreadable file gives an empty list.
    private void Refresh()
    {
        DateTime? known;
        lock (gate)
        {
            if (!active)
            {
                return;
            }

            known = stamp;
        }

        DateTime? now = File.Exists(xbelPath) ? File.GetLastWriteTimeUtc(xbelPath) : null;
        if (now is not null && now == known)
        {
            return;
        }

        List<RecentEntry> list = [];
        if (now is not null)
        {
            try
            {
                list = [.. Xbel.Parse(File.ReadAllText(xbelPath), Keep).Select(entry => new RecentEntry(entry.Path))];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Unreadable now: shown as empty until the file changes.
            }
        }

        lock (gate)
        {
            // Stop may have run while the file was read.
            if (active)
            {
                stamp = now;
                entries = list;
            }
        }
    }

    // Looks on disk at the entries text would show, until every one shown has been seen; a gone file makes room for the next.
    private void Check(string text)
    {
        while (true)
        {
            List<RecentEntry> todo;
            lock (gate)
            {
                todo = [.. Pick(entries, text).Select(i => entries[i]).Where(entry => entry.State == Seen.Unknown)];
            }

            if (todo.Count == 0)
            {
                return;
            }

            foreach (var entry in todo)
            {
                var seen = Directory.Exists(entry.Path) ? Seen.Folder : File.Exists(entry.Path) ? Seen.File : Seen.Missing;
                lock (gate)
                {
                    entry.State = seen;
                }
            }
        }
    }
}

/// <summary>One recent file held by <see cref="RecentFeature"/>.</summary>
internal sealed class RecentEntry
{
    /// <summary>An entry for <paramref name="path"/>, not yet looked at.</summary>
    public RecentEntry(string path)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path));
        NameLower = Name.ToLowerInvariant();
    }

    /// <summary>Absolute path.</summary>
    public string Path { get; }

    /// <summary>File name, the row's title.</summary>
    public string Name { get; }

    /// <summary>The name lower-cased, for matching.</summary>
    public string NameLower { get; }

    /// <summary>What the disk said; changed under the feature's lock.</summary>
    public RecentFeature.Seen State { get; set; }
}
