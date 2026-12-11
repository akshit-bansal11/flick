using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Flick;

/// <summary>
/// Frecency ranking (<c>crates/features/src/frecency/mod.rs</c>): a rank boost from how often and how recently an item was run, plus
/// per-prefix learning. It lists no rows; the bar adds <see cref="RankBoost"/> to every result and calls <see cref="OnChosen"/> when a pick
/// hides the bar. Off means pure match order, because the registry stops calling the hooks. Scores live in memory, loaded from the store at
/// start; launches are written through the store's write-behind queue. Without a store it ranks from this run's picks only.
/// </summary>
/// <param name="clock">Unix ms now; tests pin it.</param>
internal sealed class FrecencyFeature(Func<long>? clock = null) : IFeature
{
    // Most prefixes kept in memory. Misses (null) are evicted first, then the map is cleared; anything dropped is re-read from the store.
    private const int PrefixCap = 512;

    private readonly Lock gate = new();
    private readonly Dictionary<string, (double Score, long LastMs)> scores = new(StringComparer.Ordinal);

    // Lowercased prefix to remembered item key. Null means looked up, nothing learned.
    private readonly Dictionary<string, string?> prefixes = new(StringComparer.Ordinal);
    private IStore? store;
    private TaskScope? tasks;
    private double halfLife = Frecency.DefaultHalfLifeDays;
    private bool learning = true;
    private int generation;

    /// <inheritdoc />
    public string Id => "frecency";

    /// <inheritdoc />
    public string Title => "Frecency ranking";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Ranks by how often and how recently you used something, and learns per typed prefix.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command, SearchMode.Find];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema { get; } = new(
    [
        new Field("half_life_days", "Half-life (days)", new FieldKind.Number(1, 90, 1))
        {
            Help = "How fast old launches stop counting.",
            Default = JsonValue.Create(7),
            Restart = true,
        },
        new Field("learning", "Learn from typed prefixes", new FieldKind.Bool())
        {
            Help = "Remember which result you pick for what you type.",
            Default = JsonValue.Create(true),
            Restart = true,
        },
    ]);

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        var options = ctx.Options(Id);
        SchemaCheck.Validate(SettingsSchema, options);
        var days = options.TryGetValue("half_life_days", out var raw)
            ? raw switch
            {
                long whole => whole,
                double real => (long)real,
                _ => Frecency.DefaultHalfLifeDays,
            }
            : Frecency.DefaultHalfLifeDays;
        days = Math.Clamp(days, 1, 90);
        var learn = !options.TryGetValue("learning", out var flag) || flag is not false;
        ctx.Store?.SetHalfLifeDays((int)days);
        int started;
        lock (gate)
        {
            scores.Clear();
            prefixes.Clear();
            store = ctx.Store;
            tasks = ctx.Tasks;
            halfLife = days;
            learning = learn;
            started = ++generation;
        }

        if (ctx.Store is { } saved)
        {
            // Spawn already runs on the pool, off the caller's thread.
            ctx.Tasks.Spawn(_ =>
            {
                Load(saved, started);
                return Task.CompletedTask;
            });
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (gate)
        {
            generation++;
            store = null;
            tasks = null;
            scores.Clear();
            prefixes.Clear();
        }
    }

    /// <summary>Deletes stored history and learned prefixes, and the in-memory copies. Backs the <c>clear_history</c> button.</summary>
    public void ClearHistory()
    {
        IStore? saved;
        lock (gate)
        {
            saved = store;
            scores.Clear();
            prefixes.Clear();
        }

        saved?.Clear(ClearScope.Frecency);
    }

    /// <summary>Never returns rows; it only warms the prefix cache for this keystroke's text.</summary>
    public IReadOnlyList<Item> Query(Input input)
    {
        if (input.Text.Length > 0)
        {
            EnsurePrefix(input.Text.ToLowerInvariant());
        }

        return [];
    }

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken) =>
        throw FeatureException.Other("frecency has no items");

    /// <inheritdoc />
    public float RankBoost(Input input, Item item)
    {
        var now = Now();
        lock (gate)
        {
            var known = scores.TryGetValue(item.Id, out var saved);
            var chosen = learning && input.Text.Length > 0 && prefixes.TryGetValue(input.Text.ToLowerInvariant(), out var key) && key == item.Id;
            return Frecency.Boost(known ? saved.Score : null, saved.LastMs, now, halfLife, chosen);
        }
    }

    /// <inheritdoc />
    public void OnChosen(Input input, Item item)
    {
        if (Frecency.IsPrivateSource(item.Source))
        {
            return;
        }

        var now = Now();
        string? prefix;
        IStore? saved;
        lock (gate)
        {
            var known = scores.TryGetValue(item.Id, out var old);
            scores[item.Id] = (Frecency.AfterLaunch(known ? old.Score : null, old.LastMs, now, halfLife), now);
            prefix = learning && input.Text.Trim().Length > 0 ? input.Text.ToLowerInvariant() : null;
            if (prefix is not null)
            {
                Put(prefix, item.Id, onlyIfAbsent: false);
            }

            saved = store;
        }

        if (saved is null)
        {
            return;
        }

        saved.RecordLaunch(item.Id, item.Kind.ToString().ToLowerInvariant(), prefix, now);
        if (prefix is not null)
        {
            saved.RecordPrefixChoice(prefix, item.Id, now);
        }
    }

    private long Now() => (clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))();

    private void Load(IStore saved, int started)
    {
        IReadOnlyList<FrecencyRow> rows;
        try
        {
            rows = saved.LoadFrecency();
        }
        catch (Exception e) when (e is SqliteException or ObjectDisposedException or InvalidOperationException)
        {
            // Ranking falls back to this run's picks.
            return;
        }

        lock (gate)
        {
            if (started != generation)
            {
                return;
            }

            // Launches recorded while loading win over older rows.
            foreach (var row in rows)
            {
                scores.TryAdd(row.ItemKey, (row.Score, row.LastUsedMs));
            }
        }
    }

    // Starts a one-off store lookup of the learned choice for `prefix` unless one is cached.
    private void EnsurePrefix(string prefix)
    {
        IStore? saved;
        TaskScope? scope;
        int started;
        lock (gate)
        {
            if (!learning || prefixes.ContainsKey(prefix))
            {
                return;
            }

            // The null marker stops repeat lookups while this one runs; it is the first thing evicted.
            Put(prefix, null, onlyIfAbsent: true);
            saved = store;
            scope = tasks;
            started = generation;
        }

        if (saved is null || scope is null)
        {
            return;
        }

        scope.Spawn(_ =>
        {
            LoadPrefix(saved, prefix, started);
            return Task.CompletedTask;
        });
    }

    private void LoadPrefix(IStore saved, string prefix, int started)
    {
        string? key;
        try
        {
            key = saved.PrefixChoice(prefix);
        }
        catch (Exception e) when (e is SqliteException or ObjectDisposedException or InvalidOperationException)
        {
            return;
        }

        if (key is null)
        {
            return;
        }

        lock (gate)
        {
            if (started == generation)
            {
                Put(prefix, key, onlyIfAbsent: false);
            }
        }
    }

    // Call under `gate`. Inserts `value` (keeping an existing entry when `onlyIfAbsent`) and enforces the cap.
    private void Put(string prefix, string? value, bool onlyIfAbsent)
    {
        if (prefixes.Count >= PrefixCap && !prefixes.ContainsKey(prefix))
        {
            foreach (var miss in prefixes.Where(pair => pair.Value is null).Select(pair => pair.Key).ToList())
            {
                prefixes.Remove(miss);
            }

            if (prefixes.Count >= PrefixCap)
            {
                prefixes.Clear();
            }
        }

        if (onlyIfAbsent)
        {
            prefixes.TryAdd(prefix, value);
        }
        else
        {
            prefixes[prefix] = value;
        }
    }
}
