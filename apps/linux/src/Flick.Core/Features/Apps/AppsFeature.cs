using System.Text.Json.Nodes;

namespace Flick;

/// <summary>Where the installed apps come from: the desktop's <c>.desktop</c> files, with a cache.</summary>
internal interface IAppCatalog
{
    /// <summary>A short text that changes when an application folder changes (its modification times). Cheap.</summary>
    string Stamp();

    /// <summary>The apps for <paramref name="stamp"/>, from the cache when it holds that stamp, else read from the folders and cached.</summary>
    IReadOnlyList<DesktopApp> Load(string stamp);
}

/// <summary>Starts programs. It never goes through a shell.</summary>
internal interface IProcessLauncher
{
    /// <summary>Starts <c>argv[0]</c> with the rest as arguments, in <paramref name="workingDirectory"/> when it is set and exists. Returns null when started, else why not.</summary>
    string? Start(IReadOnlyList<string> argv, string? workingDirectory);
}

/// <summary>The Open feature: installed apps by name, launched on Enter, the folder of the <c>.desktop</c> file opened on Ctrl+Enter. <paramref name="log"/> gets warnings, such as an Exec field code the spec does not list.</summary>
internal sealed class AppsFeature(IAppCatalog catalog, IProcessLauncher launcher, Func<string, bool> onPath, Action<string>? log = null) : IFeature
{
    private const int FindRows = 24;
    private const int BrowseRows = 50;

    // How often Prepare looks at the application folders.
    private const long CheckEveryMs = 2000;

    private readonly Lock gate = new();
    private State? state;
    private string loading = string.Empty;
    private long checkedAt;

    /// <inheritdoc />
    public string Id => "apps";

    /// <inheritdoc />
    public string Title => "Apps";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Installed apps, by name.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command, SearchMode.Find];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    private AppIndex? Index
    {
        get
        {
            lock (gate)
            {
                return state?.Index;
            }
        }
    }

    /// <inheritdoc />
    public void Start(FeatureCtx ctx) => Reload(ctx.Tasks, catalog.Stamp());

    /// <inheritdoc />
    public void Stop()
    {
        lock (gate)
        {
            state = null;
            loading = string.Empty;
        }
    }

    /// <inheritdoc />
    public Task Prepare(Input input, CancellationToken cancellationToken)
    {
        // A folder changed since the index was built (an app installed or removed): read again in the background. The folders are
        // looked at once in a while, not on every keystroke.
        var now = Environment.TickCount64;
        TaskScope? scope;
        lock (gate)
        {
            scope = state is not null && now - checkedAt >= CheckEveryMs ? state.Scope : null;
            if (scope is not null)
            {
                checkedAt = now;
            }
        }

        if (scope is null)
        {
            return Task.CompletedTask;
        }

        var stamp = catalog.Stamp();
        bool stale;
        lock (gate)
        {
            stale = state is { } current && current.Stamp != stamp && loading != stamp;
        }

        if (stale)
        {
            Reload(scope, stamp);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        if (Index is not { } index)
        {
            return [];
        }

        var text = input.Text.Trim();
        if (text.Length == 0)
        {
            return input.Mode == SearchMode.Find ? [.. index.Apps.Take(BrowseRows).Select(app => Row(app, 0f))] : [];
        }

        return [.. index.Search(text, FindRows).Select(hit => Row(hit.App, hit.Score))];
    }

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        var app = item.Payload?["appId"] is JsonValue id && id.TryGetValue<string>(out var appId) ? Index?.ById(appId) : null;
        if (app is null)
        {
            throw FeatureException.Other("This app is no longer installed");
        }

        if (action.Kind == ActionKind.Location)
        {
            var folder = Path.GetDirectoryName(app.FilePath);
            Fail(folder is null ? "Flick cannot find where this app is" : launcher.Start(["xdg-open", folder], null));
            return Task.FromResult<Outcome>(new Outcome.HideLauncher());
        }

        var plan = ExecLine.Plan(app, onPath, log, Environment.GetEnvironmentVariable("TERMINAL"));
        Fail(plan.Error ?? launcher.Start(plan.Argv ?? [], plan.WorkingDirectory));
        return Task.FromResult<Outcome>(new Outcome.HideLauncher());
    }

    private static void Fail(string? error)
    {
        if (error is not null)
        {
            throw FeatureException.Other(error);
        }
    }

    private static Item Row(DesktopApp app, float score) =>
        new($"app:{app.Id}", ItemKind.App, app.Name, "apps")
        {
            Subtitle = app.GenericName,
            Icon = app.Icon is null ? null : new IconRef.Named(app.Icon),
            Score = score,
            Actions = [ActionKind.Primary, ActionKind.Location],
            Payload = new JsonObject { ["appId"] = app.Id },
        };

    private void Reload(TaskScope scope, string stamp)
    {
        lock (gate)
        {
            loading = stamp;
        }

        scope.Spawn(_ =>
        {
            var built = new State(new AppIndex(catalog.Load(stamp)), stamp, scope);
            lock (gate)
            {
                // A stop while reading leaves nothing behind.
                if (loading == stamp)
                {
                    state = built;
                }
            }

            return Task.CompletedTask;
        });
    }

    private sealed record State(AppIndex Index, string Stamp, TaskScope Scope);
}
