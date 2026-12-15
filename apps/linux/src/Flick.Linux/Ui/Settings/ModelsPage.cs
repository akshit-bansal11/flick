using Avalonia.Controls;

namespace Flick.Ui.Settings;

/// <summary>
/// Models (<c>Models.tsx</c>): one picker per job, cheapest capable model by default (Auto), the three Ask keys, and each provider's
/// detected models with a refresh. A pick is checked against the index when it is saved; the picker itself offers only models of
/// providers that are on.
/// </summary>
internal static class ModelsPage
{
    /// <summary>The page's parts.</summary>
    public static List<Control> Build(PageContext context)
    {
        var look = context.Look;
        var config = context.Config;
        var index = context.Data.Models;
        List<Control> parts =
        [
            Kit.Header(look, SettingsPage.Models, "Models", "Pick which model answers each job. Auto uses the cheapest model that can do it."),
        ];
        var groups = ModelPickRows.Groups(config, index);
        if (groups.Count == 0)
        {
            parts.Add(Kit.Section(look, "Models", null,
            [
                Kit.Row(look, "Add a provider first", "Models appear here once a provider is added and its models are detected.", controls:
                [
                    Kit.Button(look, "Open Providers", () => context.Go(SettingsPage.Providers), kind: ButtonKind.Primary),
                ]),
            ]));
            return parts;
        }

        foreach (var (title, roles) in ModelPickRows.Sections)
        {
            List<Control> rows = [.. roles.Select(role => Pick(context, groups, role))];
            if (roles.Any(role => role.Role == ModelRole.Ask))
            {
                rows.AddRange(KeyRows(context));
            }

            parts.Add(Kit.Section(look, title, null, rows));
        }

        parts.Add(Kit.Section(look, "Detected models", null, groups.Select(group => Kit.Row(look, group.Title, ModelPickRows.Detected(group), controls:
        [
            Kit.Button(look, "Refresh models", () => context.Host.Bar.RefreshModels(group.ProviderId), "Refresh " + group.Title + " models"),
        ]))));
        return parts;
    }

    private static Control Pick(PageContext context, IReadOnlyList<ModelGroup> groups, RoleRow row)
    {
        var look = context.Look;
        var config = context.Config;
        var index = context.Data.Models;
        var options = groups.SelectMany(g => g.Models.Select(m => (Option: m, Group: g))).ToList();
        var stored = config.Pick(row.Role);
        var at = stored is null ? -1 : options.FindIndex(o => o.Option.Value == stored);
        List<string> items = [ModelPickRows.AutoText(config, index, groups, row.Role), .. options.Select(o => o.Group.Title + " · " + o.Option.Text)];
        var choice = Kit.Choice(look, row.Label, items, at + 1, i =>
            context.Edit(c => ModelPickRows.Pick(c, index, row.Role, i == 0 ? null : options[i - 1].Option.Value)));
        var chosen = stored is null ? null : (stored.Split('/', 2) is [var provider, var model] ? index.Get(provider, model) : null);
        return Kit.Row(look, row.Label, row.Description + (ModelPickRows.Warning(row.Role, chosen) is { } warning ? " " + warning : string.Empty), controls: [choice]);
    }

    // The three rebindable Ask keys: the chord now bound, Change (press the keys), Reset when it is not the default.
    private static IEnumerable<Control> KeyRows(PageContext context)
    {
        var look = context.Look;
        var bound = context.Config.Keys;
        foreach (var (id, label) in AskKeyRules.Rows)
        {
            var now = bound.TryGetValue(id, out var chord) && chord.Length > 0 ? chord : (Shortcuts.DefaultKeys(id) ?? string.Empty);
            List<Control> controls =
            [
                Kit.HotkeyButton(look, label, pressed => context.Edit(c => AskKeyRules.Set(c, id, pressed), SettingsChange.Keys)),
            ];
            if (bound.ContainsKey(id))
            {
                controls.Add(Kit.Button(look, "Reset", () => context.Edit(c => AskKeyRules.Set(c, id, string.Empty), SettingsChange.Keys), "Reset " + label));
            }

            yield return Kit.Row(look, label, null, Kit.Mono(now, look), controls);
        }
    }
}
