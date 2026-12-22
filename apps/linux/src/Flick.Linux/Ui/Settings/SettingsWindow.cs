using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Flick.Platform;
using Flick.Theme;
using Flick.Ui.Bar;

namespace Flick.Ui.Settings;

/// <summary>What a saved change touches besides <c>config.toml</c>, so the shell can apply it at once, as Windows does.</summary>
internal enum SettingsChange
{
    /// <summary>Nothing else: the next read of the config sees it.</summary>
    None,

    /// <summary>The colour scheme or a theme: repaint the bar, the tray and this window.</summary>
    Look,

    /// <summary>A global hotkey: grab the keys again.</summary>
    Hotkeys,

    /// <summary>A feature or the Ask mode was switched: tell the bar which sources run.</summary>
    Sources,

    /// <summary>Where Find looks: restart the file index, then refresh the sources.</summary>
    Find,

    /// <summary>An Ask key was rebound: the bar's shortcut table follows the config.</summary>
    Keys,

    /// <summary>A prefix was changed: the bar, its tabs and its hints follow the config.</summary>
    Prefixes,

    /// <summary>The update check was switched: start or stop its timer.</summary>
    Updates,
}

/// <summary>What the Settings window works with: the config store, the bar's features and keyring, the themes and the shell's apply hook.</summary>
/// <param name="Settings">The config and its file.</param>
/// <param name="Bar">The features, the keyring vault and the store.</param>
/// <param name="Themes">Every theme.</param>
/// <param name="Applied">Applies a saved change live; may be called from any thread.</param>
/// <param name="Updates">The update check, for General.</param>
/// <param name="CheckNow">Checks for an update; General shows the outcome.</param>
/// <param name="OpenReleasePage">Opens the found release in the browser.</param>
internal sealed record SettingsHost(SettingsStore Settings, BarController Bar, Registry Themes, Action<SettingsChange> Applied, UpdateCheck? Updates, Action CheckNow, Action OpenReleasePage);

/// <summary>Everything a page draws, read at once off the UI thread: the config, the features and the keyring metadata (never a value).</summary>
/// <param name="Config">The config the page shows.</param>
/// <param name="Features">Every feature, in registration order.</param>
/// <param name="Providers">Providers in page order.</param>
/// <param name="Engines">Decision engines in config order.</param>
/// <param name="Secrets">Whether each integration secret (by full name) is stored, the Spotify sign-in included.</param>
/// <param name="Models">The cached model index.</param>
/// <param name="ModelErrors">The error code of each provider whose last model list could not be read.</param>
/// <param name="Keyring">What the keyring answered.</param>
internal sealed record SettingsData(
    AppConfig Config,
    IReadOnlyList<FeatureView> Features,
    IReadOnlyList<ProviderRow> Providers,
    IReadOnlyList<EngineRow> Engines,
    IReadOnlyDictionary<string, bool> Secrets,
    KeyringState Keyring,
    ModelIndex Models,
    IReadOnlyDictionary<string, string> ModelErrors);

/// <summary>What a page builder gets: the look, the data, and the ways to save a change.</summary>
internal sealed class PageContext(SettingsWindow window, Look look, SettingsHost host, SettingsData data)
{
    /// <summary>The look to draw with.</summary>
    public Look Look => look;

    /// <summary>The host.</summary>
    public SettingsHost Host => host;

    /// <summary>The data to draw.</summary>
    public SettingsData Data => data;

    /// <summary>The config to draw.</summary>
    public AppConfig Config => data.Config;

    /// <summary>The window, as the owner of a dialog.</summary>
    public Window Window => window;

    /// <summary>Saves a config edit at once; a refusal shows on the page. The page then reads everything again.</summary>
    public void Edit(Action<AppConfig> edit, SettingsChange change = SettingsChange.None)
    {
        try
        {
            host.Settings.Edit(edit);
            window.Error = null;
            host.Applied(change);
        }
        catch (FeatureException e)
        {
            window.Error = e.Message;
        }

        window.Reload();
    }

    /// <summary>Runs <paramref name="work"/> off the UI thread (the keyring and the feature registry block); its error shows on the page.</summary>
    public void Run(Func<Task> work, SettingsChange change = SettingsChange.None) => window.Run(work, change);

    /// <summary>Reads everything again and redraws the page.</summary>
    public void Refresh() => window.Reload();

    /// <summary>Whether the panel <paramref name="key"/> (a feature's options, a provider's form) is open.</summary>
    public bool IsOpen(string key) => window.Open.Contains(key);

    /// <summary>Opens or closes the panel <paramref name="key"/>.</summary>
    public void Toggle(string key)
    {
        if (!window.Open.Remove(key))
        {
            window.Open.Add(key);
        }

        window.Render();
    }

    /// <summary>Opens settings page <paramref name="next"/>.</summary>
    public void Go(SettingsPage next) => window.Go(next);

    /// <summary>Shows <paramref name="message"/> as the page's error, or clears it.</summary>
    public void Fail(string? message)
    {
        window.Error = message;
        window.Render();
    }
}

/// <summary>
/// The Settings window (<c>SettingsApp.tsx</c>): the sidebar with an icon per page and the page beside it. Pages are built from a
/// <see cref="SettingsData"/> read off the UI thread, and read again after every change. Ctrl+Tab and Ctrl+Shift+Tab step through the
/// pages, Escape and Ctrl+W close it. It holds no logic: rules live in <c>Flick.Core</c>'s settings classes.
/// </summary>
internal sealed class SettingsWindow : Window
{
    private const double StartWidth = 1000;
    private const double StartHeight = 720;
    private const double PillWidth = 3;
    private const double PillHeight = 16;
    private const double BrandMark = 8;

    private readonly SettingsHost host;
    private readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly Border nav = new() { Width = Kit.NavWidth, BorderThickness = new Thickness(0, 0, 1, 0) };
    private readonly List<Button> navButtons = [];
    private Look look;
    private SettingsPage page;
    private SettingsData? data;
    private int loads;

    /// <summary>Opens on <paramref name="first"/>, drawn with <paramref name="look"/>.</summary>
    public SettingsWindow(SettingsHost host, Look look, SettingsPage first)
    {
        this.host = host;
        this.look = look;
        page = first;
        Title = Brand.DisplayName + " Settings";
        Width = StartWidth;
        Height = StartHeight;
        MinWidth = Kit.NavWidth * 3;
        MinHeight = Kit.NavWidth * 2;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(nav);
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(scroll);
        Content = grid;
        Paint();
        Reload();
    }

    /// <summary>The page's error line, or null.</summary>
    public string? Error { get; set; }

    /// <summary>The open panels, by key.</summary>
    public HashSet<string> Open { get; } = new(StringComparer.Ordinal);

    /// <summary>Shows <paramref name="next"/> and brings the window forward.</summary>
    public void Go(SettingsPage next)
    {
        if (next != page)
        {
            page = next;
            Error = null;
            Open.Clear();
            scroll.Offset = default;
        }

        Render();
        Activate();
    }

    /// <summary>Repaints in <paramref name="next"/>.</summary>
    public void Apply(Look next)
    {
        look = next;
        Paint();
    }

    /// <summary>Reads the data again off the UI thread, then draws the page. A newer reload wins over an older one.</summary>
    public void Reload()
    {
        var generation = ++loads;
        _ = Task.Run(async () =>
        {
            SettingsData? loaded = null;
            try
            {
                loaded = await Load().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // The app quit while the read waited: the features are gone, and so is the window. Nothing to show or log.
                return;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Log.Write("Settings could not be read: " + e.GetType().Name);
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (generation != loads)
                {
                    return;
                }

                if (loaded is null)
                {
                    Error = "Settings could not be read. Close the window and try again.";
                }
                else
                {
                    data = loaded;
                }

                Render();
            });
        });
    }

    /// <summary>Runs <paramref name="work"/> on the pool; its refusal becomes the page's error, then the page reads everything again.</summary>
    public void Run(Func<Task> work, SettingsChange change) => _ = Task.Run(async () =>
    {
        string? error = null;
        try
        {
            await work().ConfigureAwait(false);
            host.Applied(change);
        }
        catch (FeatureException e)
        {
            error = e.Message;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Write("A settings change failed: " + e.GetType().Name);
            error = "That change did not go through. Try again.";
        }

        Dispatcher.UIThread.Post(() =>
        {
            Error = error;
            Reload();
        });
    });

    /// <summary>Draws the sidebar and the page from the last data.</summary>
    public void Render()
    {
        nav.Child = Nav();
        if (data is null)
        {
            scroll.Content = Body([Kit.Caption(Error ?? "Loading…", look)]);
            return;
        }

        var offset = scroll.Offset;
        var parts = Build(new PageContext(this, look, host, data));
        if (Error is { } error)
        {
            parts.Insert(1, Kit.Alert(error, look));
        }

        scroll.Content = Body(parts);
        Dispatcher.UIThread.Post(() => scroll.Offset = offset, DispatcherPriority.Loaded);
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (e.Key == Key.Escape || (ctrl && e.Key == Key.W))
        {
            e.Handled = true;
            Close();
        }
        else if (ctrl && e.Key == Key.Tab)
        {
            e.Handled = true;
            Go(page.Step(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1));
        }
    }

    private List<Control> Build(PageContext context) => page switch
    {
        SettingsPage.General => GeneralPage.Build(context),
        SettingsPage.Appearance => AppearancePage.Build(context),
        SettingsPage.Prefixes => PrefixesPage.Build(context),
        SettingsPage.Snip => SnipPage.Build(context),
        SettingsPage.Providers => ProvidersPage.Build(context),
        SettingsPage.Models => ModelsPage.Build(context),
        SettingsPage.Engine => EnginePage.Build(context),
        SettingsPage.Integrations => IntegrationsPage.Build(context),
        _ => AboutPage.Build(context),
    };

    private async Task<SettingsData> Load()
    {
        var bar = host.Bar;
        await bar.Ready.ConfigureAwait(false);
        var config = host.Settings.Box.Current;
        var features = await bar.Features.Views(config).ConfigureAwait(false);
        if (bar.Vault is not { } vault)
        {
            return new SettingsData(config, features, [], [], new Dictionary<string, bool>(), KeyringState.NoKeyring, bar.Models.Current, bar.ModelErrors);
        }

        var secrets = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var name in config.Integrations.Webhooks.Select(IntegrationSettings.WebhookSecret).Prepend(IntegrationSettings.NotionSecret).Prepend(SpotifyApi.YoutubeSecret).Prepend(SpotifyApi.RefreshSecret).OfType<SecretName>())
        {
            secrets[name.Full] = vault.Info(name).Present;
        }

        return new SettingsData(config, features, ProviderSettings.Rows(config, vault), EngineSettings.Rows(config, vault), secrets, vault.State, bar.Models.Current, bar.ModelErrors);
    }

    private void Paint()
    {
        Background = look.Bg;
        nav.Background = look.Panel;
        nav.BorderBrush = look.Line;
        Render();
    }

    private static StackPanel Body(List<Control> parts)
    {
        var body = new StackPanel
        {
            Spacing = Tokens.Sp9,
            MaxWidth = Tokens.PanelWidth,
            Margin = new Thickness(Tokens.Sp9 + Tokens.Sp9),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        foreach (var part in parts)
        {
            body.Children.Add(part);
        }

        return body;
    }

    // The sidebar: a header, the pages under their group captions, About at the bottom with the version. Up and Down move between items.
    private DockPanel Nav()
    {
        navButtons.Clear();
        var top = new StackPanel { Spacing = Tokens.Sp1, Margin = new Thickness(Tokens.Sp4) };
        var head = Kit.Line(
            new Border { Width = BrandMark, Height = BrandMark, CornerRadius = new CornerRadius(Tokens.Sp1), Background = look.Accent, VerticalAlignment = VerticalAlignment.Center },
            Kit.Text("Settings", look, weight: FontWeight.SemiBold));
        head.Margin = new Thickness(Tokens.Sp4, Tokens.Sp6);
        top.Children.Add(head);
        string? group = null;
        foreach (var each in SettingsPages.All.Where(p => p.Group() is not null))
        {
            if (each.Group() != group)
            {
                group = each.Group();
                top.Children.Add(new TextBlock
                {
                    Text = group,
                    FontFamily = Look.Sans,
                    FontSize = Tokens.FsCaption,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = look.Muted,
                    Margin = new Thickness(Tokens.Sp4, Tokens.Sp6, Tokens.Sp4, Tokens.Sp2),
                });
            }

            top.Children.Add(NavItem(each, each == SettingsPage.Prefixes ? Count() : null));
        }

        var about = NavItem(SettingsPage.About, "v" + Program.Version);
        about.Margin = new Thickness(Tokens.Sp4);
        var dock = new DockPanel();
        DockPanel.SetDock(about, Dock.Bottom);
        dock.Children.Add(about);
        dock.Children.Add(top);
        return dock;
    }

    private string? Count() => data is null ? null : $"{data.Features.Count(f => f.Enabled)}/{data.Features.Count} on";

    private Button NavItem(SettingsPage each, string? meta)
    {
        var current = each == page;
        var pill = new Border
        {
            Width = PillWidth,
            Height = PillHeight,
            CornerRadius = new CornerRadius(PillWidth),
            Background = current ? look.Accent : Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var label = Kit.Text(each.Label(), look);
        label.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = Tokens.Sp5 };
        row.Children.Add(pill);
        var icon = Kit.Icon(each, current ? look.AccentText : look.Muted, Kit.IconSize);
        Grid.SetColumn(icon, 1);
        row.Children.Add(icon);
        Grid.SetColumn(label, 2);
        row.Children.Add(label);
        if (meta is not null)
        {
            var tag = Kit.Caption(meta, look);
            tag.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(tag, 3);
            row.Children.Add(tag);
        }

        var button = new Button
        {
            Content = row,
            MinHeight = Tokens.Row,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0, 0, Tokens.Sp4, 0),
            CornerRadius = new CornerRadius(Tokens.RControl),
            BorderThickness = new Thickness(0),
            Background = current ? look.Sel : Brushes.Transparent,
            Foreground = look.Text,
        };
        Avalonia.Automation.AutomationProperties.SetName(button, each.Label());
        button.Click += (_, _) => Go(each);
        var index = navButtons.Count;
        navButtons.Add(button);
        button.KeyDown += (_, e) =>
        {
            var step = e.Key switch
            {
                Key.Down => 1,
                Key.Up => -1,
                _ => 0,
            };
            if (step != 0)
            {
                e.Handled = true;
                navButtons[(index + step + navButtons.Count) % navButtons.Count].Focus();
            }
        };
        return button;
    }
}
