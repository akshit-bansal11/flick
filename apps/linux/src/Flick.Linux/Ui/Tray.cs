using Avalonia;
using Avalonia.Controls;
using Flick.Platform;

namespace Flick.Ui;

/// <summary>
/// The tray icon and its menu: Stop recording (only while one runs), Open, Settings, Start at login, Check for updates (Download once a
/// newer release is known), Quit. A StatusNotifierItem, so stock GNOME needs the AppIndicator extension to show it (install.sh says so).
/// Handlers run on the UI thread and none may throw.
/// </summary>
internal sealed class Tray : IDisposable
{
    private readonly TrayIcon icon;
    private readonly NativeMenu menu = new();
    private readonly NativeMenuItem stopRow = new("Stop recording");
    private readonly NativeMenuItem autostartRow = new("Start at login") { ToggleType = MenuItemToggleType.CheckBox };
    private readonly NativeMenuItem updateRow = new("Check for updates");
    private readonly Autostart autostart = Autostart.ForCurrentUser();

    /// <summary>
    /// Puts the icon on <paramref name="app"/>'s tray. <paramref name="open"/> shows the bar, <paramref name="settings"/> the Settings window,
    /// <paramref name="update"/> checks for an update or opens the release page of the one found; <paramref name="stopRecording"/> stops
    /// the recording (its row shows only while one runs); <paramref name="quit"/> ends the app.
    /// </summary>
    public Tray(Application app, Look look, Action open, Action settings, Action update, Action stopRecording, Action quit)
    {
        stopRow.Click += (_, _) => stopRecording();
        var openRow = new NativeMenuItem("Open " + Brand.DisplayName);
        openRow.Click += (_, _) => open();
        var settingsRow = new NativeMenuItem("Settings");
        settingsRow.Click += (_, _) => settings();
        autostartRow.Click += (_, _) => Toggle();
        updateRow.Click += (_, _) => update();
        var quitRow = new NativeMenuItem("Quit " + Brand.DisplayName);
        quitRow.Click += (_, _) => quit();

        menu.Add(openRow);
        menu.Add(settingsRow);
        menu.Add(autostartRow);
        menu.Add(updateRow);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(quitRow);
        // Read each time the menu opens, so it never shows a stale state; whether every desktop raises this is UNVERIFIED.
        menu.Opening += (_, _) => autostartRow.IsChecked = autostart.Enabled;
        autostartRow.IsChecked = autostart.Enabled;

        icon = new TrayIcon { Icon = IconOf(look), ToolTipText = Brand.DisplayName, Menu = menu, IsVisible = true };
        TrayIcon.SetIcons(app, new TrayIcons { icon });
    }

    /// <summary>
    /// While a recording runs (<paramref name="tip"/> says how to stop it), the tooltip says so and the menu starts with Stop recording;
    /// null puts both back. UI thread.
    /// </summary>
    public void Recording(string? tip)
    {
        icon.ToolTipText = tip ?? Brand.DisplayName;
        if (tip is null)
        {
            _ = menu.Items.Remove(stopRow);
        }
        else if (!menu.Items.Contains(stopRow))
        {
            menu.Items.Insert(0, stopRow);
        }
    }

    /// <summary>Turns the update row into Download for <paramref name="version"/>. UI thread.</summary>
    public void OfferUpdate(string version) => updateRow.Header = $"Download {Brand.DisplayName} {version}";

    /// <summary>Redraws the mark for a new look.</summary>
    public void Apply(Look look) => icon.Icon = IconOf(look);

    /// <summary>Removes the icon.</summary>
    public void Dispose() => icon.Dispose();

    private static WindowIcon IconOf(Look look)
    {
        using var png = Mark.Png(look);
        return new WindowIcon(png);
    }

    private void Toggle()
    {
        // A failed write is logged by Autostart; the row then shows what is really on disk.
        _ = autostart.Set(!autostart.Enabled);
        autostartRow.IsChecked = autostart.Enabled;
    }
}
