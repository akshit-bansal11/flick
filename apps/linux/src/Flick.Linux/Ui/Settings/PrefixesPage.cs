using Avalonia.Controls;

namespace Flick.Ui.Settings;

/// <summary>
/// Prefixes (<c>Prefixes.tsx</c>): one section per prefix with its mode switch and the features under it, each with its own switch and
/// an Options form. A feature this session cannot run is drawn muted with the reason, and its switch is off.
/// </summary>
internal static class PrefixesPage
{
    /// <summary>The page's parts.</summary>
    public static List<Control> Build(PageContext context)
    {
        var look = context.Look;
        List<Control> parts =
        [
            Kit.Header(look, SettingsPage.Prefixes, "Prefixes", "Turn modes and the modules behind them on or off. Off means stopped."),
        ];
        foreach (var (group, features) in PrefixGroups.Layout(context.Data.Features))
        {
            List<Control> rows = [];
            if (group.Toggle is { } toggle)
            {
                rows.Add(Kit.Row(look, group.ToggleLabel, null, controls:
                [
                    Kit.Switch(look, group.ToggleLabel, ModeOn(context.Config, toggle), on => SetMode(context, toggle, on)),
                ]));
            }

            rows.AddRange(features.Select(feature => FeatureRow(context, feature)));
            var title = group.Mode is { } mode ? $"{group.Title}  {mode.Prefix()}" : group.Title;
            parts.Add(Kit.Section(look, title, group.Summary, rows));
        }

        return parts;
    }

    /// <summary>A feature's row: its switch, an Options button when it has options, and the form when open.</summary>
    public static Control FeatureRow(PageContext context, FeatureView feature)
    {
        var look = context.Look;
        var unavailable = feature.Status == FeatureState.Unavailable;
        var panel = "options:" + feature.Id;
        List<Control> controls = [];
        if (feature.Schema.Fields.Count > 0 && !unavailable)
        {
            controls.Add(Kit.Button(look, context.IsOpen(panel) ? "Hide options" : "Options", () => context.Toggle(panel), feature.Title + " options"));
        }

        controls.Add(Kit.Switch(look, feature.Title, feature.Enabled && !unavailable, on => SetFeature(context, feature.Id, on), enabled: !unavailable));
        var description = unavailable ? feature.Error ?? "Not available in this session." : feature.Summary;
        if (feature.Status == FeatureState.Failed && feature.Error is { } error)
        {
            description += " Failed: " + error;
        }

        var body = context.IsOpen(panel) && !unavailable ? SchemaFormView.Build(context, feature) : null;
        return Kit.Row(look, feature.Title, description, controls: controls, body: body, muted: unavailable);
    }

    /// <summary>Turns a feature on or off through the registry, then writes the config.</summary>
    public static void SetFeature(PageContext context, string id, bool on)
    {
        var host = context.Host;
        context.Run(async () =>
        {
            host.Settings.Check();
            await host.Bar.Features.SetEnabled(id, on, host.Bar.Context).ConfigureAwait(false);
            host.Settings.Save();
        }, SettingsChange.Sources);
    }

    private static bool ModeOn(AppConfig config, string toggle) => toggle == "query" ? config.Modes.Query.Enabled : config.Modes.Find.Enabled;

    // Find and Ask are modes, not features: the config changes, then the registry applies it.
    private static void SetMode(PageContext context, string toggle, bool on)
    {
        var host = context.Host;
        context.Run(async () =>
        {
            host.Settings.Edit(c =>
            {
                if (toggle == "query")
                {
                    c.Modes.Query.Enabled = on;
                }
                else
                {
                    c.Modes.Find.Enabled = on;
                }
            });
            await host.Bar.Features.ApplyConfig(host.Settings.Box.Current, host.Bar.Context).ConfigureAwait(false);
        }, SettingsChange.Sources);
    }
}
