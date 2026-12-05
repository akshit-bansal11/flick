using System.Text.Json.Nodes;

namespace Flick;

/// <summary>What the Find feature needs from the machine besides the disk it scans.</summary>
/// <param name="Home">The user's home folder.</param>
/// <param name="UserDirs">The folders of <c>user-dirs.dirs</c> (see <see cref="FindRoots.ParseUserDirs"/>); read once per scan, off the keystroke path.</param>
/// <param name="Watch">The change watcher, or null for none (the index is then rebuilt on a timer).</param>
/// <param name="PollEvery">How often the index is rebuilt when nothing watches the disk, because there is no watcher or its start failed (for example the inotify limit).</param>
internal sealed record FindEnvironment(string Home, Func<IReadOnlyDictionary<string, string>> UserDirs, WatchFactory? Watch, TimeSpan PollEvery);

/// <summary>
/// File search for Open mode (<c>/</c>). A background scan builds the index, a file watcher keeps it current, and <see cref="Stop"/> ends
/// both: off means no scan, no watcher, no timer and no memory held. The match itself runs in <see cref="Prepare"/>; <see cref="Query"/>
/// only reads its result.
/// </summary>
internal sealed class FindFeature(IProcessLauncher launcher, FindEnvironment environment, Action<string>? log = null) : IFeature
{
    /// <summary>Hits fetched per query.</summary>
    public const int Fetch = 20;

    // A burst of changes (a build, a checkout) is cheaper to take in by one rescan than one by one; at most one in five minutes.
    private const int RescanAfterChanges = 2000;
    private const long RescanSpacingMs = 300_000;

    private readonly Lock gate = new();
    private bool running;
    private int generation;
    private TaskScope? scope;
    private IDisposable? watch;
    private bool scanning;
    private long scannedAt;
    private (string Key, IReadOnlyList<Item> Items)? cached;

    /// <summary>The index; tests and the natural-language finder read it directly.</summary>
    public FileIndex Index { get; } = new();

    /// <inheritdoc />
    public string Id => "files";

    /// <inheritdoc />
    public string Title => "Files";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Find files and folders by name in your folders.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Find];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        var config = ctx.Config.Current;
        if (!config.Modes.Find.Enabled)
        {
            return;
        }

        var skip = new SkipMatcher([.. SkipMatcher.Builtin, .. config.Apps.Skip]);
        var mode = config.Modes.Find;
        int mine;
        lock (gate)
        {
            running = true;
            scope = ctx.Tasks;
            mine = ++generation;
        }

        ctx.Tasks.Spawn(token => Build(mode, skip, mine, token));
    }

    /// <inheritdoc />
    public void Stop()
    {
        IDisposable? handle;
        lock (gate)
        {
            running = false;
            generation++;
            scope = null;
            cached = null;
            scanning = false;
            handle = watch;
            watch = null;
        }

        handle?.Dispose();
        Index.Clear();
    }

    /// <inheritdoc />
    public Task Prepare(Input input, CancellationToken cancellationToken)
    {
        var text = input.Text.Trim();
        bool on;
        lock (gate)
        {
            on = running;
        }

        if (input.Mode != SearchMode.Find || text.Length == 0 || !on)
        {
            return Task.CompletedTask;
        }

        var hits = Index.Find(text, Fetch, cancellationToken);
        var ceiling = Math.Max(hits.Count == 0 ? 0 : hits.Max(h => h.Score), new FuzzyMatcher().PerfectScore(text));
        IReadOnlyList<Item> items = [.. hits.Select(hit => Row(hit, ceiling > 0 ? AppIndex.CeilScore * hit.Score / ceiling : 0f))];
        lock (gate)
        {
            if (running)
            {
                cached = (text, items);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        var text = input.Text.Trim();
        lock (gate)
        {
            return input.Mode == SearchMode.Find && running && cached is { } hit && hit.Key == text ? hit.Items : [];
        }
    }

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (item.Payload?["path"] is not JsonValue value || !value.TryGetValue<string>(out var path))
        {
            throw FeatureException.Other("This file has no path");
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

        return error is null ? Task.FromResult<Outcome>(new Outcome.HideLauncher()) : throw FeatureException.Other(error);
    }

    /// <summary>What a watcher event means for the index: the entry now at <paramref name="path"/>, or its removal. Null for a path outside the roots, a hidden or excluded one, or a root itself.</summary>
    internal static FileChange? Change(string path, IReadOnlyList<FileRoot> roots, SkipMatcher skip)
    {
        var root = roots.Where(r => path.StartsWith(r.Path + "/", StringComparison.Ordinal)).MaxBy(r => r.Path.Length);
        if (root is null)
        {
            return null;
        }

        var parts = path[(root.Path.Length + 1)..].Split('/');
        if (parts.Any(p => p.Length == 0 || p[0] == '.'))
        {
            return null;
        }

        var folder = root.Path;
        for (var at = 0; at < parts.Length - 1; at++)
        {
            folder += "/" + parts[at];
            if (skip.ExcludesDir(folder))
            {
                return null;
            }
        }

        var isDir = Directory.Exists(path) && new DirectoryInfo(path).LinkTarget is null;
        if (!isDir && !File.Exists(path) && !Directory.Exists(path))
        {
            return new FileChange.Remove(path);
        }

        return isDir && skip.ExcludesDir(path) ? null : new FileChange.Upsert(path, isDir);
    }

    private static Item Row(FileHit hit, float score) =>
        new($"file:{hit.Where}", hit.IsDir ? ItemKind.Folder : ItemKind.File, hit.Name, "files")
        {
            Subtitle = hit.Parent,
            Icon = new IconRef.Glyph(hit.IsDir ? "▸" : "▫"),
            Score = score,
            Actions = [ActionKind.Primary, ActionKind.Location, ActionKind.CopyPath],
            Payload = new JsonObject { ["path"] = hit.Where },
        };

    private bool IsCurrent(int mine)
    {
        lock (gate)
        {
            return running && generation == mine;
        }
    }

    private async Task Build(FindModeConfig mode, SkipMatcher skip, int mine, CancellationToken token)
    {
        var roots = FindRoots.Resolve(mode, environment.Home, environment.UserDirs());
        if (!IsCurrent(mine))
        {
            return;
        }

        var watching = StartWatching(roots, skip, mine);
        Rescan(roots, skip, mine, token);

        // Nothing watches the disk: look again now and then. The loop ends with the scope.
        while (!watching && IsCurrent(mine))
        {
            await Task.Delay(environment.PollEvery, token).ConfigureAwait(false);
            Rescan(roots, skip, mine, token);
        }
    }

    // Scans in the calling thread and publishes the result unless the feature stopped meanwhile.
    private void Rescan(IReadOnlyList<FileRoot> roots, SkipMatcher skip, int mine, CancellationToken token)
    {
        lock (gate)
        {
            if (!running || generation != mine || scanning)
            {
                return;
            }

            scanning = true;
        }

        FileStore? store;
        try
        {
            store = FileScanner.Scan(roots, skip, () => token.IsCancellationRequested || !IsCurrent(mine));
        }
        finally
        {
            lock (gate)
            {
                scanning = false;
                scannedAt = Environment.TickCount64;
            }
        }

        if (store is not null && IsCurrent(mine))
        {
            Index.Replace(store);
            log?.Invoke($"Find indexed {store.Count} entries in {roots.Count} folders");
        }
    }

    private bool StartWatching(List<FileRoot> roots, SkipMatcher skip, int mine)
    {
        if (environment.Watch is not { } start || roots.Count == 0)
        {
            return false;
        }

        var handle = start([.. roots.Select(r => r.Path)], events => Handle(events, roots, skip, mine));
        if (handle is null)
        {
            log?.Invoke("Find cannot watch the folders (the watch limit may be reached); it rescans on a timer instead");
            return false;
        }

        lock (gate)
        {
            if (running && generation == mine)
            {
                watch = handle;
                return true;
            }
        }

        handle.Dispose();
        return false;
    }

    private void Handle(IReadOnlyList<FsEvent> events, IReadOnlyList<FileRoot> roots, SkipMatcher skip, int mine)
    {
        if (!IsCurrent(mine))
        {
            return;
        }

        List<FileChange> changes = [];
        var overflow = false;
        foreach (var change in events)
        {
            overflow |= change.Overflow;
            if (!change.Overflow && Change(change.Where, roots, skip) is { } found)
            {
                changes.Add(found);
            }
        }

        Index.Apply(changes);
        TaskScope? due = null;
        lock (gate)
        {
            var spaced = Environment.TickCount64 - scannedAt >= RescanSpacingMs;
            if (running && generation == mine && spaced && !scanning && (overflow || Index.PendingChanges >= RescanAfterChanges))
            {
                due = scope;
            }
        }

        // ponytail: a burst of changes triggers one full rescan, at most every five minutes; patching the store in place would avoid the walk.
        due?.Spawn(token =>
        {
            Rescan([.. roots], skip, mine, token);
            return Task.CompletedTask;
        });
    }
}
