using System.Buffers;

namespace Flick;

/// <summary>A field the Integrations page edits.</summary>
internal enum IntegrationField
{
    /// <summary><c>[integrations.obsidian] vault</c>.</summary>
    ObsidianVault,

    /// <summary><c>[integrations.obsidian] daily_folder</c>.</summary>
    ObsidianDailyFolder,

    /// <summary><c>[integrations.obsidian] daily_note_format</c>.</summary>
    ObsidianDailyFormat,

    /// <summary><c>[integrations] markdown_file</c>.</summary>
    MarkdownFile,

    /// <summary><c>[integrations.notion] database_id</c>.</summary>
    NotionDatabase,

    /// <summary><c>[integrations.spotify] client_id</c>.</summary>
    SpotifyClientId,
}

/// <summary>
/// The integration edits of <c>commands/integrations.rs</c>: the Spotify client id, the YouTube switch, the quick-capture targets and the webhooks. Secrets
/// (the Notion token, webhook URLs, the YouTube key) are saved through <see cref="SecretSettings"/>, never here; the Spotify refresh token only by the sign-in.
/// </summary>
internal static class IntegrationSettings
{
    // Characters a daily note file name format may not hold (Windows' list, so a vault synced to Windows still works).
    private static readonly SearchValues<char> NotInFileNames = SearchValues.Create("<>:\"/|?*");

    /// <summary>Where the Notion token is saved.</summary>
    public static SecretName? NotionSecret => SecretName.Integration("notion", CaptureNet.NotionHost);

    /// <summary>Where a webhook's URL is saved: <c>integration.webhook.&lt;name&gt;@&lt;host&gt;</c>.</summary>
    public static SecretName? WebhookSecret(WebhookConfig hook) => SecretName.Integration("webhook." + hook.Name, hook.Host);

    /// <summary>The host an <c>integration.&lt;id&gt;</c> secret must be bound to; null when none is.</summary>
    public static string? BoundHost(AppConfig config, string id)
    {
        if (id == "notion")
        {
            return CaptureNet.NotionHost;
        }

        // The Spotify refresh token (spotify.refresh) is deliberately absent: only the sign-in writes it.
        if (id == "youtube")
        {
            return SpotifyApi.YoutubeHost;
        }

        if (!id.StartsWith("webhook.", StringComparison.Ordinal))
        {
            return null;
        }

        var name = id["webhook.".Length..];
        return config.Integrations.Webhooks.Find(hook => hook.Name == name) is { Host.Length: > 0 } found ? found.Host : null;
    }

    /// <summary>Adds a webhook, off until its URL is stored and it is switched on.</summary>
    public static void AddWebhook(string name, string host, AppConfig config)
    {
        if (name.Length > 32 || !Slug(name, "-_"))
        {
            throw FeatureException.Other("use 1 to 32 of a-z, 0-9, - and _");
        }

        if (config.Integrations.Webhooks.Exists(hook => hook.Name == name))
        {
            throw FeatureException.Other("a webhook with that name exists");
        }

        if (host.Length > 253 || !Slug(host, ".-") || host.EndsWith('.'))
        {
            throw FeatureException.Other("enter the host only, for example hooks.example.com");
        }

        config.Integrations.Webhooks.Add(new WebhookConfig { Name = name, Host = host });
    }

    /// <summary>Removes a webhook. Returns where its URL was saved, to delete once the config is saved.</summary>
    public static SecretName? RemoveWebhook(string name, AppConfig config)
    {
        var hook = Hook(name, config);
        config.Integrations.Webhooks.Remove(hook);
        return WebhookSecret(hook);
    }

    /// <summary>Switches a webhook on or off.</summary>
    public static void SetWebhook(string name, bool enabled, AppConfig config) => Hook(name, config).Enabled = enabled;

    /// <summary>
    /// Sets one field after checking it as Windows does. <paramref name="isFolder"/> answers whether a path is an existing
    /// folder (the file system in the app, a fake in tests).
    /// </summary>
    public static void Set(IntegrationField field, string raw, AppConfig config, Func<string, bool> isFolder)
    {
        var value = raw.Trim();
        var integrations = config.Integrations;
        switch (field)
        {
            case IntegrationField.ObsidianVault:
                if (value.Length > 0 && !isFolder(value))
                {
                    throw FeatureException.Other("that folder does not exist");
                }

                integrations.Obsidian.Vault = value;
                break;
            case IntegrationField.ObsidianDailyFolder:
                if (value.StartsWith('/') || value.Split('/').Any(part => part is "." or ".."))
                {
                    throw FeatureException.Other("use a folder path inside the vault");
                }

                integrations.Obsidian.DailyFolder = value;
                break;
            case IntegrationField.ObsidianDailyFormat:
                if (value.Length is 0 or > 64 || value.IndexOfAny(NotInFileNames) >= 0)
                {
                    throw FeatureException.Other("not a valid file name format");
                }

                integrations.Obsidian.DailyNoteFormat = value;
                break;
            case IntegrationField.MarkdownFile:
                if (value.Length > 0 && (value.EndsWith('/') || isFolder(value)))
                {
                    throw FeatureException.Other("choose a file, not a folder");
                }

                if (value.Length > 0 && !isFolder(Path.GetDirectoryName(value) ?? string.Empty))
                {
                    throw FeatureException.Other("the file's folder does not exist");
                }

                integrations.MarkdownFile = value;
                break;
            case IntegrationField.SpotifyClientId:
                if (value.Length > 64 || !value.All(char.IsAsciiLetterOrDigit))
                {
                    throw FeatureException.Other("a Spotify client id is letters and digits");
                }

                integrations.Spotify.ClientId = value;
                break;
            default:
                var hex = value.Replace("-", string.Empty, StringComparison.Ordinal);
                if (value.Length > 0 && (hex.Length != 32 || !value.All(c => c == '-' || char.IsAsciiHexDigit(c))))
                {
                    throw FeatureException.Other("a Notion database id is 32 hex characters");
                }

                integrations.Notion.DatabaseId = value;
                break;
        }
    }

    private static WebhookConfig Hook(string name, AppConfig config) =>
        config.Integrations.Webhooks.Find(hook => hook.Name == name) ?? throw FeatureException.Other("no such webhook");

    private static bool Slug(string text, string extra) =>
        text.Length > 0 && (char.IsAsciiLetterLower(text[0]) || char.IsAsciiDigit(text[0]))
        && text.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || extra.Contains(c, StringComparison.Ordinal));
}
