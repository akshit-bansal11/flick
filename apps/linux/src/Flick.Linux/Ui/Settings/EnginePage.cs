using Avalonia.Controls;

namespace Flick.Ui.Settings;

/// <summary>
/// Decision engine (<c>Decision.tsx</c>): the engines that rank natural-language Find results, each with its switch, base URL and key,
/// plus how many candidates they see and the score threshold. Engines receive file names and parent folders only.
/// </summary>
internal static class EnginePage
{
    /// <summary>The page's parts.</summary>
    public static List<Control> Build(PageContext context)
    {
        var look = context.Look;
        var decision = context.Config.Decision;
        var candidates = Kit.Field(look, decision.Candidates.ToString(System.Globalization.CultureInfo.InvariantCulture), "Candidates", mono: true, width: Kit.FieldWidth / 3);
        var threshold = Kit.Field(look, decision.Threshold.ToString(System.Globalization.CultureInfo.InvariantCulture), "Threshold", mono: true, width: Kit.FieldWidth / 3);
        var save = Kit.Button(look, "Save", () =>
        {
            try
            {
                var (count, score) = EngineSettings.Limits(candidates.Text ?? string.Empty, threshold.Text ?? string.Empty);
                Apply(context, "llm", new EnginePatch(Candidates: count, Threshold: score));
            }
            catch (FeatureException e)
            {
                context.Fail(e.Message);
            }
        }, "Save candidates and threshold");
        return
        [
            Kit.Header(look, SettingsPage.Engine, "Decision engine", "Ranks natural-language Find results. Engines see file names and parent folders, never contents."),
            Kit.Section(look, "Engines", "Tried in this order; the first that answers wins.", context.Data.Engines.Select(row => Row(context, row))),
            Kit.Section(look, "Ranking", null,
            [
                Kit.Row(look, "Candidates and threshold", "How many files an engine ranks (1 to 8), and the score a match needs (0 to 1).", controls: [candidates, threshold, save]),
            ]),
        ];
    }

    private static Control Row(PageContext context, EngineRow row)
    {
        var look = context.Look;
        var panel = "engine:" + row.Id;
        var open = context.IsOpen(panel);
        List<Control> controls = [];
        if (row.HasUrl)
        {
            controls.Add(Kit.Button(look, open ? "Hide options" : "Options", () => context.Toggle(panel), row.Title + " options"));
        }

        controls.Add(Kit.Switch(look, row.Title, row.Enabled, on => Apply(context, row.Id, new EnginePatch(Enabled: on))));
        Control? body = null;
        if (open && row.HasUrl)
        {
            var form = Kit.Stack(Kit.SavedField(look, "Base URL", row.BaseUrl, url => Apply(context, row.Id, new EnginePatch(BaseUrl: url)), EngineRow.UrlHelp));
            if (row.CanKey && row.KeyName is { } name)
            {
                form.Children.Add(Key(context, row, name));
            }

            body = form;
        }

        return Kit.Row(look, row.Title, row.Summary, row.Status is { } status ? Kit.Pill(look, ok: false, status) : null, controls, body);
    }

    // The engine's key: saved or not, with Add, Replace and Remove. Never the value.
    private static Control Key(PageContext context, EngineRow row, SecretName name)
    {
        var look = context.Look;
        var canSave = context.Data.Keyring == KeyringState.Ready;
        List<Control> controls =
        [
            Kit.Button(look, row.KeyPresent ? "Replace" : "Add key", () => KeyEntryDialog.Show(context, row.Title, name, row.KeyPresent), (row.KeyPresent ? "Replace key for " : "Add key for ") + row.Title, enabled: canSave),
        ];
        if (row.KeyPresent && context.Host.Bar.Vault is { } vault)
        {
            controls.Add(Kit.Button(look, "Remove", () => context.Run(() =>
            {
                SecretSettings.Delete(name, vault);
                return Task.CompletedTask;
            }), "Remove key for " + row.Title, ButtonKind.Danger));
        }

        return Kit.Row(look, "Key", KeyDialog.KeyHelp(name.Host), Kit.Pill(look, row.KeyPresent, row.KeyPresent ? "Key saved" : "No key"), controls);
    }

    // Saves the patch off the UI thread (the keyring is asked whether a key must go); the key bound to an old host is deleted after.
    private static void Apply(PageContext context, string id, EnginePatch patch) => context.Run(() =>
    {
        if (context.Host.Bar.Vault is not { } vault)
        {
            throw FeatureException.Other(KeyringText.NoKeyring);
        }

        SecretName? doomed = null;
        context.Host.Settings.Edit(c => doomed = EngineSettings.Apply(patch, id, c, vault));
        if (doomed is not null && vault.Info(doomed).Present)
        {
            SecretSettings.Delete(doomed, vault);
        }

        return Task.CompletedTask;
    });
}
