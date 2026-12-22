using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Flick.Platform;
using Flick.Theme;
using Flick.Ui.Bar;
using Flick.Ui.Settings;
using Flick.Ui.Snip;
using Tmds.DBus.Protocol;

namespace Flick.Ui;

/// <summary>
/// The running app: owns the bar, the tray, the Settings window, the global hotkeys and the theme poll, and runs Avalonia's loop until Quit. Commands
/// from a second <c>flick</c> process arrive on another thread through <see cref="Handle"/> and are posted to the UI thread.
/// </summary>
internal sealed class Shell : IDisposable
{
    // How often the desktop is asked whether it prefers dark.
    private static readonly TimeSpan SchemeEvery = TimeSpan.FromSeconds(2);

    // The update check runs this long after start, then this often; a run sends nothing unless check_updates is on and the last check
    // is a day old, so the feed is fetched at most daily.
    private static readonly TimeSpan UpdateDelay = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan UpdateEvery = TimeSpan.FromHours(1);

    private readonly Registry registry;
    private readonly Bus bus = Bus.OnSession();
    private readonly List<HotkeyService> snipHotkeys = [];
    private BarWindow? bar;
    private BarController? controller;
    private Tray? tray;
    private HotkeyService? hotkey;
    private HotkeyService? explainHotkey;
    private SnipJobs? snip;
    private SettingsStore? settings;
    private SettingsWindow? settingsWindow;
    private Timer? scheme;
    private Timer? updateTimer;
    private UpdateCheck? updates;
    private HttpUpdateTransport? updateTransport;
    private IClassicDesktopStyleApplicationLifetime? lifetime;
    private bool dark = true;
    private bool schemeApplied;

    // The first hotkey that could not be grabbed since RebindHotkeys began, for Settings to show.
    private string? grabError;

    /// <summary>Loads the bundled themes. A bundled seed that fails to resolve is a bug, so it throws.</summary>
    public Shell()
    {
        registry = Registry.Builtin(out var error) ?? throw new InvalidOperationException("The bundled themes did not load: " + error);
    }

    /// <summary>Runs the UI on the calling thread until Quit; returns Avalonia's exit code. Throws when no display can be opened.</summary>
    public int Run() =>
        AppBuilder.Configure(() => new FlickApp(Start)).UsePlatformDetect().StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);

    /// <summary>Does what a second process asked, from any thread. Harmless before the UI is up or after it ended.</summary>
    public void Handle(Command command) => Dispatcher.UIThread.Post(() =>
    {
        switch (command)
        {
            case Command.Toggle:
                bar?.Toggle();
                break;
            case Command.Show:
                bar?.Present();
                break;
            case Command.Quit:
                lifetime?.Shutdown();
                break;
            case var other when InstanceSocket.SnipOf(other) is { } fn:
                snip?.Start(fn);
                break;
            default:
                break;
        }
    });

    /// <summary>Stops the poll, the hotkey and the features, and removes the tray icon.</summary>
    public void Dispose()
    {
        scheme?.Dispose();
        updateTimer?.Dispose();
        updateTransport?.Dispose();
        hotkey?.Dispose();
        explainHotkey?.Dispose();
        snipHotkeys.ForEach(h => h.Dispose());
        snip?.Dispose();
        controller?.Dispose();
        tray?.Dispose();
        bus.Dispose();
    }

    private void Start(Application app)
    {
        lifetime = app.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        settings = LoadSettings();
        var look = LookFor(dark);
        var catalog = AppCatalog.ForSession();
        var window = new BarWindow(look, Motion.ReadEnabled(), catalog.DataDirs);
        bar = window;
        var config = settings.Box;
        controller = new BarController(window, settings) { OpenSettings = OpenSettings, ThemeName = ThemeFor(dark).Seed.Name };
        Shortcuts.SetBindings(config.Current.Keys);
        ModeTable.SetPrefixes(config.Current.Prefixes);
        controller.ModelsChanged = () => Dispatcher.UIThread.Post(() => settingsWindow?.Reload());
        controller.Start(catalog);
        window.Prewarm();
        tray = new Tray(app, look, window.Present, () => OpenSettings(SettingsPage.General.Id()), OnUpdateRow, () => snip?.StopRecording(), () => lifetime?.Shutdown());
        // After the prewarm's own hide is queued, so a show-once with no hotkey is not hidden again at once.
        Dispatcher.UIThread.Post(() => StartHotkey(config.Current.General.Hotkey, showWithout: true), DispatcherPriority.Background);
        StartExplainHotkey(config.Current.General.ExplainHotkey);
        StartSnip(controller);

        // Polled on the thread pool: a portal call may block for its deadline, which the UI thread must not. Only a change reaches it.
        scheme = new Timer(_ => CheckScheme(app), null, TimeSpan.Zero, SchemeEvery);

        updateTransport = new HttpUpdateTransport(Program.Version);
        updates = new UpdateCheck(() => config.Current, updateTransport, Path.Combine(Xdg.DataFolder, "update.json"), Program.Version);
        updates.Restore();
        if (updates.Known is { } waiting)
        {
            tray.OfferUpdate(waiting.NewVersion);
        }

        updates.Changed += () => Dispatcher.UIThread.Post(() => settingsWindow?.Reload());
        SyncUpdateTimer();

        // First run: the welcome, the tour question, the hotkey and the Ask step; Finish shows the bar.
        if (!config.Current.General.FirstRunDone)
        {
            new OnboardingWindow(settings, look, tourOnly: false, window.Present).Show();
        }
    }

    // The tray's update row: opens the page of the release found, else checks now and says what it found. Nothing is installed.
    private void OnUpdateRow()
    {
        if (updates?.Known is { } found)
        {
            OpenPage(found.Page);
            return;
        }

        CheckUpdates(true);
    }

    private static void OpenPage(Uri page)
    {
        if (new Launcher().Start(["xdg-open", page.AbsoluteUri], null) is { } error)
        {
            Log.Write("The release page did not open: " + error);
        }
    }

    // One check off the UI thread. A newer release is announced once (every time when asked from the tray) and offered in the tray;
    // a check from Settings (quiet) shows its outcome there instead.
    private void CheckUpdates(bool manual, bool quiet = false)
    {
        if (updates is not { } check)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Announce(check, manual, quiet).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                // A background task: an unlogged fault here would be unobserved.
                Log.Write("The update check failed: " + e.Message);
            }
        });
    }

    private async Task Announce(UpdateCheck check, bool manual, bool quiet)
    {
        var result = await check.Run(manual, CancellationToken.None).ConfigureAwait(false);
        (string Title, string Body)? message = result switch
        {
            UpdateResult.Available { Notify: true } found => ($"{Brand.DisplayName} {found.NewVersion} is available", "Open the tray menu and choose Download to see the release."),
            UpdateResult.Latest when manual => (Brand.DisplayName, "You're on the latest version"),
            UpdateResult.Failed when manual => (Brand.DisplayName, "Couldn't check for updates"),
            _ => null,
        };
        if (result is UpdateResult.Available available)
        {
            Dispatcher.UIThread.Post(() => tray?.OfferUpdate(available.NewVersion));
        }

        // Without a notification server, an answer the user asked for from the tray shows in the bar instead.
        if (!quiet && message is { } shown && !Notifier.Show(bus, shown.Title, shown.Body) && manual)
        {
            Dispatcher.UIThread.Post(() => controller?.Notify(shown.Body));
        }
    }

    // The hourly update timer exists only while check_updates is on: off means no timer left running.
    private void SyncUpdateTimer()
    {
        if (settings?.Box.Current.General.CheckUpdates != true)
        {
            updateTimer?.Dispose();
            updateTimer = null;
            return;
        }

        updateTimer ??= new Timer(_ => CheckUpdates(false), null, UpdateDelay, UpdateEvery);
    }

    // The user's config, or the defaults. A file that cannot be read is left as it is, said so in the log, and never saved over.
    private static SettingsStore LoadSettings()
    {
        var loaded = SettingsStore.Load(Path.Combine(Xdg.ConfigFolder, "config.toml"), out var notice);
        if (notice is not null)
        {
            Log.Write(notice);
        }

        return loaded;
    }

    // The launcher hotkey from the config (the default when it does not parse). With none at start, the bar shows once.
    private void StartHotkey(string accelerator, bool showWithout)
    {
        var availability = Session.Hotkey(Session.Current);
        string? error = availability.Reason;
        if (availability.IsAvailable && (Hotkeys.Parse(accelerator) ?? Hotkeys.Parse(Hotkeys.LinuxDefault)) is { } chord)
        {
            hotkey = HotkeyService.Start(chord, () => Handle(Command.Toggle), out error);
            grabError ??= error;
        }

        if (hotkey is null)
        {
            // Nothing can summon the bar, so show it once: the owner learns the app runs and where to look next.
            Log.Write("No global hotkey: " + error);
            if (showWithout)
            {
                bar?.Present();
            }
        }
    }

    // The Explain this hotkey: X11 only (Wayland has no passive selection read). The controller ignores it while the feature is off.
    private void StartExplainHotkey(string accelerator)
    {
        if (!Session.Explain(Session.Current).IsAvailable || Hotkeys.Parse(accelerator) is not { } chord)
        {
            return;
        }

        explainHotkey = HotkeyService.Start(chord, () => controller?.Explain(), out var error);
        if (explainHotkey is null)
        {
            Log.Write("No Explain this hotkey: " + error);
            grabError ??= error;
        }
    }

    // Snip: the Commands rows and flick --snip always, the hotkeys on X11 only. The jobs ignore all of them while the feature is off.
    private void StartSnip(BarController owner)
    {
        var jobs = new SnipJobs(owner, () => LookFor(dark), message => Notifier.Show(bus, Brand.DisplayName, message), tip => Dispatcher.UIThread.Post(() => tray?.Recording(tip)));
        snip = jobs;
        owner.StartSnip = jobs.StartFromBar;
        StartSnipHotkeys(owner, jobs);
    }

    // One grab per function that is on, has a hotkey and runs here (Copy text only with tesseract, Record only with its encoder); none
    // while Snip is off.
    private void StartSnipHotkeys(BarController owner, SnipJobs jobs)
    {
        if (!Session.Hotkey(Session.Current).IsAvailable || !owner.SnipOn)
        {
            return;
        }

        foreach (var (fn, accelerator) in owner.SnipOptions.Hotkeys())
        {
            if (!SnipFeature.Linux.Contains(fn) || Session.SnipUnavailable(fn) is not null || Hotkeys.Parse(accelerator) is not { } chord)
            {
                continue;
            }

            if (HotkeyService.Start(chord, () => jobs.Start(fn), out var error) is { } service)
            {
                snipHotkeys.Add(service);
            }
            else
            {
                Log.Write("No " + fn.Label() + " hotkey: " + error);
                grabError ??= error;
            }
        }
    }

    private void CheckScheme(Application app)
    {
        var read = ColorScheme.PrefersDark(bus);
        Dispatcher.UIThread.Post(() =>
        {
            // An unreadable portal keeps the scheme in force instead of forcing light.
            var prefersDark = read ?? dark;
            if (schemeApplied && prefersDark == dark)
            {
                return;
            }

            schemeApplied = true;
            dark = prefersDark;
            ApplyLook(app);
        });
    }

    // Repaints everything in the theme the config and the desktop pick; the Fluent controls follow the theme's darkness.
    private void ApplyLook(Application app)
    {
        var theme = ThemeFor(dark);
        var look = Look.From(theme.Resolved);
        if (controller is { } owner)
        {
            owner.ThemeName = theme.Seed.Name;
        }

        app.RequestedThemeVariant = look.Dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        bar?.Apply(look);
        tray?.Apply(look);
        settingsWindow?.Apply(look);
    }

    // The theme for the config's scheme and slots; the code defaults until the config is loaded.
    private ThemeEntry ThemeFor(bool systemDark) =>
        settings is { } loaded ? GeneralSettings.ActiveTheme(loaded.Box.Current.Appearance, systemDark, registry) : registry.DefaultFor(systemDark);

    private Look LookFor(bool systemDark) => Look.From(ThemeFor(systemDark).Resolved);

    // Opens Settings at a section (a page id such as "providers"), or brings the open window there. UI thread.
    private void OpenSettings(string section)
    {
        if (settings is null || controller is null || Application.Current is not { } app)
        {
            return;
        }

        if (settingsWindow is { } open)
        {
            open.Go(SettingsPages.Resolve(section, SettingsPage.General));
            return;
        }

        var host = new SettingsHost(settings, controller, registry, change => Applied(app, change), updates, () => CheckUpdates(true, quiet: true), () => OpenPage(UpdateCheck.ReleasePage));
        var window = new SettingsWindow(host, LookFor(dark), SettingsPages.Resolve(section, SettingsPage.General));
        window.Closed += (_, _) => settingsWindow = null;
        settingsWindow = window;
        window.Show();
    }

    // A saved change, from any thread: applied the way Windows applies it, at once.
    private void Applied(Application app, SettingsChange change)
    {
        switch (change)
        {
            case SettingsChange.Look:
                Dispatcher.UIThread.Post(() => ApplyLook(app));
                break;
            case SettingsChange.Updates:
                Dispatcher.UIThread.Post(SyncUpdateTimer);
                break;
            case SettingsChange.Hotkeys:
                Dispatcher.UIThread.Post(RebindHotkeys);
                break;
            case SettingsChange.Keys:
                if (settings is { } saved)
                {
                    Shortcuts.SetBindings(saved.Box.Current.Keys);
                }

                break;
            case SettingsChange.Prefixes:
                if (settings is { } edited)
                {
                    ModeTable.SetPrefixes(edited.Box.Current.Prefixes);
                }

                controller?.RefreshSources();
                break;
            case SettingsChange.Sources:
                controller?.RefreshSources();

                // A Snip function, or Snip itself, may have been switched: its hotkeys follow.
                Dispatcher.UIThread.Post(RebindHotkeys);
                break;
            case SettingsChange.Find when controller is { } owner:
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await owner.Features.Restart("files", owner.Context).ConfigureAwait(false);
                    }
                    catch (FeatureException e)
                    {
                        Log.Write("The file index did not restart: " + e.Message);
                    }

                    owner.RefreshSources();
                });
                break;
            default:
                break;
        }
    }

    // Grabs every global hotkey again from the config, after one was changed in Settings. Each Dispose waits until its grab is released,
    // so an unchanged chord is grabbed again at once; a chord that cannot be grabbed (another app holds it) shows in Settings.
    private void RebindHotkeys()
    {
        if (settings is null || controller is null || snip is null)
        {
            return;
        }

        grabError = null;
        hotkey?.Dispose();
        hotkey = null;
        explainHotkey?.Dispose();
        explainHotkey = null;
        snipHotkeys.ForEach(h => h.Dispose());
        snipHotkeys.Clear();
        var general = settings.Box.Current.General;
        StartHotkey(general.Hotkey, showWithout: false);
        StartExplainHotkey(general.ExplainHotkey);
        StartSnipHotkeys(controller, snip);

        // Snip or a recording function switched off stops its recording.
        snip.SyncRecording();
        if (grabError is { } why && settingsWindow is { } open)
        {
            open.Error = why;
            open.Render();
        }
    }

    /// <summary>The Avalonia application: the Fluent theme and nothing else. No main window; the bar and the tray are the whole UI.</summary>
    private sealed class FlickApp(Action<Application> ready) : Application
    {
        public override void Initialize() => Styles.Add(new FluentTheme());

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            }

            ready(this);
            base.OnFrameworkInitializationCompleted();
        }
    }
}
