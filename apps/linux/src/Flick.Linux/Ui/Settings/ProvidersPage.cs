using Avalonia.Controls;

namespace Flick.Ui.Settings;

/// <summary>
/// AI providers (<c>Providers.tsx</c>): every provider by group, in fallback order, with its switch, Options (base URL, model, effort)
/// and its key. Keys are write-only (ADR-011): the page shows only whether one is saved, its last four characters, its host and when it
/// was last used. A base URL that moves to another host drops the key bound to the old one.
/// Each row names the models detected from its list (and why a list could not be read); Options refreshes it. Probing and key tests are not
/// on Linux yet.
/// </summary>
internal static class ProvidersPage
{
    /// <summary>The page's parts.</summary>
    public static List<Control> Build(PageContext context)
    {
        var look = context.Look;
        List<Control> parts =
        [
            Kit.Header(look, SettingsPage.Providers, "AI providers", "Ask, Translate and Snip use the first provider that is on and answers."),
        ];
        if (context.Data.Keyring != KeyringState.Ready)
        {
            parts.Add(Kit.Alert(KeyringNote(context.Data.Keyring), look));
        }

        foreach (var (group, title) in ProviderSettings.Groups)
        {
            List<ProviderRow> rows = [.. context.Data.Providers.Where(r => r.Group == group)];
            if (rows.Count > 0)
            {
                parts.Add(Kit.Section(look, title, null, rows.Select((row, i) => Row(context, row, i, rows.Count))));
            }
        }

        var id = Kit.Field(look, string.Empty, "New provider id", "my-server", mono: true);
        parts.Add(Kit.Section(look, "Add a provider", "Any OpenAI-compatible server. Use letters, digits and dashes.",
        [
            Kit.Row(look, "Provider id", null, controls:
            [
                id,
                Kit.Button(look, "Add", () => context.Edit(c => ProviderSettings.Add(id.Text ?? string.Empty, c)), "Add provider"),
            ]),
        ]));
        return parts;
    }

    /// <summary>What the page says when the keyring cannot take a key.</summary>
    public static string KeyringNote(KeyringState state) => state switch
    {
        KeyringState.Locked => KeyringText.Locked,
        KeyringState.Failed => KeyringText.Failed,
        _ => KeyringText.NoKeyring,
    };

    /// <summary>The key line of a row: the masked key with Replace and Remove, or Add key.</summary>
    public static Control KeyRow(PageContext context, string title, SecretName name, SecretInfo? key)
    {
        var look = context.Look;
        var canSave = context.Data.Keyring == KeyringState.Ready;
        if (key is null)
        {
            return Kit.Row(look, "API key", KeyDialog.KeyHelp(name.Host), Kit.Pill(look, ok: false, "No key"),
            [
                Kit.Button(look, "Add key", () => KeyEntryDialog.Show(context, title, name, replace: false), "Add key for " + title, ButtonKind.Primary, canSave),
            ]);
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var vault = context.Host.Bar.Vault;
        return Kit.Row(look, "API key", "Added " + KeyDialog.Relative(key.AddedAt, now) + ".", Kit.Mono(KeyDialog.Masked(key, now), look),
        [
            Kit.Button(look, "Replace", () => KeyEntryDialog.Show(context, title, name, replace: true), "Replace key for " + title, enabled: canSave),
            Kit.Button(look, "Remove", () => context.Run(() =>
            {
                if (vault is not null)
                {
                    SecretSettings.Delete(name, vault);
                }

                return Task.CompletedTask;
            }), "Remove key for " + title, ButtonKind.Danger),
        ]);
    }

    private static Control Row(PageContext context, ProviderRow row, int index, int count)
    {
        var look = context.Look;
        var panel = "provider:" + row.Id;
        var open = context.IsOpen(panel);
        List<Control> controls =
        [
            Kit.Button(look, "↑", () => context.Edit(c => ProviderSettings.Move(row.Id, -1, c)), "Move " + row.Title + " up", enabled: index > 0),
            Kit.Button(look, "↓", () => context.Edit(c => ProviderSettings.Move(row.Id, 1, c)), "Move " + row.Title + " down", enabled: index < count - 1),
            Kit.Button(look, open ? "Hide options" : "Options", () => context.Toggle(panel), row.Title + " options"),
            Kit.Switch(look, row.Title, row.Enabled, on => Apply(context, row.Id, new ProviderPatch(Enabled: on))),
        ];
        var value = row.Status is { } status ? Kit.Pill(look, row.Key is not null, status) : null;
        var detected = ModelPickRows.DetectionText(context.Data.Models.Providers.GetValueOrDefault(row.Id));
        var failure = context.Data.ModelErrors.TryGetValue(row.Id, out var code) ? ModelRefresh.ErrorText(code) : null;
        var summary = string.Join(" ", new[] { row.Summary, detected, failure }.Where(part => !string.IsNullOrEmpty(part)));
        return Kit.Row(look, row.Title, summary, value, controls, open ? Options(context, row) : null);
    }

    private static StackPanel Options(PageContext context, ProviderRow row)
    {
        var look = context.Look;
        var form = Kit.Stack(
            Kit.SavedField(look, "Base URL", row.BaseUrl, url => Apply(context, row.Id, new ProviderPatch(BaseUrl: url)), "https only; http is allowed for this computer. A new host removes the saved key."),
            Kit.SavedField(look, "Model", row.Model, model => Apply(context, row.Id, new ProviderPatch(Model: model)), row.Models.Count > 0 ? "Known: " + string.Join(", ", row.Models) : null));
        if (ProviderPresets.Find(row.Id)?.SupportsEffort == true)
        {
            var efforts = ProviderSettings.Efforts;
            var selected = Math.Max(0, efforts.Select(e => e.Value).ToList().IndexOf(row.Effort ?? string.Empty));
            form.Children.Add(Kit.Line(
                Kit.Text("Effort", context.Look),
                Kit.Choice(look, "Effort", [.. efforts.Select(e => e.Label)], selected, i => Apply(context, row.Id, new ProviderPatch(Effort: efforts[i].Value)))));
        }

        if (row.KeyRequired && row.KeyName is { } name)
        {
            form.Children.Add(KeyRow(context, row.Title, name, row.Key));
        }

        form.Children.Add(Kit.Button(look, "Refresh models", () => context.Host.Bar.RefreshModels(row.Id), "Refresh models for " + row.Title));
        if (row.Removable)
        {
            form.Children.Add(Kit.Button(look, "Remove provider", () => context.Run(() =>
            {
                SecretName? doomed = null;
                context.Host.Settings.Edit(c => doomed = ProviderSettings.Remove(row.Id, c));
                Drop(context, doomed);
                return Task.CompletedTask;
            }, SettingsChange.Sources), "Remove " + row.Title, ButtonKind.Danger));
        }

        return form;
    }

    // Saves the patch; a key bound to the old host is deleted once the config is saved. A provider switched on that needs no key has its
    // models read at once; a keyed one waits for its key. Switching one on or off changes whether Ask is offered.
    private static void Apply(PageContext context, string id, ProviderPatch patch) => context.Run(() =>
    {
        SecretName? doomed = null;
        context.Host.Settings.Edit(c => doomed = ProviderSettings.Apply(patch, id, c));
        Drop(context, doomed);
        if (patch.Enabled == true && ProviderPresets.Find(id) is { KeyRequired: false })
        {
            context.Host.Bar.RefreshModels(id);
        }

        return Task.CompletedTask;
    }, SettingsChange.Sources);

    private static void Drop(PageContext context, SecretName? doomed)
    {
        if (doomed is not null && context.Host.Bar.Vault is { } vault && vault.Info(doomed).Present)
        {
            SecretSettings.Delete(doomed, vault);
        }
    }
}
