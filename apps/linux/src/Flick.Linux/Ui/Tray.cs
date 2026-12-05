using Avalonia;
using Avalonia.Controls;
using Flick.Platform;

namespace Flick.Ui;

/// <summary>
/// The tray icon and its menu: Open, Start at login, Quit. A StatusNotifierItem, so stock GNOME needs the AppIndicator extension
/// to show it (install.sh says so). Handlers run on the UI thread and none may throw.
/// </summary>
internal sealed class Tray : IDisposable
{
    private readonly TrayIcon icon;
    private readonly NativeMenuItem autostartRow = new("Start at login") { ToggleType = MenuItemToggleType.CheckBox };
    private readonly Autostart autostart = Autostart.ForCurrentUser();

    /// <summary>Puts the icon on <paramref name="app"/>'s tray. <paramref name="open"/> shows the bar; <paramref name="quit"/> ends the app.</summary>
    public Tray(Application app, Look look, Action open, Action quit)
    {
        var openRow = new NativeMenuItem("Open " + Brand.DisplayName);
        openRow.Click += (_, _) => open();
        autostartRow.Click += (_, _) => Toggle();
        var quitRow = new NativeMenuItem("Quit " + Brand.DisplayName);
        quitRow.Click += (_, _) => quit();

        var menu = new NativeMenu();
        menu.Add(openRow);
        menu.Add(autostartRow);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(quitRow);
        // Read each time the menu opens, so it never shows a stale state; whether every desktop raises this is UNVERIFIED.
        menu.Opening += (_, _) => autostartRow.IsChecked = autostart.Enabled;
        autostartRow.IsChecked = autostart.Enabled;

        icon = new TrayIcon { Icon = IconOf(look), ToolTipText = Brand.DisplayName, Menu = menu, IsVisible = true };
        TrayIcon.SetIcons(app, new TrayIcons { icon });
    }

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
