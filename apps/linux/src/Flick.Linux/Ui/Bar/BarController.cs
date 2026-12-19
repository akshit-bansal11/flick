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

    // What the bar says when a paste row put its text on the clipboard for the user to paste.
    private const string PasteHint = "Copied, press Ctrl+V";

    private readonly BarWindow bar;
    private readonly SettingsStore settings;
    private readonly ConfigBox config;
    private readonly FeatureRegistry registry = new();
    private readonly TaskScope tasks = new();
    private readonly CancellationTokenSource stop = new();
    private readonly List<IDisposable> platform = [];

    // The bar's X window, read on the UI thread: clipboard history skips copies owned by the same X client (Flick's own).
    private readonly nuint barWindow;
    private FeatureCtx context;

    // Provider calls carry keys: no redirects (ADR-011). No overall timeout: the hub times the first token and Esc cancels.
    private readonly HttpClient providerHttp = new(ProviderHttp.KeyedHandler()) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly AskService ask;
    private readonly ModelStore models = new(ModelCache.Read, ModelCache.Write);
    private readonly ModelRefresher refresher;
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private SecretServiceVault? keys;
    private SqliteStore? store;

    // Said once, on the next show: the store was reset or could not open.
    private string? storeNotice;

    // The input of the latest search: a pick that hides the bar is recorded under it (frecency).
    private Input? lastInput;

    // The sequence number of the latest search. A search that is no longer the latest when the pool reaches it does nothing: fast
    // typing or a paste queues one search a keystroke, and running them all would keep the pool busy long after the last one.
    private int latestSearch;

    // Cancels the typed translation in flight; a new Enter, Esc or hiding the bar fires it.
    private CancellationTokenSource? translating;
    private LauncherState state = new();

    /// <summary>Starts a Snip function; set by the shell. A Commands row calls it as the bar hides.</summary>
    public Action<SnipFn>? StartSnip { get; set; }

    /// <summary>Opens the Settings window at a section (<c>providers</c>, <c>integrations</c>...); set by the shell. Called on the UI thread.</summary>
    public Action<string>? OpenSettings { get; set; }

    /// <summary>The active theme's name, set by the shell; only the end-to-end state file (<see cref="E2eState"/>) reads it.</summary>
    public string ThemeName { get; set; } = string.Empty;

    /// <summary>Completes once <see cref="Start"/> has registered and started the features (or failed to).</summary>
    public Task Ready => ready.Task;

    /// <summary>Every feature, for the Settings window.</summary>
    public FeatureRegistry Features => registry;

    /// <summary>The context features start with.</summary>
    public FeatureCtx Context => context;

    /// <summary>The write-only side of the keyring, for the Settings window; null until <see cref="Ready"/>.</summary>
    public ISecretVault? Vault => Volatile.Read(ref keys);

    /// <summary>The store (history), null until it opened.</summary>
    public IStore? Store => store;

    /// <summary>The cached model index.</summary>
    public ModelStore Models => models;

    /// <summary>Called after a model list was fetched, or failed; any thread. Settings redraws on it.</summary>
    public Action? ModelsChanged
    {
        get => refresher.Changed;
        set => refresher.Changed = value;
    }

    /// <summary>The error code of each provider whose last list fetch failed.</summary>
    public IReadOnlyDictionary<string, string> ModelErrors => refresher.Errors;

    /// <summary>Fetches provider <paramref name="id"/>'s model list in the background (a provider just switched on, a key just saved); never twice at once.</summary>
    public void RefreshModels(string id) => refresher.Spawn(id, stop.Token);

    /// <summary>Tells the bar which sources run now; call after a feature or a mode was switched. Ask is a mode, not a feature: it is offered while the config has it on and a provider is on, as on Windows.</summary>
    public void RefreshSources()
    {
        var sources = LiveSources.Of(config.Current, registry.RunningIds());
        Post(new LauncherEvent.EnabledSources(sources, (registry.Get("web") as WebFeature)?.FallbackTitle));
    }

    /// <summary>Whether the snip hotkeys act: the Snip feature runs.</summary>
    public bool SnipOn => registry.Get("snip") is not null;

    /// <summary>The <c>[features.snip]</c> options.</summary>
    public SnipOptions SnipOptions => SnipOptions.From(context.Options("snip"));

    /// <summary>Binds to <paramref name="bar"/>. Features start with <see cref="Start"/>.</summary>
    public BarController(BarWindow bar, SettingsStore settings)
    {
        this.bar = bar;
        this.settings = settings;
        config = settings.Box;
        barWindow = bar.TryGetPlatformHandle() is { } handle ? (nuint)handle.Handle : 0;
        context = new FeatureCtx(config, null, new DiscardEvents(), tasks);
        refresher = new ModelRefresher(models, settings, FetchModels, Log.Write);
        ask = new AskService(() => config.Current, Hub, () => models.Current);
        bar.Bind(new BarHandlers(OnText, OnKey, OnClick, OnShown, () => Dispatch(new LauncherEvent.Hidden())));
    }

    /// <summary>Opens the store, registers the features (Apps, Files, the natural-language finder, links and paths, system commands, web shortcuts, ports, media, quick capture, settings, calc, developer utilities, frecency) and starts those the config enables, off the UI thread; the bar learns which are live when they are.</summary>
    public void Start(AppCatalog catalog) => _ = Task.Run(async () =>
    {
        try
        {
            Post(new LauncherEvent.HintsLoaded(PrefixHints.Load()));

            // The store first: frecency, the NL cache, saved rates and secret metadata live there. Without it the app still runs.
            var opened = StoreStartup.Open(Path.Combine(Xdg.DataFolder, "store.db"));
            if (opened.LogLine is { } why)
            {
                Log.Write(why);
            }

            store = opened.Store;
            context = context with { Store = opened.Store };
            Volatile.Write(ref storeNotice, opened.Notice);

            var launcher = new Launcher();
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            await registry.Register(new AppsFeature(catalog, launcher, AppCatalog.OnPath, Log.Write)).ConfigureAwait(false);
            var find = new FindFeature(launcher, new FindEnvironment(home, UserDirs.Read, FsWatch.Factory, FindPollEvery), Log.Write);
            await registry.Register(find).ConfigureAwait(false);
            await registry.Register(new RecentFeature(Xdg.RecentFiles, launcher)).ConfigureAwait(false);
            await registry.Register(new NlFindFeature(find.Index, launcher, home, UserDirs.Read, DecisionEnginesFor)).ConfigureAwait(false);
            await registry.Register(new LinksFeature(launcher, home)).ConfigureAwait(false);
            var sysExec = new LinuxSysExec();
            var mpris = new Mpris();
            var settings = new SettingsBackend();
            platform.AddRange([sysExec, mpris, settings]);
            await registry.Register(new SysCmdFeature(sysExec)).ConfigureAwait(false);
            await registry.Register(new WebFeature(launcher)).ConfigureAwait(false);
            await registry.Register(new PortsFeature(new LinuxPortsOs())).ConfigureAwait(false);
            var vault = new SecretServiceVault(meta: opened.Store);
            platform.Add(vault);
            Volatile.Write(ref keys, vault);
            await registry.Register(new MediaFeature(mpris, launcher, vault, vault)).ConfigureAwait(false);
            await registry.Register(new CaptureFeature(vault)).ConfigureAwait(false);
            await registry.Register(new SysSettingsFeature(settings, launcher)).ConfigureAwait(false);
            await registry.Register(new MathFeature(MathFeature.Download)).ConfigureAwait(false);
            await registry.Register(new DevUtilsFeature()).ConfigureAwait(false);
            await registry.Register(new ExplainFeature(Session.Explain(Session.Current))).ConfigureAwait(false);
            await registry.Register(new FrecencyFeature()).ConfigureAwait(false);
            await registry.Register(new SnipFeature(Session.Snip(Session.Current), Session.SnipUnavailable, fn => StartSnip?.Invoke(fn))).ConfigureAwait(false);
            await registry.Register(new WindowsFeature(new X11Windows(), Session.Windows(Session.Current), Log.Write)).ConfigureAwait(false);
            await registry.Register(new ClipboardFeature(new X11ClipboardWatch(barWindow), Session.Clipboard(Session.Current), Log.Write)).ConfigureAwait(false);
            await registry.Register(new EmojiFeature()).ConfigureAwait(false);
            await registry.Register(new TranslateFeature()).ConfigureAwait(false);
            var snippets = Path.Combine(Xdg.ConfigFolder, "snippets.toml");
            await registry.Register(new SnippetsFeature(snippets, ct => Task.Run(() => TextClipboard.Read(Session.Current), ct), log: Log.Write)).ConfigureAwait(false);
            await registry.ApplyConfig(config.Current, context).ConfigureAwait(false);
            RefreshSources();
            refresher.RefreshStale(id => HasKey(vault, id), stop.Token);
        }
        catch (Exception e) when (e is FeatureException or ObjectDisposedException)
        {
            Log.Write($"The features could not start: {e.Message}");
        }
        finally
        {
            ready.TrySetResult();
        }
    });

    /// <summary>
    /// The Explain hotkey, from any thread: reads the selected text off the UI thread, then opens Ask with it attached so it is seen
    /// before anything is sent. Does nothing while Explain this is off or not available here.
    /// </summary>
    public void Explain()
    {
        if (registry.Get("explain") is null)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            var capture = PrimarySelection.Read() is { Length: > 0 } text ? ExplainFeature.Analyze(text, string.Empty) : null;
            Dispatcher.UIThread.Post(() =>
            {
                // Showing resets the bar, so the capture lands after it.
                bar.Present();
                Dispatch(new LauncherEvent.Captured(capture));
            });
        });
    }

    /// <summary>Opens the bar with <paramref name="message"/> as its notice: a snip that could not capture the screen says so here.</summary>
    public void Notify(string message)
    {
        bar.Present();
        Dispatch(new LauncherEvent.ActionFailed(message));
    }

    /// <summary>Sends a typed translation to the user's providers and streams the hub's events; no provider is an error event, nothing is sent.</summary>
    public async Task Translate(ChatRequest request, Action<HubEvent> emit, CancellationToken cancellationToken)
    {
        var hub = Hub(config.Current.Providers);
        if (hub.IsEmpty)
        {
            emit(new HubEvent.Error("no_provider", "no provider is enabled"));
            return;
        }

        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancellationToken);
        await hub.AskAlong(ModelRoute.For(config.Current, models.Current, ModelRole.Translate, null), request, emit, both.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a Snip AI request on <paramref name="role"/>'s model (<c>send</c> of snip_ai.rs) and streams the hub's events. Nothing is sent
    /// when no provider is on or no model reads the role's media; that is the error returned. Auto is false only for the user's own pick.
    /// </summary>
    public async Task<(SnipError? Refused, bool Auto)> AskSnip(ModelRole role, ChatRequest request, Action<HubEvent> emit, CancellationToken cancellationToken)
    {
        var hub = Hub(config.Current.Providers);
        if (hub.IsEmpty)
        {
            return (SnipError.NoProvider, false);
        }

        var route = ModelRoute.For(config.Current, models.Current, role, null);
        if (SnipAi.Usable(route, role) is { } none)
        {
            return (none, false);
        }

        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancellationToken);
        await hub.AskAlong(route, request, emit, both.Token).ConfigureAwait(false);
        return (null, route is not ModelRoute.Pinned);
    }

    /// <summary>Stops every feature and what they started.</summary>
    public void Dispose()
    {
        stop.Cancel();
        ask.Dispose();
        providerHttp.Dispose();
        registry.StopAll().GetAwaiter().GetResult();
        registry.Dispose();
        tasks.Dispose();
        foreach (var owned in platform)
        {
            owned.Dispose();
        }

        // Last: disposing commits the final write-behind batch.
        store?.Dispose();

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

    private void OnShown()
    {
        Dispatch(new LauncherEvent.Shown());

        // Showing clears the notice line, so the store's one-time line lands after it.
        if (Interlocked.Exchange(ref storeNotice, null) is { } notice)
        {
            Dispatch(new LauncherEvent.ActionFailed(notice));
        }
    }

    private void Post(LauncherEvent ev) => Dispatcher.UIThread.Post(() => Dispatch(ev));

    private LauncherResult Dispatch(LauncherEvent ev)
    {
        var result = LauncherReducer.Reduce(state, ev);
        state = result.State;
        foreach (var effect in result.Effects)
        {
            Run(effect);
        }

        var view = new BarView(
            state.Input,
            state.Mode,
            state.Items,
            state.Selected,
            Notice(),
            state.Mode == Mode.Query ? AskDisplay.From(state) : null,
            state.Mode == Mode.Translate ? state.Translate : null,
            state.FirstHint?.HintLine(),
            ModeTable.PlainPlaceholder(ModeTable.Available(state.EnabledSources)));
        bar.Update(view);
        if (E2eState.Target is { } target)
        {
            E2eState.Write(target, E2eState.Json(view, bar.IsVisible, ThemeName));
        }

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
            case LauncherEffect.SaveHinted saved:
                _ = Task.Run(() => PrefixHints.Save(saved.Modes));
                break;
            case LauncherEffect.LoadHome:
                Post(new LauncherEvent.HomeLoaded([], config.Current.Home.Pins));
                break;
            case LauncherEffect.Hide:
                bar.Hide();
                break;
            case LauncherEffect.Ask question:
                Ask(question);
                break;
            case LauncherEffect.CancelAsk cancel:
                ask.Cancel(cancel.Token);
                break;
            case LauncherEffect.Translate translate:
                TranslateText(translate);
                break;
            case LauncherEffect.CancelTranslate:
                StopTranslating();
                break;
            case LauncherEffect.LoadThinkingModes:
                var current = config.Current;
                var index = models.Current;
                var modes = Thinking.Modes(current, index);
                Post(new LauncherEvent.ThinkingModesLoaded(modes, Thinking.Selected(current, index, modes), ProviderRules.ParseEffort(current.Modes.Query.Effort) ?? Thinking.Auto));
                break;
            case LauncherEffect.SetThinkingMode mode:
                // Kept for this run; the Settings window (M8) owns writing config.toml.
                config.Update(c => c.Modes.Query.ThinkingMode = mode.Id);
                break;
            case LauncherEffect.SetEffort effort:
                config.Update(c => c.Modes.Query.Effort = effort.Level);
                break;
            case LauncherEffect.OpenSettings open:
                bar.Hide();
                OpenSettings?.Invoke(open.Section);
                break;
            default:
                // Act and Pin come with the features and screens that own them.
                break;
        }
    }

    private bool HasKey(ISecretVault vault, string id) => ProviderSettings.HasKey(config.Current, vault, id);

    // One provider's list, read with the key it is bound to; the keyring is needed first.
    private async Task<IReadOnlyList<ModelInfo>> FetchModels(string id, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref keys) is not { } vault)
        {
            throw ProviderException.NoKey(id);
        }

        var provider = ProviderHub.Create(config.Current, id, vault, providerHttp) ?? throw ProviderException.Network("no valid base URL");
        return await provider.FetchModels(cancellationToken).ConfigureAwait(false);
    }

    // The enabled providers of the current config; none until the keyring vault exists.
    private ProviderHub Hub(ProvidersConfig providers) =>
        Volatile.Read(ref keys) is { } store ? ProviderHub.FromConfig(providers, store, providerHttp) : new ProviderHub([]);

    // The decision engines the config turns on (every one is off by default); the LLM picker asks the first provider. None until the vault exists.
    private List<IDecisionEngine> DecisionEnginesFor(AppConfig current) =>
        Volatile.Read(ref keys) is { } store ? DecisionEngines.Build(current.Decision, Hub(current.Providers).First, store, providerHttp) : [];

    private void Ask(LauncherEffect.Ask question) => _ = Task.Run(async () =>
    {
        try
        {
            await ask.Ask(question.Token, question.Text, question.Attachment, question.Effort, question.ThinkingMode, ev => Post(new LauncherEvent.Ask(question.Token, ev)), stop.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // The type only: a message could carry text from the request.
            Log.Write($"An ask failed: {e.GetType().Name}");
            Post(new LauncherEvent.Ask(question.Token, new HubEvent.Error("provider_error", "the request failed")));
        }
    });

    // Translate's Enter: the checks run before any provider is looked at (secret-looking text never reaches the hub), then the hub
    // streams the reply. A newer Enter, Esc or hiding cancels it, and its late reply is dropped. The text is never logged.
    private void TranslateText(LauncherEffect.Translate request)
    {
        StopTranslating();
        var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        translating = cancel;
        _ = Task.Run(async () =>
        {
            try
            {
                var running = registry.Get("translate") is TranslateFeature { IsRunning: true };
                var reply = await TextTranslate.Run(request.Token, request.Text, running, SnipOptions.TargetLanguage, Translate, cancel.Token).ConfigureAwait(false);
                if (!cancel.IsCancellationRequested)
                {
                    Post(reply);
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped by a newer Enter, Esc, hiding or quitting: nothing to show.
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // The type only: a message could carry text from the request.
                Log.Write($"A translation failed: {e.GetType().Name}");
                Post(new LauncherEvent.TranslateFailed(request.Token, SnipError.Unknown.Code, "The translation did not finish. Try again."));
            }
            finally
            {
                _ = Interlocked.CompareExchange(ref translating, null, cancel);
                cancel.Dispose();
            }
        });
    }

    private void StopTranslating()
    {
        try
        {
            Interlocked.Exchange(ref translating, null)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // It finished and was released in the meantime.
        }
    }

    private void Search(LauncherEffect.Search search)
    {
        var prefix = state.Mode?.Prefix() ?? string.Empty;
        var input = new Input(prefix + search.Text, search.Text, search.Mode, (ulong)search.Seq);
        lastInput = input;
        var sel = search.Sources.Contains("features") ? FeatureSel.All : FeatureSel.Ids([.. search.Sources]);
        Volatile.Write(ref latestSearch, search.Seq);
        bool Stale() => Volatile.Read(ref latestSearch) != search.Seq;
        _ = Task.Run(async () =>
        {
            try
            {
                if (Stale())
                {
                    return;
                }

                await registry.PrepareSel(input, sel, stop.Token).ConfigureAwait(false);
                if (Stale())
                {
                    return;
                }

                // Boosts always run, as on Windows: usage history orders every row.
                var rows = RecentFeature.WithoutRepeats(registry.QuerySel(input, sel))
                    .Select((item, position) => (item: item with { Score = item.Score + registry.RankBoostAll(input, item) }, position))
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
        // A row that points at a Settings section ("Set up quick capture"), as launch.rs handles it: open Settings and hide the bar.
        if (kind == ActionKind.Primary && item.Payload?["open_settings"] is JsonValue section && section.TryGetValue<string>(out var name))
        {
            bar.Hide();
            OpenSettings?.Invoke(name);
            return;
        }

        var input = lastInput;
        _ = Task.Run(async () =>
        {
            try
            {
                var feature = registry.Get(item.Source) ?? throw FeatureException.Unknown(item.Source);
                var outcome = await feature.Execute(item, new FeatureAction(kind, token), stop.Token).ConfigureAwait(false);
                if (outcome is Outcome.Paste paste)
                {
                    // As on Windows, a paste is a pick that hides the bar, so it counts as used; paste rows are private sources, which frecency skips.
                    if (input is not null)
                    {
                        registry.OnChosenAll(input, item);
                    }

                    Dispatcher.UIThread.Post(() => Paste(paste));
                    return;
                }


                // As on Windows, only a pick that hides the bar counts as used.
                if (kind == ActionKind.Primary && outcome is Outcome.HideLauncher && input is not null)
                {
                    registry.OnChosenAll(input, item);
                }

                Post(new LauncherEvent.ActionOutcome(item.Id, outcome));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // The app is quitting.
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // Never a silent Enter. The type only is logged: a message could carry a path or a URL with a key in it.
                if (e is not FeatureException)
                {
                    Log.Write($"An action failed: {e.GetType().Name}");
                }

                Post(new LauncherEvent.ActionFailed(FailureNotice(e)));
            }
        });
    }

    /// <summary>The notice for an action that threw: a feature's own message, else a plain one by kind that names no path, URL or key.</summary>
    internal static string FailureNotice(Exception e) => e switch
    {
        FeatureException feature => feature.Message,
        HttpRequestException or HttpIOException or OperationCanceledException => "Could not reach the service.",
        UnauthorizedAccessException => "Flick is not allowed to open or change that file.",
        IOException => "That file could not be read or written.",
        _ => "That did not work. Try again.",
    };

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

    // A paste row's text goes on the clipboard. On X11 the bar then hides and XTEST presses Ctrl+V (and Left, back to {cursor}) in the
    // window behind it; elsewhere synthetic keys are blocked, so the bar says to paste. The text is never logged.
    private void Paste(Outcome.Paste paste)
    {
        if (Session.Current != SessionKind.X11 || paste.Text.Length == 0 || bar.Clipboard is not { } clipboard)
        {
            Copy(paste.Text, PasteHint);
            return;
        }

        var self = bar.TryGetPlatformHandle() is { } handle ? (nuint)handle.Handle : 0;
        var previous = bar.PreviousWindow;
        _ = Task.Run(async () =>
        {
            try
            {
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    await clipboard.SetTextAsync(paste.Text).ConfigureAwait(true);
                    bar.Hide();
                }).ConfigureAwait(false);
                if (await XTestPaste.Into(self, previous, paste.CaretBack, stop.Token).ConfigureAwait(false) is { } why)
                {
                    Log.Write($"Paste not sent: {why}");
                }
            }
            catch (OperationCanceledException)
            {
                // The app is quitting.
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // The type only: the text stays on the clipboard for a manual paste.
                Log.Write($"Paste failed: {e.GetType().Name}");
            }
        });
    }

    // Copies text; when that worked and after is set, the bar then says after.
    private void Copy(string text, string? after = null)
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
            if (ok && after is not null)
            {
                Post(new LauncherEvent.Say(after));
            }
        });
    }

    private sealed class DiscardEvents : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }
}
