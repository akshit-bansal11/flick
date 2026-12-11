using System.Collections;
using Flick.Toml;
using Tomlyn.Model;

namespace Flick;

/// <summary>Lifecycle state of one feature.</summary>
internal enum FeatureState
{
    /// <summary>Known, not yet started or stopped by config.</summary>
    Registered,

    /// <summary><c>Start</c> running.</summary>
    Starting,

    /// <summary>Started; queried on every keystroke.</summary>
    Running,

    /// <summary><c>Stop</c> running.</summary>
    Stopping,

    /// <summary>Off; holds no tasks.</summary>
    Stopped,

    /// <summary><c>Start</c> failed; skipped by queries.</summary>
    Failed,

    /// <summary>The session cannot run it (<see cref="IFeature.Availability"/>); never started, the reason shows in Settings.</summary>
    Unavailable,
}

/// <summary>What the Features page shows for one feature.</summary>
internal sealed record FeatureView(
    string Id,
    string Title,
    string VersionTag,
    string Summary,
    bool Enabled,
    FeatureState Status,
    string? Error,
    SettingsSchema Schema,
    TomlTable Options);

/// <summary>Which features a query draws from.</summary>
internal abstract record FeatureSel
{
    /// <summary>No feature.</summary>
    public static FeatureSel None { get; } = new NoneSel();

    /// <summary>Every running feature whose modes include the request mode.</summary>
    public static FeatureSel All { get; } = new AllSel();

    /// <summary>Only the listed feature ids (still filtered by mode and running state).</summary>
    public static FeatureSel Ids(params string[] ids) => new IdsSel(ids);

    internal bool Picks(IFeature feature, Input input) =>
        feature.Modes.Contains(input.Mode)
        && this switch
        {
            AllSel => true,
            IdsSel sel => sel.Selected.Contains(feature.Id),
            _ => false,
        };

    private sealed record NoneSel : FeatureSel;

    private sealed record AllSel : FeatureSel;

    private sealed record IdsSel(IReadOnlyList<string> Selected) : FeatureSel;
}

/// <summary>
/// Owns all features. Toggles are serialized by a semaphore; the keystroke path reads an immutable snapshot of the running features
/// and never waits.
/// </summary>
internal sealed class FeatureRegistry : IDisposable
{
    private sealed class Entry(IFeature feature)
    {
        public IFeature Feature { get; } = feature;

        public FeatureState State { get; set; } = FeatureState.Registered;

        public TaskScope? Scope { get; set; }

        public string? Error { get; set; }
    }

    private sealed record Snapshot(IFeature[] Running, string[] Known);

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<Entry> entries = [];
    private Snapshot snapshot = new([], []);

    private static bool Wanted(AppConfig config, IFeature feature) =>
        config.Features.TryGetValue(feature.Id, out var table) && table.TryGetValue("enabled", out var enabled) && enabled is bool on
            ? on
            : feature.DefaultEnabled;

    private static string Cell(TomlTable table, string key) => Show(table.TryGetValue(key, out var value) ? value : null);

    private void Publish() =>
        Volatile.Write(ref snapshot, new Snapshot(
            [.. entries.Where(e => e.State == FeatureState.Running).Select(e => e.Feature)],
            [.. entries.Select(e => e.Feature.Id)]));

    private Entry Find(string id) => entries.Find(e => e.Feature.Id == id) ?? throw FeatureException.Unknown(id);

    /// <summary>Runs <c>Start</c> in a fresh child scope. A failed start has its scope shut down.</summary>
    private static async Task StartAsync(Entry entry, FeatureCtx ctx)
    {
        entry.State = FeatureState.Starting;
        var scope = ctx.Tasks.Child();
        try
        {
            entry.Feature.Start(ctx with { Tasks = scope });
            entry.State = FeatureState.Running;
            entry.Scope = scope;
            entry.Error = null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            entry.State = FeatureState.Failed;
            entry.Error = e.Message;
            await scope.ShutdownAsync().ConfigureAwait(false);
            scope.Dispose();
        }
    }

    private static async Task StopAsync(Entry entry)
    {
        entry.State = FeatureState.Stopping;
        entry.Feature.Stop();
        if (entry.Scope is { } scope)
        {
            entry.Scope = null;
            await scope.ShutdownAsync().ConfigureAwait(false);
            scope.Dispose();
        }

        entry.Error = null;
        entry.State = FeatureState.Stopped;
    }

    /// <summary>Adds a feature in the <see cref="FeatureState.Registered"/> state, or <see cref="FeatureState.Unavailable"/> when it cannot work here.</summary>
    public async Task Register(IFeature feature)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var entry = new Entry(feature);
            if (!feature.Availability.IsAvailable)
            {
                entry.State = FeatureState.Unavailable;
                entry.Error = feature.Availability.Reason;
            }

            entries.Add(entry);
            Publish();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Starts features the config enables and stops those it disables. Failed features are left alone unless disabled.</summary>
    public async Task ApplyConfig(AppConfig config, FeatureCtx ctx)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var entry in entries)
            {
                switch (Wanted(config, entry.Feature), entry.State)
                {
                    case (true, FeatureState.Registered or FeatureState.Stopped):
                        await StartAsync(entry, ctx).ConfigureAwait(false);
                        break;
                    case (false, FeatureState.Running or FeatureState.Failed):
                        await StopAsync(entry).ConfigureAwait(false);
                        break;
                    case (false, FeatureState.Registered):
                        entry.State = FeatureState.Stopped;
                        break;
                    default:
                        break;
                }
            }

            Publish();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Turns one feature on or off. Returns the updated config for the caller to persist.</summary>
    public async Task<AppConfig> SetEnabled(string id, bool on, FeatureCtx ctx)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var entry = Find(id);
            var config = ctx.Config.Update(c =>
            {
                var table = c.Features.TryGetValue(id, out var existing) ? existing : new TomlTable();
                table["enabled"] = on;
                c.Features[id] = table;
            });
            switch (on, entry.State)
            {
                case (true, FeatureState.Registered or FeatureState.Stopped or FeatureState.Failed):
                    await StartAsync(entry, ctx).ConfigureAwait(false);
                    break;
                case (false, FeatureState.Running or FeatureState.Failed):
                    await StopAsync(entry).ConfigureAwait(false);
                    break;
                case (false, FeatureState.Registered):
                    entry.State = FeatureState.Stopped;
                    break;
                default:
                    break;
            }

            Publish();
            return config;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Validates and applies new options (<c>enabled</c> is kept). Restarts only when the feature says so. Returns the updated config for
    /// the caller to persist.
    /// </summary>
    public async Task<AppConfig> SetOptions(string id, TomlTable options, FeatureCtx ctx)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var entry = Find(id);
            SchemaCheck.Validate(entry.Feature.SettingsSchema, options);
            var table = new TomlTable();
            foreach (var (key, value) in options)
            {
                table[key] = value;
            }

            var old = ctx.Options(id);
            if (old.TryGetValue("enabled", out var enabled))
            {
                table["enabled"] = enabled;
            }

            var changed = old.Keys.Union(table.Keys).Where(key => Cell(old, key) != Cell(table, key)).Order(StringComparer.Ordinal).ToList();
            var config = ctx.Config.Update(c => c.Features[id] = table);
            if (entry.State == FeatureState.Running && entry.Feature.NeedsRestart(changed))
            {
                await StopAsync(entry).ConfigureAwait(false);
                await StartAsync(entry, ctx).ConfigureAwait(false);
            }

            Publish();
            return config;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Stops and starts a running feature so it reads the config again (Find after its folders change). Anything else is left alone.</summary>
    public async Task Restart(string id, FeatureCtx ctx)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var entry = Find(id);
            if (entry.State == FeatureState.Running)
            {
                await StopAsync(entry).ConfigureAwait(false);
                await StartAsync(entry, ctx).ConfigureAwait(false);
            }

            Publish();
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>A value as comparable text; tables and lists compare by content.</summary>
    private static string Show(object? value) => value switch
    {
        null or string => TomlFlat.Render(value),
        TomlTable table => "{" + string.Join(", ", table.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + Show(pair.Value))) + "}",
        IEnumerable items => "[" + string.Join(", ", items.Cast<object?>().Select(Show)) + "]",
        _ => TomlFlat.Render(value),
    };

    /// <summary>Whether a feature with this id is registered (running, stopped, failed or unavailable). Lock-free.</summary>
    public bool Knows(string id) => Volatile.Read(ref snapshot).Known.Contains(id);

    private IFeature[] Running => Volatile.Read(ref snapshot).Running;

    /// <summary>Items from running features whose modes include <c>input.Mode</c> and that <paramref name="sel"/> selects. Sync.</summary>
    public List<Item> QuerySel(Input input, FeatureSel sel) => [.. Running.Where(f => sel.Picks(f, input)).SelectMany(f => f.Query(input))];

    /// <summary>Awaits <c>Prepare</c> on the features <see cref="QuerySel"/> would ask, so their I/O is done before it.</summary>
    public async Task PrepareSel(Input input, FeatureSel sel, CancellationToken cancellationToken)
    {
        foreach (var feature in Running.Where(f => sel.Picks(f, input)))
        {
            await feature.Prepare(input, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Items from all running features whose modes include <c>input.Mode</c>.</summary>
    public List<Item> QueryAll(Input input) => QuerySel(input, FeatureSel.All);

    /// <summary>Sum of running features' rank boosts for <paramref name="item"/>.</summary>
    public float RankBoostAll(Input input, Item item) => Running.Where(f => f.Modes.Contains(input.Mode)).Sum(f => f.RankBoost(input, item));

    /// <summary>Tells running features the user chose <paramref name="item"/>.</summary>
    public void OnChosenAll(Input input, Item item)
    {
        foreach (var feature in Running)
        {
            feature.OnChosen(input, item);
        }
    }

    /// <summary>Ids of the running features, in registration order. Lock-free.</summary>
    public IReadOnlyList<string> RunningIds() => [.. Running.Select(f => f.Id)];

    /// <summary>Looks up a running feature by id, for <c>Execute</c>.</summary>
    public IFeature? Get(string id) => Running.FirstOrDefault(f => f.Id == id);

    /// <summary>One view per feature, in registration order.</summary>
    public async Task<IReadOnlyList<FeatureView>> Views(AppConfig config)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return [.. entries.Select(e => new FeatureView(
                e.Feature.Id,
                e.Feature.Title,
                e.Feature.VersionTag,
                e.Feature.Summary,
                e.State is FeatureState.Running or FeatureState.Starting or FeatureState.Failed,
                e.State,
                e.Error,
                e.Feature.SettingsSchema,
                config.Features.TryGetValue(e.Feature.Id, out var options) ? options : new TomlTable()))];
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The number of running features and of all features.</summary>
    public async Task<(int Running, int Total)> OnCount()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return (entries.Count(e => e.State == FeatureState.Running), entries.Count);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Releases the lock. Call <see cref="StopAll"/> first; this does not stop features.</summary>
    public void Dispose() => gate.Dispose();

    /// <summary>Stops every feature (app quit).</summary>
    public async Task StopAll()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var entry in entries.Where(e => e.State is FeatureState.Running or FeatureState.Failed))
            {
                await StopAsync(entry).ConfigureAwait(false);
            }

            Publish();
        }
        finally
        {
            gate.Release();
        }
    }
}
