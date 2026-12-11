using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Flick;

/// <summary>
/// The natural-language finder (ADR-005, <c>crates/features/src/nlfind/mod.rs</c>). A plain-language phrase typed after <c>/</c> is parsed
/// offline, matched against the file index, and opened only when the winner is clear and of an allowlisted type. Otherwise the decision
/// engines the user turned on (all off by default) may pick; they get file names and parent folders only, never contents. Else the
/// candidates are listed. A phrase that opened a file is remembered in the store's NL cache (not one naming relative dates, which mean
/// something else later), so the same phrase opens the same file next time without a search. Only the cheap
/// <see cref="NlParser.IsNatural"/> check runs on the keystroke path.
/// </summary>
/// <param name="index">The Find index (<see cref="FindFeature.Index"/>).</param>
/// <param name="launcher">Opens the chosen file.</param>
/// <param name="home">The user's home folder.</param>
/// <param name="userDirs">The folders of <c>user-dirs.dirs</c>, read when a phrase names a folder.</param>
/// <param name="engines">The engines the config enables (<see cref="DecisionEngines.Build"/>), built per phrase.</param>
/// <param name="today">The current day; tests pin it.</param>
/// <param name="realFile">The auto-open gate, <see cref="AutoOpenTarget"/>; tests replace it.</param>
internal sealed class NlFindFeature(
    FileIndex index,
    IProcessLauncher launcher,
    string home,
    Func<IReadOnlyDictionary<string, string>> userDirs,
    Func<AppConfig, IReadOnlyList<IDecisionEngine>> engines,
    Func<DateOnly>? today = null,
    Func<string, string?>? realFile = null) : IFeature
{
    /// <summary>Lowest match score the parser alone may open.</summary>
    public const int AutoMinScore = 80;

    /// <summary>The winner must beat the runner-up by this factor to open.</summary>
    public const double Lead = 1.1;

    /// <summary>Hits listed per folder the phrase names (or in all for none).</summary>
    public const int Fetch = 20;

    /// <summary>Hits taken from the index before the filters run.</summary>
    public const int FetchUnfiltered = 400;

    private readonly Lock gate = new();
    private ConfigBox? config;
    private IStore? store;

    /// <inheritdoc />
    public string Id => "nlfind";

    /// <inheritdoc />
    public string Title => "Natural-language finder";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Find files by describing them. Opens only a clear winner of a safe type; engines are optional.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Find];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        lock (gate)
        {
            config = ctx.Config;
            store = ctx.Store;
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (gate)
        {
            config = null;
            store = null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        var text = input.Text.Trim();
        lock (gate)
        {
            if (config is null)
            {
                return [];
            }
        }

        if (input.Mode != SearchMode.Find || !NlParser.IsNatural(text))
        {
            return [];
        }

        return
        [
            new Item("nlfind:run", ItemKind.Command, $"Find: {text}", "nlfind")
            {
                Subtitle = "Plain-language search · Enter",
                Score = 1f,
                Actions = [ActionKind.Primary],
                Payload = new JsonObject { ["text"] = text },
            },
        ];
    }

    /// <inheritdoc />
    public async Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        ConfigBox? live;
        IStore? cache;
        lock (gate)
        {
            live = config;
            cache = store;
        }

        if (live is null)
        {
            throw FeatureException.Other("natural-language finder is off");
        }

        if (item.Payload?["text"] is not JsonValue value || !value.TryGetValue<string>(out var text))
        {
            throw FeatureException.Other("missing phrase");
        }

        var settings = live.Current;
        var gateFile = realFile ?? AutoOpenTarget;
        var parsed = NlParser.Parse(text, (today ?? Today)());

        // A relative-date phrase ("last week") means something different later: never cached.
        var key = CacheKey(text);
        if (parsed.Modified is not null)
        {
            cache = null;
        }

        if (cache is not null && await Task.Run(() => Cached(cache, key, gateFile), cancellationToken).ConfigureAwait(false) is { } remembered)
        {
            return Open(remembered);
        }

        var hits = await Task.Run(() => Search(parsed, cancellationToken), cancellationToken).ConfigureAwait(false);

        int? chosen = ClearWinner(hits) ? 0 : null;
        var engine = "parser";
        double? confidence = null;
        if (chosen is null && hits.Count > 1)
        {
            var question = DecisionEngines.Question(text, hits.Select(hit => new Candidate(hit.Name, hit.Parent)), settings.Decision.Candidates);
            var answer = await DecisionEngines.Pick(
                engines(settings), question, settings.Decision.Threshold, i => NlParser.MayAutoOpen(ExtensionOf(hits[i])), cancellationToken).ConfigureAwait(false);
            chosen = answer?.Index;
            engine = answer?.Engine ?? engine;
            confidence = answer?.P;
        }

        // The gate runs on the real file: a link named x.pdf that leads to a program is listed, never opened.
        if (chosen is { } at && gateFile(hits[at].Where) is { } target)
        {
            cache?.NlCachePut(new NlCacheEntry(key, text, hits[at].Where, engine, confidence));
            return Open(target);
        }

        return new Outcome.ShowItems([.. hits.Select(hit => FindFeature.Row(hit, 0f))]);
    }

    /// <summary>Stage 1: a clear winner of an allowlisted type.</summary>
    internal static bool ClearWinner(IReadOnlyList<FileHit> hits)
    {
        if (hits.Count == 0)
        {
            return false;
        }

        var top = hits[0];
        var ahead = hits.Count < 2 || top.Score >= hits[1].Score * Lead;
        return !top.IsDir && top.Score >= AutoMinScore && ahead && NlParser.MayAutoOpen(ExtensionOf(top));
    }

    /// <summary>
    /// The real file an automatic open may launch: links followed, an existing file (not a folder) whose own extension passes
    /// <see cref="NlParser.MayAutoOpen"/>. Null means list the candidates instead. The check runs on the target, not the name.
    /// </summary>
    public static string? AutoOpenTarget(string path)
    {
        try
        {
            var info = new FileInfo(path);
            var real = info.LinkTarget is null ? info.FullName : info.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
            return real is not null && File.Exists(real) && !Directory.Exists(real) && NlParser.MayAutoOpen(NlParser.Extension(Path.GetFileName(real)))
                ? real
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A link loop or a folder that cannot be read: nothing opens.
            return null;
        }
    }

    /// <summary>
    /// Runs the parsed filters over the index: the name words through the matcher (or every entry when there are none), then the types, the
    /// named folders (by path) and the modified days. Best score first, then the newest.
    /// </summary>
    internal List<FileHit> Search(ParsedPhrase parsed, CancellationToken cancellationToken)
    {
        var dirs = parsed.Roots.Count == 0 ? ReadOnlyDictionary<string, string>.Empty : userDirs();
        List<string> folders = [.. parsed.Roots.Select(root => FindRoots.KnownFolder(root.ToString(), home, dirs)).Distinct(StringComparer.Ordinal)];

        // Cheapest first: the name, then the path, then a stat of the file.
        bool Keep(FileHit hit) =>
            (parsed.Exts.Count == 0 || (!hit.IsDir && parsed.Exts.Contains(NlParser.Extension(hit.Name).ToLowerInvariant())))
            && (folders.Count == 0 || folders.Exists(folder => hit.Where.StartsWith(folder + "/", StringComparison.Ordinal)))
            && (parsed.Modified is not { } range || InRange(DateOnly.FromDateTime(File.GetLastWriteTime(hit.Where)), range));

        var text = string.Join(' ', parsed.Terms);

        // ponytail: the index holds no modified times, so a date filter stats each candidate, and a phrase of filters alone walks the whole
        // index; store the times in FileStore if date-only phrases prove slow.
        var found = text.Length > 0 ? index.Find(text, FetchUnfiltered, cancellationToken).Where(Keep) : index.Where(Keep, FetchUnfiltered, cancellationToken);
        return
        [
            .. found
                .Select(hit => (Hit: hit, Modified: File.GetLastWriteTimeUtc(hit.Where)))
                .OrderByDescending(entry => entry.Hit.Score)
                .ThenByDescending(entry => entry.Modified)
                .Select(entry => entry.Hit)
                .DistinctBy(hit => hit.Where, StringComparer.Ordinal)
                .Take(Fetch * Math.Max(1, folders.Count)),
        ];
    }

    /// <summary>The NL cache key of a phrase: its words lowercased, joined by one space.</summary>
    internal static string CacheKey(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word => word.ToLowerInvariant()));

    // The remembered file for `key` when it still passes the auto-open gate (then refreshed in the cache); null otherwise. Blocks on SQLite.
    private static string? Cached(IStore cache, string key, Func<string, string?> gateFile)
    {
        NlCacheEntry? entry;
        try
        {
            entry = cache.NlCacheGet(key);
        }
        catch (Exception e) when (e is SqliteException or ObjectDisposedException or InvalidOperationException)
        {
            // A cache that cannot be read is a miss.
            return null;
        }

        if (entry is null || gateFile(entry.ChosenPath) is not { } target)
        {
            return null;
        }

        cache.NlCachePut(entry);
        return target;
    }

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);

    private Outcome.HideLauncher Open(string target)
    {
        var error = launcher.Start(["xdg-open", target], null);
        return error is null ? new Outcome.HideLauncher() : throw FeatureException.Other(error);
    }
    private static bool InRange(DateOnly day, DateRange range) => day >= range.Start && day <= range.End;

    private static string ExtensionOf(FileHit hit) => hit.IsDir ? string.Empty : NlParser.Extension(hit.Name);
}
