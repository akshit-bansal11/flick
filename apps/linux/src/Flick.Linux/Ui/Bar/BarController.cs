using System.Text.Json.Nodes;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Flick.Platform;

namespace Flick.Ui.Bar;

/// <summary>
/// Connects the bar to the logic: text and keys from the <see cref="BarWindow"/> go into <see cref="LauncherReducer"/>, the effects it
/// returns run here (a search over the <see cref="FeatureRegistry"/>, an action on a row, a copy, a hide), and the state it returns is
/// drawn back. State is touched on the UI thread only; searches and actions run on the pool and report back through
/// <see cref="Dispatcher.UIThread"/>. Nothing here reads the disk on a keystroke: the features answer from memory.
/// </summary>
internal sealed class BarController : IDisposable
{
    // How often Find rebuilds its index when nothing can watch the disk.
    private static readonly TimeSpan FindPollEvery = TimeSpan.FromMinutes(10);

    private readonly BarWindow bar;
    private readonly ConfigBox config;
    private readonly FeatureRegistry registry = new();
    private readonly TaskScope tasks = new();
    private readonly CancellationTokenSource stop = new();
    private readonly FeatureCtx context;
    private readonly List<IDisposable> platform = [];
    private LauncherState state = new();

    /// <summary>Binds to <paramref name="bar"/>. Features start with <see cref="Start"/>.</summary>
    public BarController(BarWindow bar, ConfigBox config)
    {
        this.bar = bar;
        this.config = config;
        context = new FeatureCtx(config, null, new DiscardEvents(), tasks);
        bar.Bind(new BarHandlers(OnText, OnKey, OnClick, () => Dispatch(new LauncherEvent.Shown()), () => Dispatch(new LauncherEvent.Hidden())));
    }

    /// <summary>Registers the features (Apps, Files, system commands, web shortcuts, ports, media, quick capture, settings) and starts those the config enables, off the UI thread; the bar learns which are live when they are.</summary>
    public void Start(AppCatalog catalog) => _ = Task.Run(async () =>
    {
        try
        {
            var launcher = new Launcher();
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            await registry.Register(new AppsFeature(catalog, launcher, AppCatalog.OnPath, Log.Write)).ConfigureAwait(false);
            await registry.Register(new FindFeature(launcher, new FindEnvironment(home, UserDirs.Read, FsWatch.Factory, FindPollEvery), Log.Write)).ConfigureAwait(false);
            var sysExec = new LinuxSysExec();
            var mpris = new Mpris();
            var settings = new SettingsBackend();
            platform.AddRange([sysExec, mpris, settings]);
            await registry.Register(new SysCmdFeature(sysExec)).ConfigureAwait(false);
            await registry.Register(new WebFeature(launcher)).ConfigureAwait(false);
            await registry.Register(new PortsFeature(new LinuxPortsOs())).ConfigureAwait(false);
            await registry.Register(new MediaFeature(mpris, launcher)).ConfigureAwait(false);
            var vault = new SecretServiceVault(meta: null);
            platform.Add(vault);
            await registry.Register(new CaptureFeature(vault)).ConfigureAwait(false);
            await registry.Register(new SysSettingsFeature(settings, launcher)).ConfigureAwait(false);
            await registry.ApplyConfig(config.Current, context).ConfigureAwait(false);
            Post(new LauncherEvent.EnabledSources(registry.RunningIds(), (registry.Get("web") as WebFeature)?.FallbackTitle));
        }
        catch (Exception e) when (e is FeatureException or ObjectDisposedException)
        {
            Log.Write($"The features could not start: {e.Message}");
        }
    });

    /// <summary>Stops every feature and what they started.</summary>
    public void Dispose()
    {
        stop.Cancel();
        registry.StopAll().GetAwaiter().GetResult();
        registry.Dispose();
        tasks.Dispose();
        foreach (var owned in platform)
        {
            owned.Dispose();
        }

        stop.Dispose();
    }

    private void OnText(string text)
    {
        // The reducer strips a typed prefix and the bar then writes the rest back; that echo changes nothing.
        if (text != state.Input)
        {
            Dispatch(new LauncherEvent.Text(text));
        }
    }

    private bool OnKey(KeyInput key)
    {
        var id = Shortcuts.IdFor(state.Mode, key);

        // The shortcut sheet has no view yet, and the reducer ignores every other key while it is open: leave its keys alone.
        if (id is "sheet" or "sheetAlt")
        {
            return false;
        }

        var before = state;
        var result = Dispatch(new LauncherEvent.Key(key));

        // Backspace and Delete are also text editing: the bar keeps them only when they did something of its own.
        return key.Key is "Backspace" or "Delete" ? !ReferenceEquals(before, result.State) || result.Effects.Count > 0 : id is not null;
    }

    private void OnClick(int index, bool reveal) => Dispatch(new LauncherEvent.Activate(index, reveal));

    private void Post(LauncherEvent ev) => Dispatcher.UIThread.Post(() => Dispatch(ev));

    private LauncherResult Dispatch(LauncherEvent ev)
    {
        var result = LauncherReducer.Reduce(state, ev);
        state = result.State;
        foreach (var effect in result.Effects)
        {
            Run(effect);
        }

        bar.Update(new BarView(state.Input, state.Mode, state.Items, state.Selected, Notice()));
        return result;
    }

    private string? Notice() => state.Notice ?? (state.Copied ? "Copied" : state.CopyFailed ? "Could not copy" : null);

    private void Run(LauncherEffect effect)
    {
        switch (effect)
        {
            case LauncherEffect.Search search:
                Search(search);
                break;
            case LauncherEffect.Launch launch:
                Act(launch.ItemId, ActionKind.Primary);
                break;
            case LauncherEffect.Kill kill:
                Act(kill.ItemId, ActionKind.Kill);
                break;
            case LauncherEffect.Confirm confirm:
                Act(confirm.CommandId, confirm.EndProcess ? ActionKind.Kill : ActionKind.Primary, confirm.Token);
                break;
            case LauncherEffect.WebSearch web:
                if (registry.Get("web") is WebFeature feature && feature.FallbackItem(web.Text) is { } row)
                {
                    Act(row, ActionKind.Primary, null);
                }

                break;
            case LauncherEffect.Reveal reveal:
                Act(reveal.ItemId, ActionKind.Location);
                break;
            case LauncherEffect.CopyText copy:
                Copy(copy.Text);
                break;
            case LauncherEffect.CopyPath copyPath:
                Copy(PathOf(copyPath.ItemId));
                break;
            case LauncherEffect.ClearCopied clear:
                _ = ClearCopiedAfter(clear.AfterMs);
                break;
            case LauncherEffect.LoadHome:
                Post(new LauncherEvent.HomeLoaded([], config.Current.Home.Pins));
                break;
            case LauncherEffect.Hide:
                bar.Hide();
                break;
            default:
                // Ask, Translate, Act, Pin and Settings come with the features and screens that own them.
                break;
        }
    }

    private void Search(LauncherEffect.Search search)
    {
        var prefix = state.Mode?.Prefix() ?? string.Empty;
        var input = new Input(prefix + search.Text, search.Text, search.Mode, (ulong)search.Seq);
        var sel = search.Sources.Contains("features") ? FeatureSel.All : FeatureSel.Ids([.. search.Sources]);
        _ = Task.Run(async () =>
        {
            try
            {
                await registry.PrepareSel(input, sel, stop.Token).ConfigureAwait(false);
                var rows = registry.QuerySel(input, sel)
                    .Select((item, position) => (item, position))
                    .OrderByDescending(x => x.item.Score)
                    .ThenBy(x => x.position)
                    .Select(x => x.item);
                Post(new LauncherEvent.Results(search.Seq, [.. search.Limit is { } limit ? rows.Take(limit) : rows]));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Log.Write($"A search failed: {e.GetType().Name}");
                Post(new LauncherEvent.SearchFailed(search.Seq));
            }
        });
    }

    private void Act(string itemId, ActionKind kind, string? token = null)
    {
        if (state.Items.FirstOrDefault(row => row.Id == itemId) is { } item)
        {
            Act(item, kind, token);
        }
    }

    private void Act(Item item, ActionKind kind, string? token)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var feature = registry.Get(item.Source) ?? throw FeatureException.Unknown(item.Source);
                Post(new LauncherEvent.ActionOutcome(item.Id, await feature.Execute(item, new FeatureAction(kind, token), stop.Token).ConfigureAwait(false)));
            }
            catch (FeatureException e)
            {
                Post(new LauncherEvent.ActionFailed(e.Message));
            }
        });
    }

    private async Task ClearCopiedAfter(int milliseconds)
    {
        try
        {
            await Task.Delay(milliseconds, stop.Token).ConfigureAwait(false);
            Post(new LauncherEvent.CopiedDone());
        }
        catch (OperationCanceledException)
        {
            // The app is quitting.
        }
    }

    private string PathOf(string itemId) =>
        state.Items.FirstOrDefault(row => row.Id == itemId)?.Payload?["path"] is JsonValue value && value.TryGetValue<string>(out var path) ? path : string.Empty;

    private void Copy(string text)
    {
        if (text.Length == 0 || bar.Clipboard is not { } clipboard)
        {
            Post(new LauncherEvent.CopyDone(false));
            return;
        }

        _ = Task.Run(async () =>
        {
            var ok = true;
            try
            {
                await Dispatcher.UIThread.InvokeAsync(() => clipboard.SetTextAsync(text)).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Log.Write($"Copy failed: {e.GetType().Name}");
                ok = false;
            }

            Post(new LauncherEvent.CopyDone(ok));
        });
    }

    private sealed class DiscardEvents : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }
}
