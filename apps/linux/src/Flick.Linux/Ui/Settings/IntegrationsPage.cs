using Avalonia.Controls;
using Flick.Platform;

namespace Flick.Ui.Settings;

/// <summary>
/// Integrations (<c>Integrations.tsx</c>): Spotify and YouTube for the media rows, and where quick capture writes: Obsidian, a Markdown
/// file, Notion with its token, and webhooks with their URLs. Tokens, keys and webhook URLs are secrets: entered once, kept in the
/// keyring, never shown. The Spotify refresh token is written only by the sign-in.
/// </summary>
internal static class IntegrationsPage
{
    private static readonly Launcher Browser = new();

    // True while the sign-in waits for the browser, so the button says so.
    private static bool connecting;

    /// <summary>The page's parts.</summary>
    public static List<Control> Build(PageContext context)
    {
        var look = context.Look;
        var integrations = context.Config.Integrations;
        List<Control> parts =
        [
            Kit.Header(look, SettingsPage.Integrations, "Integrations", "Nothing here is required. Each integration uses your own account and credentials, which are stored in your keyring and sent only to their own host."),
            Kit.Section(look, "Media", null,
            [
                Spotify(context),
                Secret(context, "YouTube API key", "YouTube", SpotifyApi.YoutubeSecret),
                Kit.Row(look, "YouTube", "Optional. Add your own YouTube API key, then switch on the API.", controls:
                [
                    Kit.Switch(look, "Use the YouTube API", integrations.Youtube.UseApi, on => context.Edit(c => c.Integrations.Youtube.UseApi = on)),
                ]),
            ]),
            Kit.Section(look, "Obsidian", "Notes go to today's daily note in your vault.",
            [
                Kit.Row(look, "Vault", null, body: Kit.Stack(
                    Field(context, "Vault folder", integrations.Obsidian.Vault, IntegrationField.ObsidianVault, "The folder that holds .obsidian."),
                    Field(context, "Daily notes folder", integrations.Obsidian.DailyFolder, IntegrationField.ObsidianDailyFolder, "Inside the vault; empty for its root."),
                    Field(context, "Daily note name", integrations.Obsidian.DailyNoteFormat, IntegrationField.ObsidianDailyFormat, "A date format such as YYYY-MM-DD."))),
            ]),
            Kit.Section(look, "Markdown file", null,
            [
                Kit.Row(look, "File", null, body: Field(context, "Markdown file", integrations.MarkdownFile, IntegrationField.MarkdownFile, "Notes are appended to this file.")),
            ]),
            Kit.Section(look, "Notion", "Notes become pages in one database.",
            [
                Kit.Row(look, "Database", null, body: Field(context, "Database id", integrations.Notion.DatabaseId, IntegrationField.NotionDatabase, "The 32-character id in the database's link.")),
                Secret(context, "Notion token", "Notion", IntegrationSettings.NotionSecret),
            ]),
            Kit.Section(look, "Webhooks", "Notes are posted as JSON to a URL you store as a secret, bound to its host.", Webhooks(context)),
        ];
        if (context.Data.Keyring != KeyringState.Ready)
        {
            parts.Insert(1, Kit.Alert(ProvidersPage.KeyringNote(context.Data.Keyring), look));
        }

        return parts;
    }

    private static Control Field(PageContext context, string label, string value, IntegrationField field, string help) =>
        Kit.SavedField(context.Look, label, value, raw => context.Edit(c => IntegrationSettings.Set(field, raw, c, Directory.Exists)), help);

    private static bool Stored(PageContext context, SecretName name) => context.Data.Secrets.TryGetValue(name.Full, out var present) && present;

    // Spotify: the three setup steps, the Client ID, and Connect or Disconnect (Spotify in Integrations.tsx).
    private static Control Spotify(PageContext context)
    {
        var look = context.Look;
        var connected = Stored(context, SpotifyApi.RefreshSecret);
        var clientId = context.Config.Integrations.Spotify.ClientId;
        var waiting = Volatile.Read(ref connecting);
        var button = connected
            ? Kit.Button(look, "Disconnect", () => context.Run(() => Disconnect(context)), "Disconnect Spotify")
            : Kit.Button(look, waiting ? "Waiting for the browser…" : "Connect", () => Connect(context), "Connect Spotify", ButtonKind.Primary, clientId.Length > 0 && !waiting && context.Data.Keyring == KeyringState.Ready);
        var steps = Kit.Stack(
            Kit.Caption("1. Open the Spotify developer dashboard and create an app.", look),
            Kit.Line(Kit.Caption("2. Add this redirect URI:", look), Kit.Mono(SpotifyApi.Redirect(context.Config.Integrations.Spotify.RedirectPort), look)),
            Kit.Caption("3. Copy the app's Client ID and paste it below.", look),
            Kit.SavedField(look, "Spotify Client ID", clientId, raw => SaveClientId(context, raw)));
        return Kit.Row(look, "Spotify", "Playing, queueing and moving playback need Spotify Premium.", connected ? Kit.Caption("Connected", look) : null, [button], steps);
    }

    // The sign-in runs in the media feature, so nothing reaches Spotify while Media controls is off.
    private static void Connect(PageContext context)
    {
        if (context.Host.Bar.Features.Get("media") is not MediaFeature { Spotify: { } api })
        {
            context.Fail("Turn on Media controls first.");
            return;
        }

        Volatile.Write(ref connecting, true);
        context.Refresh();
        context.Run(async () =>
        {
            try
            {
                await api.Connect(url => Browser.Start(["xdg-open", url.AbsoluteUri], null), CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                Volatile.Write(ref connecting, false);
            }
        });
    }

    private static async Task Disconnect(PageContext context)
    {
        if (context.Host.Bar.Features.Get("media") is MediaFeature { Spotify: { } api })
        {
            await api.Disconnect(CancellationToken.None).ConfigureAwait(false);
        }
        else if (context.Host.Bar.Vault is { } vault)
        {
            SecretSettings.Delete(SpotifyApi.RefreshSecret, vault);
        }
    }

    // A new Client ID makes the stored sign-in useless (it belongs to the old one), so it is dropped, as on Windows.
    private static void SaveClientId(PageContext context, string raw)
    {
        var old = context.Config.Integrations.Spotify.ClientId;
        context.Edit(c => IntegrationSettings.Set(IntegrationField.SpotifyClientId, raw, c, Directory.Exists));
        if (old.Length > 0 && context.Host.Settings.Box.Current.Integrations.Spotify.ClientId != old && Stored(context, SpotifyApi.RefreshSecret))
        {
            context.Run(() => Disconnect(context));
        }
    }

    // A secret's row: whether it is stored, with Add or Replace and Remove. Never the value.
    private static Control Secret(PageContext context, string label, string title, SecretName? name)
    {
        var look = context.Look;
        if (name is null)
        {
            return Kit.Row(look, label, "Set the host first.");
        }

        var present = context.Data.Secrets.TryGetValue(name.Full, out var stored) && stored;
        List<Control> controls =
        [
            Kit.Button(look, present ? "Replace" : "Add", () => KeyEntryDialog.Show(context, title, name, present), (present ? "Replace " : "Add ") + label, enabled: context.Data.Keyring == KeyringState.Ready),
        ];
        if (present && context.Host.Bar.Vault is { } vault)
        {
            controls.Add(Kit.Button(look, "Remove", () => context.Run(() =>
            {
                SecretSettings.Delete(name, vault);
                return Task.CompletedTask;
            }), "Remove " + label, ButtonKind.Danger));
        }

        return Kit.Row(look, label, KeyDialog.KeyHelp(name.Host), Kit.Pill(look, present, present ? "Saved" : "Not set"), controls);
    }

    private static List<Control> Webhooks(PageContext context)
    {
        var look = context.Look;
        List<Control> rows = [];
        foreach (var hook in context.Config.Integrations.Webhooks)
        {
            var name = hook.Name;
            rows.Add(Kit.Row(look, name, hook.Host, controls:
            [
                Kit.Button(look, "Remove", () => context.Run(() =>
                {
                    SecretName? doomed = null;
                    context.Host.Settings.Edit(c => doomed = IntegrationSettings.RemoveWebhook(name, c));
                    if (doomed is not null && context.Host.Bar.Vault is { } vault && vault.Info(doomed).Present)
                    {
                        SecretSettings.Delete(doomed, vault);
                    }

                    return Task.CompletedTask;
                }), "Remove webhook " + name, ButtonKind.Danger),
                Kit.Switch(look, "Webhook " + name, hook.Enabled, on => context.Edit(c => IntegrationSettings.SetWebhook(name, on, c))),
            ]));
            rows.Add(Secret(context, "URL for " + name, name, IntegrationSettings.WebhookSecret(hook)));
        }

        var newName = Kit.Field(look, string.Empty, "Webhook name", "ops", mono: true, width: Kit.FieldWidth / 2);
        var newHost = Kit.Field(look, string.Empty, "Webhook host", "hooks.example.com", mono: true);
        rows.Add(Kit.Row(look, "Add a webhook", "A name, and the host its URL will point at.", controls:
        [
            newName,
            newHost,
            Kit.Button(look, "Add", () => context.Edit(c => IntegrationSettings.AddWebhook(newName.Text ?? string.Empty, newHost.Text ?? string.Empty, c)), "Add webhook"),
        ]));
        return rows;
    }
}
