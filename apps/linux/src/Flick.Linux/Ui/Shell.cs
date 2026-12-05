using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Flick.Platform;
using Flick.Theme;
using Flick.Ui.Bar;
using Tmds.DBus.Protocol;

namespace Flick.Ui;

/// <summary>
/// The running app: owns the bar, the tray, the global hotkey and the theme poll, and runs Avalonia's loop until Quit. Commands
/// from a second <c>flick</c> process arrive on another thread through <see cref="Handle"/> and are posted to the UI thread.
/// </summary>
internal sealed class Shell : IDisposable
{
    // How often the desktop is asked whether it prefers dark.
    private static readonly TimeSpan SchemeEvery = TimeSpan.FromSeconds(2);

    private readonly Registry registry;
    private readonly Bus bus = Bus.OnSession();
    private BarWindow? bar;
    private BarController? controller;
    private Tray? tray;
    private HotkeyService? hotkey;
    private Timer? scheme;
    private IClassicDesktopStyleApplicationLifetime? lifetime;
    private bool dark = true;
    private bool schemeApplied;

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
            default:
                break;
        }
    });

    /// <summary>Stops the poll, the hotkey and the features, and removes the tray icon.</summary>
    public void Dispose()
    {
        scheme?.Dispose();
        hotkey?.Dispose();
        controller?.Dispose();
        tray?.Dispose();
        bus.Dispose();
    }

    private void Start(Application app)
    {
        lifetime = app.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        var look = LookFor(dark);
        var catalog = AppCatalog.ForSession();
        var window = new BarWindow(look, Motion.ReadEnabled(), catalog.DataDirs);
        bar = window;
        controller = new BarController(window, LoadConfig());
        controller.Start(catalog);
        window.Prewarm();
        tray = new Tray(app, look, window.Present, () => lifetime?.Shutdown());
        StartHotkey();

        // Polled on the thread pool: a portal call may block for its deadline, which the UI thread must not. Only a change reaches it.
        scheme = new Timer(_ => CheckScheme(app), null, TimeSpan.Zero, SchemeEvery);
    }

    // The user's config, or the defaults. A file that cannot be read is left as it is and said so in the log.
    private static ConfigBox LoadConfig()
    {
        var loaded = ConfigFile.Load(Path.Combine(Xdg.ConfigFolder, "config.toml"));
        if (loaded.Notice is { } notice)
        {
            Log.Write(notice);
        }

        return new ConfigBox(loaded.Config);
    }

    private void StartHotkey()
    {
        var availability = Session.Hotkey(Session.Current);
        string? error = availability.Reason;
        if (availability.IsAvailable && Hotkeys.Parse(Hotkeys.LinuxDefault) is { } chord)
        {
            hotkey = HotkeyService.Start(chord, () => Handle(Command.Toggle), out error);
        }

        if (hotkey is null)
        {
            // Nothing can summon the bar, so show it once: the owner learns the app runs and where to look next.
            Log.Write("No global hotkey: " + error);
            bar?.Present();
        }
    }

    private void CheckScheme(Application app)
    {
        var prefersDark = ColorScheme.PrefersDark(bus);
        Dispatcher.UIThread.Post(() =>
        {
            if (schemeApplied && prefersDark == dark)
            {
                return;
            }

            schemeApplied = true;
            dark = prefersDark;
            app.RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
            var look = LookFor(dark);
            bar?.Apply(look);
            tray?.Apply(look);
        });
    }

    private Look LookFor(bool preferDark) => Look.From(registry.DefaultFor(preferDark).Resolved);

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
