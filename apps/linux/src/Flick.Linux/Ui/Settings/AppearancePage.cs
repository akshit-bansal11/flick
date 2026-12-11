using Avalonia.Controls;

namespace Flick.Ui.Settings;

/// <summary>
/// Appearance (<c>Appearance.tsx</c>): the colour scheme and a theme for each of the dark and light slots. Changes repaint at once. VS
/// Code theme import is not on Linux yet.
/// </summary>
internal static class AppearancePage
{
    /// <summary>The page's parts.</summary>
    public static List<Control> Build(PageContext context)
    {
        var look = context.Look;
        var appearance = context.Config.Appearance;
        var themes = context.Host.Themes;
        var schemes = GeneralSettings.Schemes;
        var scheme = Kit.Choice(look, "Colour scheme", [.. schemes.Select(s => s.Label)], Index(schemes.Select(s => s.Id), appearance.Scheme), i =>
            context.Edit(c => GeneralSettings.SetAppearance(c, themes, scheme: schemes[i].Id), SettingsChange.Look));
        return
        [
            Kit.Header(look, SettingsPage.Appearance, "Appearance", "Colours for the bar, Snip and this window."),
            Kit.Section(look, "Theme", null,
            [
                Kit.Row(look, "Colour scheme", "System follows your desktop's dark or light preference.", controls: [scheme]),
                Slot(context, dark: true, appearance.DarkId),
                Slot(context, dark: false, appearance.LightId),
            ]),
        ];
    }

    private static int Index(IEnumerable<string> ids, string id) => Math.Max(0, ids.ToList().IndexOf(id));

    private static Control Slot(PageContext context, bool dark, string current)
    {
        var look = context.Look;
        var themes = context.Host.Themes;
        var list = GeneralSettings.ThemesFor(dark, themes);
        var label = dark ? "Dark theme" : "Light theme";
        var choice = Kit.Choice(look, label, [.. list.Select(t => t.Seed.Name)], Index(list.Select(t => t.Seed.Id), current), i =>
        {
            var id = list[i].Seed.Id;
            context.Edit(c => GeneralSettings.SetAppearance(c, themes, darkTheme: dark ? id : null, lightTheme: dark ? null : id), SettingsChange.Look);
        });
        return Kit.Row(look, label, dark ? "Used while the scheme is dark." : "Used while the scheme is light.", controls: [choice]);
    }
}
