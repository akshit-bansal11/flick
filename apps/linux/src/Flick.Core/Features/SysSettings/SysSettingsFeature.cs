using System.Text.Json.Nodes;

namespace Flick;

/// <summary>The desktop environment the settings jump targets, from <c>XDG_CURRENT_DESKTOP</c>.</summary>
internal enum SettingsDesktop
{
    /// <summary>Neither GNOME nor KDE: nothing is offered.</summary>
    Other,

    /// <summary>GNOME: <c>gnome-control-center</c> panels and the <c>color-scheme</c> key.</summary>
    Gnome,

    /// <summary>KDE Plasma: <c>systemsettings</c> and <c>plasma-apply-colorscheme</c>.</summary>
    Kde,
}

/// <summary>What the settings feature needs from the desktop. The Linux shell implements it over gsettings, plasma-apply-colorscheme and the portal; tests use a fake.</summary>
internal interface ISettingsBackend
{
    /// <summary>The running desktop.</summary>
    SettingsDesktop Desktop { get; }

    /// <summary>Applies the dark (true) or light (false) colour scheme. Null when it worked, else a sentence for the user.</summary>
    Task<string?> SetDark(bool dark, CancellationToken cancellationToken);

    /// <summary>Whether the desktop prefers dark; null when it cannot tell. Blocks up to a deadline: only called from <c>Execute</c>, never from <c>Query</c>.</summary>
    bool? PrefersDark();
}

/// <summary>
/// Settings pages and the dark mode switch, in the <c>&gt;</c> list and in plain search, as <c>crates/features/src/winsettings</c>. A page row
/// opens its panel with the desktop's own tool; a toggle row sets the colour scheme. <c>Query</c> reads memory only. Panel ids are the ones
/// gnome-control-center registers in <c>shell/cc-panel-loader.c</c>; the colour scheme key is <c>org.gnome.desktop.interface color-scheme</c>
/// (<c>prefer-dark</c> or <c>prefer-light</c>).
/// </summary>
internal sealed class SysSettingsFeature(ISettingsBackend backend, IProcessLauncher launcher) : IFeature
{
    private const int Limit = 5;
    private const float ScoreScale = 0.9f;

    private static readonly Page[] GnomePages =
    [
        new("display", "Display settings", "display", ["screen", "resolution", "brightness", "scale"]),
        new("sound", "Sound settings", "sound", ["audio", "volume", "speakers"]),
        new("notifications", "Notification settings", "notifications", ["notifications"]),
        new("power", "Power settings", "power", ["battery", "sleep", "power saver"]),
        new("multitasking", "Multitasking settings", "multitasking", ["hot corner", "workspaces"]),
        new("wifi", "Wi-Fi settings", "wifi", ["wifi", "wireless", "wi-fi"]),
        new("network", "Network settings", "network", ["ethernet", "vpn", "proxy"]),
        new("bluetooth", "Bluetooth settings", "bluetooth", ["bluetooth", "pairing"]),
        new("background", "Background settings", "background", ["wallpaper", "desktop background"]),
        new("color", "Colour settings", "color", ["colour", "color profiles", "icc"]),
        new("keyboard", "Keyboard settings", "keyboard", ["shortcuts", "input sources", "layout"]),
        new("mouse", "Mouse and touchpad settings", "mouse", ["touchpad", "pointer", "scrolling"]),
        new("printers", "Printer settings", "printers", ["printers", "printing"]),
        new("applications", "Apps settings", "applications", ["default apps", "default applications"]),
        new("online_accounts", "Online accounts", "online-accounts", ["accounts", "google account"]),
        new("privacy", "Privacy settings", "privacy", ["location", "camera", "microphone", "history"]),
        new("search", "Search settings", "search", ["search locations"]),
        new("sharing", "Sharing settings", "sharing", ["screen sharing", "remote desktop", "file sharing"]),
        new("system", "System settings", "system", ["system"]),
        new("universal_access", "Accessibility settings", "universal-access", ["accessibility", "universal access", "zoom"]),
        new("wellbeing", "Screen time settings", "wellbeing", ["digital wellbeing", "screen time"]),
    ];

    private static readonly Toggle[] Toggles =
    [
        new("dark_on", "Dark mode on", ["dark mode on", "dark on", "dark theme"], true),
        new("dark_off", "Dark mode off", ["dark mode off", "dark off", "light mode", "light theme"], false),
        new("dark_toggle", "Toggle dark mode", ["toggle dark mode", "toggle dark", "toggle theme", "dark mode"], null),
    ];

    private readonly Lock gate = new();
    private bool? dark;
    private bool running;

    /// <inheritdoc />
    public string Id => "syssettings";

    /// <inheritdoc />
    public string Title => "System settings";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Jump to a settings page and switch dark mode on, off or back.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <summary>The GNOME pages, for tests: id, title and the panel name.</summary>
    public static IReadOnlyList<(string Id, string Title, string Panel)> PageTable { get; } = [.. GnomePages.Select(page => (page.Id, page.Title, page.Panel))];

    /// <summary>The desktop named by <c>XDG_CURRENT_DESKTOP</c>, a colon-separated list such as <c>ubuntu:GNOME</c>.</summary>
    public static SettingsDesktop DesktopOf(string? currentDesktop)
    {
        var names = (currentDesktop ?? string.Empty).Split(':', StringSplitOptions.RemoveEmptyEntries);
        return names.Any(name => name.Equals("GNOME", StringComparison.OrdinalIgnoreCase)) ? SettingsDesktop.Gnome
            : names.Any(name => name.Equals("KDE", StringComparison.OrdinalIgnoreCase)) ? SettingsDesktop.Kde
            : SettingsDesktop.Other;
    }

    /// <summary>Whether a toggle id means dark on (true), off (false) or switch (null); throws for an unknown id.</summary>
    public static bool? ToggleTarget(string id)
    {
        var toggle = Array.Find(Toggles, candidate => candidate.Id == id) ?? throw FeatureException.Other("unknown settings row");
        return toggle.Dark;
    }

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        lock (gate)
        {
            running = true;
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (gate)
        {
            running = false;
            dark = null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        var text = input.Text.Trim();
        bool? last;
        lock (gate)
        {
            if (text.Length == 0 || !running)
            {
                return [];
            }

            last = dark;
        }

        var desktop = backend.Desktop;
        if (desktop == SettingsDesktop.Other)
        {
            return [];
        }

        var state = last switch
        {
            true => "Dark mode is on",
            false => "Dark mode is off",
            null => "Switch between dark and light",
        };
        List<Item> hits = [];
        if (desktop == SettingsDesktop.Gnome)
        {
            foreach (var page in GnomePages)
            {
                if (Best(text, page.Title, page.Aliases) is { } pageScore)
                {
                    hits.Add(new Item($"syssettings:{page.Id}", ItemKind.Command, page.Title, "syssettings")
                    {
                        Subtitle = "System settings",
                        Score = pageScore * ScoreScale,
                        Actions = [ActionKind.Primary],
                        Payload = new JsonObject { ["panel"] = page.Panel },
                    });
                }
            }
        }
        else if (Best(text, "System Settings", ["settings", "system settings", "control panel"]) is { } kdeScore)
        {
            hits.Add(new Item("syssettings:kde", ItemKind.Command, "System Settings", "syssettings")
            {
                Subtitle = "KDE",
                Score = kdeScore * ScoreScale,
                Actions = [ActionKind.Primary],
                Payload = new JsonObject { ["panel"] = string.Empty },
            });
        }

        foreach (var toggle in Toggles)
        {
            if (Best(text, toggle.Title, toggle.Aliases) is { } toggleScore)
            {
                hits.Add(new Item($"syssettings:{toggle.Id}", ItemKind.Command, toggle.Title, "syssettings")
                {
                    Subtitle = state,
                    Score = toggleScore * ScoreScale,
                    Actions = [ActionKind.Primary],
                    Payload = new JsonObject { ["toggle"] = toggle.Id },
                });
            }
        }

        return [.. hits.OrderByDescending(hit => hit.Score).ThenBy(hit => hit.Id, StringComparer.Ordinal).Take(Limit)];
    }

    /// <inheritdoc />
    public async Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind != ActionKind.Primary)
        {
            throw FeatureException.Other("unsupported action");
        }

        if (item.Payload?["panel"] is JsonValue panelValue && panelValue.TryGetValue<string>(out var panel))
        {
            IReadOnlyList<string> argv = backend.Desktop == SettingsDesktop.Kde ? ["systemsettings"] : ["gnome-control-center", panel];
            return launcher.Start(argv, null) is { } error ? throw FeatureException.Other($"Could not open settings ({error})") : new Outcome.HideLauncher();
        }

        var id = item.Payload?["toggle"] is JsonValue toggleValue && toggleValue.TryGetValue<string>(out var text) ? text : string.Empty;
        var target = ToggleTarget(id);
        var now = target ?? !(backend.PrefersDark() ?? false);
        if (await backend.SetDark(now, cancellationToken).ConfigureAwait(false) is { } failure)
        {
            throw FeatureException.Other(failure);
        }

        lock (gate)
        {
            dark = now;
        }

        return new Outcome.Done();
    }

    private static float? Best(string query, string title, string[] aliases)
    {
        var best = Keywords.Score(query, title);
        foreach (var alias in aliases)
        {
            if (Keywords.Score(query, alias) is { } score && (best is null || score > best))
            {
                best = score;
            }
        }

        return best;
    }

    private sealed record Page(string Id, string Title, string Panel, string[] Aliases);

    private sealed record Toggle(string Id, string Title, string[] Aliases, bool? Dark);
}
