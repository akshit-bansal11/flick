using System.Text.Json.Nodes;
using Tomlyn.Model;

namespace Flick;

/// <summary>What went wrong in a feature or the registry.</summary>
internal enum FeatureErrorKind
{
    /// <summary><c>Start</c> failed.</summary>
    Start,

    /// <summary>Options failed schema validation.</summary>
    Options,

    /// <summary>A confirm token expired or was reused.</summary>
    ConfirmExpired,

    /// <summary>Text looked like a secret and was blocked.</summary>
    SecretBlocked,

    /// <summary>No feature has this id.</summary>
    Unknown,

    /// <summary>Any other failure, with context.</summary>
    Other,
}

/// <summary>An error a feature or the registry reports. The message is the one shown to the user.</summary>
internal sealed class FeatureException : Exception
{
    private FeatureException(FeatureErrorKind kind, string message)
        : base(message) => Kind = kind;

    /// <summary>Which error this is.</summary>
    public FeatureErrorKind Kind { get; }

    /// <summary><c>Start</c> of feature <paramref name="id"/> failed.</summary>
    public static FeatureException Start(string id, string reason) => new(FeatureErrorKind.Start, $"feature {id} failed to start: {reason}");

    /// <summary>Options failed validation.</summary>
    public static FeatureException Options(string message) => new(FeatureErrorKind.Options, $"invalid options: {message}");

    /// <summary>A confirm token expired or was reused.</summary>
    public static FeatureException ConfirmExpired() => new(FeatureErrorKind.ConfirmExpired, "confirmation expired");

    /// <summary>Text looked like a secret.</summary>
    public static FeatureException SecretBlocked(string why) => new(FeatureErrorKind.SecretBlocked, $"blocked: text looks like a secret ({why})");

    /// <summary>No feature has this id.</summary>
    public static FeatureException Unknown(string id) => new(FeatureErrorKind.Unknown, $"unknown feature {id}");

    /// <summary>Any other failure.</summary>
    public static FeatureException Other(string message) => new(FeatureErrorKind.Other, message);
}

/// <summary>Receives events for the UI.</summary>
internal interface IEventSink
{
    /// <summary>Emits <paramref name="name"/> with <paramref name="payload"/>.</summary>
    void Emit(string name, JsonNode? payload);
}

/// <summary>
/// A cancellable set of tasks owned by one feature run. <see cref="ShutdownAsync"/> cancels them and waits for them to finish, so
/// <see cref="Active"/> is 0 afterwards: that is the guarantee "off means stopped".
/// </summary>
internal sealed class TaskScope : IDisposable
{
    private readonly Lock gate = new();
    private readonly CancellationTokenSource source = new();
    private readonly List<Task> tasks = [];
    private readonly List<TaskScope> children = [];

    /// <summary>True once <see cref="ShutdownAsync"/> or <see cref="CancelAll"/> ran.</summary>
    public bool IsCancelled => source.IsCancellationRequested;

    /// <summary>Number of tasks still running.</summary>
    public int Active
    {
        get
        {
            lock (gate)
            {
                return tasks.Count(task => !task.IsCompleted);
            }
        }
    }

    /// <summary>A scope that is cancelled when this one is. Use once per <c>Start</c>.</summary>
    public TaskScope Child()
    {
        var scope = new TaskScope();
        bool already;
        lock (gate)
        {
            children.Add(scope);
            already = source.IsCancellationRequested;
        }

        if (already)
        {
            scope.CancelAll();
        }

        return scope;
    }

    /// <summary>
    /// Runs <paramref name="body"/> inside this scope; a scope already cancelled runs nothing. The body gets the scope's token and
    /// should stop at it. A body that fails ends only its own task.
    /// </summary>
    public void Spawn(Func<CancellationToken, Task> body)
    {
        lock (gate)
        {
            if (source.IsCancellationRequested)
            {
                return;
            }

            tasks.RemoveAll(task => task.IsCompleted);
            tasks.Add(Task.Run(() => Run(body, source.Token)));
        }
    }

    private static async Task Run(Func<CancellationToken, Task> body, CancellationToken token)
    {
        try
        {
            await body(token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Cancellation is the normal end; any other failure ends this task and nothing else.
        }
    }

    /// <summary>Cancels every task and every child, without waiting.</summary>
    public void CancelAll()
    {
        TaskScope[] nested;
        lock (gate)
        {
            source.Cancel();
            nested = [.. children];
        }

        foreach (var scope in nested)
        {
            scope.CancelAll();
        }
    }

    /// <summary>Releases the cancellation source, and those of the children. Call after <see cref="ShutdownAsync"/>.</summary>
    public void Dispose()
    {
        TaskScope[] nested;
        lock (gate)
        {
            nested = [.. children];
        }

        foreach (var scope in nested)
        {
            scope.Dispose();
        }

        source.Dispose();
    }

    /// <summary>Cancels, then waits until every task of this scope and its children has finished.</summary>
    public async Task ShutdownAsync()
    {
        CancelAll();
        Task[] running;
        TaskScope[] nested;
        lock (gate)
        {
            running = [.. tasks];
            nested = [.. children];
        }

        await Task.WhenAll(running).ConfigureAwait(false);
        foreach (var scope in nested)
        {
            await scope.ShutdownAsync().ConfigureAwait(false);
        }
    }
}

/// <summary>The live config, readable from any thread and edited under a lock.</summary>
internal sealed class ConfigBox(AppConfig config)
{
    private readonly Lock gate = new();

    /// <summary>The current config.</summary>
    public AppConfig Current
    {
        get
        {
            lock (gate)
            {
                return config;
            }
        }
    }

    /// <summary>Edits the config in place and returns it.</summary>
    public AppConfig Update(Action<AppConfig> edit)
    {
        lock (gate)
        {
            edit(config);
            return config;
        }
    }

    /// <summary>Replaces the config with the one <paramref name="next"/> builds from the current one; nothing changes when it throws.</summary>
    public AppConfig Swap(Func<AppConfig, AppConfig> next)
    {
        lock (gate)
        {
            config = next(config);
            return config;
        }
    }
}

/// <summary>Handles given to <see cref="IFeature.Start"/>.</summary>
/// <param name="Config">Live config.</param>
/// <param name="Store">The store; null in tests that need none.</param>
/// <param name="Events">Event channel to the UI.</param>
/// <param name="Tasks">Task scope of this start; spawn background work only through it.</param>
internal sealed record FeatureCtx(ConfigBox Config, IStore? Store, IEventSink Events, TaskScope Tasks)
{
    /// <summary>The <c>[features.id]</c> table, empty when absent.</summary>
    public TomlTable Options(string id) => Config.Current.Features.TryGetValue(id, out var table) ? table : new TomlTable();
}

/// <summary>A launcher module with a toggle. Off means stopped: no tasks, watchers, timers or clients.</summary>
internal interface IFeature
{
    /// <summary>Stable id, also the <c>[features.id]</c> key.</summary>
    string Id { get; }

    /// <summary>Name on the Features page.</summary>
    string Title { get; }

    /// <summary>Version tag such as <c>v0.0.1</c>.</summary>
    string VersionTag { get; }

    /// <summary>One line for the Features page.</summary>
    string Summary { get; }

    /// <summary>Whether it starts enabled when config has no entry.</summary>
    bool DefaultEnabled { get; }

    /// <summary>Modes in which <see cref="Query"/> is called.</summary>
    IReadOnlyList<SearchMode> Modes { get; }

    /// <summary>Options, driving the generated options page.</summary>
    SettingsSchema SettingsSchema { get; }

    /// <summary>Whether it works on this session; an unavailable feature is never started and the page shows its reason.</summary>
    Availability Availability => Availability.Yes;

    /// <summary>Precompute here; spawn background work only through <c>ctx.Tasks</c>.</summary>
    void Start(FeatureCtx ctx);

    /// <summary>Idempotent; drops everything held.</summary>
    void Stop();

    /// <summary>Runs before <see cref="Query"/> for a request in one of <see cref="Modes"/>; does the I/O so <see cref="Query"/> stays pure. Throttle yourself.</summary>
    Task Prepare(Input input, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Sync, cheap, no I/O (budget 0.5 ms).</summary>
    IReadOnlyList<Item> Query(Input input);

    /// <summary>Runs an action on an item this feature produced.</summary>
    Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken);

    /// <summary>Extra rank score for any item (for example usage history).</summary>
    float RankBoost(Input input, Item item) => 0f;

    /// <summary>Called when the user runs <paramref name="item"/> for <paramref name="input"/>.</summary>
    void OnChosen(Input input, Item item)
    {
    }

    /// <summary>True when a changed key is a <c>Restart</c> field.</summary>
    bool NeedsRestart(IReadOnlyCollection<string> changedKeys) =>
        SettingsSchema.Fields.Any(field => field.Restart && changedKeys.Contains(field.Key));
}
