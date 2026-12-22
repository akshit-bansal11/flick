using Avalonia.Controls;
using Flick.Platform;

namespace Flick.Ui.Settings;

/// <summary>
/// General (<c>General.tsx</c>): the launcher hotkey, launch at login, the daily update check (notify only: Linux installs nothing), where
/// Find looks, Clear history and Take the tour. Linux has no program scan, so that row is left out.
/// </summary>
internal static class GeneralPage
{
    private const string ClearPanel = "clear-history";

    /// <summary>The page's parts.</summary>
    public static List<Control> Build(PageContext context)
    {
        var look = context.Look;
        var config = context.Config;
        var launcher = HotkeySettings.Bindings(config).First(b => b.Id == HotkeySettings.Launcher);
        var startup = Kit.Switch(look, "Launch at login", config.General.LaunchAtStartup, on => SetStartup(context, on));
        return
        [
            Kit.Header(look, SettingsPage.General, "General", "How " + Brand.DisplayName + " opens and where Find looks."),
            Kit.Section(look, "Launcher", null,
            [
                HotkeyRow(context, launcher, "Opens and hides the bar."),
                Kit.Row(look, "Launch at login", "Starts in the tray when you log in.", controls: [startup]),
            ]),
            Kit.Section(look, "Updates", null,
            [
                VersionRow(context),
                Kit.Row(look, "Check for updates daily", "Asks GitHub whether a newer release exists. Nothing else is sent, and nothing installs.", controls:
                [
                    Kit.Switch(look, "Check for updates daily", config.General.CheckUpdates, on => context.Edit(c => c.General.CheckUpdates = on, SettingsChange.Updates)),
                ]),
            ]),
            Kit.Section(look, "Find", "Find watches these folders. Changes restart the file index.",
            [
                Kit.Row(look, "Index mounted drives", "Also index drives under /media and /mnt.", controls:
                [
                    Kit.Switch(look, "Index mounted drives", config.Modes.Find.IncludeDrives, on => context.Edit(c => c.Modes.Find.IncludeDrives = on, SettingsChange.Find)),
                ]),
                Kit.Row(look, "Folders", "Home folders indexed by default: " + string.Join(", ", config.Modes.Find.Roots) + ".", body: Folders(context)),
            ]),
            Kit.Section(look, "History", null, [ClearRow(context)]),
            Kit.Section(look, "Help", null,
            [
                Kit.Row(look, "Tour", "A 2-minute tour of every mode.", controls:
                [
                    Kit.Button(look, "Take the tour", () => new OnboardingWindow(context.Host.Settings, look, tourOnly: true, () => { }).Show(context.Window)),
                ]),
            ]),
        ];
    }

    /// <summary>
    /// A hotkey row: the shortcut, Change (records keys, checks them, then saves), and on Wayland the reason the desktop must bind it.
    /// Snip hotkeys may also be cleared, and name their own Wayland hint.
    /// </summary>
    public static Control HotkeyRow(PageContext context, HotkeyBinding binding, string description, bool clearable = false, string? onWayland = null)
    {
        var look = context.Look;
        var wayland = !Session.Hotkey(Session.Current).IsAvailable;
        var text = binding.Accelerator.Length == 0 ? "Not set" : HotkeySettings.Display(binding.Accelerator);
        List<Control> controls =
        [
            Kit.HotkeyButton(look, binding.Label, combo =>
            {
                if (HotkeySettings.Validate(combo, binding.Id, context.Config) is { } why)
                {
                    context.Fail(why);
                    return;
                }

                context.Edit(c => HotkeySettings.Set(combo, binding.Id, c), SettingsChange.Hotkeys);
            }),
        ];
        if (clearable && binding.Accelerator.Length > 0)
        {
            controls.Add(Kit.Button(look, "Clear", () => context.Edit(c => HotkeySettings.Set(string.Empty, binding.Id, c), SettingsChange.Hotkeys), "Clear " + binding.Label));
        }

        var label = char.ToUpperInvariant(binding.Label[0]) + binding.Label[1..];
        return Kit.Row(look, label, wayland ? description + " " + (onWayland ?? Session.HotkeyOnWayland) : description, Kit.Mono(text, look), controls);
    }

    private static Control VersionRow(PageContext context)
    {
        var state = context.Host.Updates?.State ?? new UpdateState(UpdateStateKind.NeverChecked);
        var button = Kit.Button(context.Look, state.ButtonTitle, state.Kind == UpdateStateKind.Available ? context.Host.OpenReleasePage : context.Host.CheckNow, enabled: state.Kind != UpdateStateKind.Checking);
        return Kit.Row(context.Look, Brand.DisplayName + " " + Program.Version, state.Text(DateTimeOffset.Now, TimeZoneInfo.Local), controls: [button]);
    }

    private static void SetStartup(PageContext context, bool on)
    {
        // The desktop entry is the switch; the config flag follows it, as on Windows.
        if (!Autostart.ForCurrentUser().Set(on))
        {
            context.Fail("Launch at login could not be changed: the autostart folder is not writable.");
            return;
        }

        context.Edit(c => c.General.LaunchAtStartup = on);
    }

    private static StackPanel Folders(PageContext context)
    {
        var look = context.Look;
        var list = Kit.Stack();
        foreach (var folder in context.Config.Modes.Find.ExtraRoots)
        {
            list.Children.Add(Kit.Line(
                Kit.Mono(folder, look),
                Kit.Button(look, "Remove", () => context.Edit(c => GeneralSettings.RemoveRoot(folder, c), SettingsChange.Find), "Remove " + folder, ButtonKind.Danger)));
        }

        var field = Kit.Field(look, string.Empty, "Folder to index", "/home/you/Projects", mono: true);
        list.Children.Add(Kit.Line(field, Kit.Button(look, "Add folder", () =>
        {
            var path = field.Text ?? string.Empty;
            if (!Directory.Exists(path.Trim()))
            {
                context.Fail("That folder does not exist.");
                return;
            }

            context.Edit(c => GeneralSettings.AddRoot(path, c), SettingsChange.Find);
        })));
        return list;
    }

    // Clear history asks first: it cannot be undone.
    private static Control ClearRow(PageContext context)
    {
        var look = context.Look;
        if (!context.IsOpen(ClearPanel))
        {
            return Kit.Row(look, "Clear history", "Forgets what you opened most, learned prefixes, cached answers and clipboard history.", controls:
            [
                Kit.Button(look, "Clear history", () => context.Toggle(ClearPanel), kind: ButtonKind.Danger),
            ]);
        }

        return Kit.Row(look, "Clear all history?", "This cannot be undone.", controls:
        [
            Kit.Button(look, "Cancel", () => context.Toggle(ClearPanel)),
            Kit.Button(look, "Clear", () =>
            {
                context.Toggle(ClearPanel);
                context.Run(() =>
                {
                    (context.Host.Bar.Features.Get("frecency") as FrecencyFeature)?.ClearHistory();
                    context.Host.Bar.Store?.Clear(ClearScope.All);
                    return Task.CompletedTask;
                });
            }, "Clear all history", ButtonKind.Danger),
        ]);
    }
}
