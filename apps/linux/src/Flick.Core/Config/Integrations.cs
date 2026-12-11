using Flick.Toml;
using Tomlyn.Model;

namespace Flick;

/// <summary><c>[integrations.spotify]</c>.</summary>
internal sealed class SpotifyConfig
{
    private TomlTable raw = new();

    /// <summary>Public PKCE client id.</summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>Loopback redirect port.</summary>
    public ushort RedirectPort { get; set; } = 43919;

    internal static SpotifyConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        ClientId = reader.String("client_id", string.Empty),
        RedirectPort = reader.UInt16("redirect_port", 43919),
    };

    internal TomlTable ToTable()
    {
        raw["client_id"] = ClientId;
        raw["redirect_port"] = (long)RedirectPort;
        return raw;
    }
}

/// <summary><c>[integrations.obsidian]</c>.</summary>
internal sealed class ObsidianConfig
{
    private TomlTable raw = new();

    /// <summary>Vault path.</summary>
    public string Vault { get; set; } = string.Empty;

    /// <summary>Daily note file name format.</summary>
    public string DailyNoteFormat { get; set; } = "YYYY-MM-DD";

    /// <summary>Daily note folder.</summary>
    public string DailyFolder { get; set; } = string.Empty;

    internal static ObsidianConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        Vault = reader.String("vault", string.Empty),
        DailyNoteFormat = reader.String("daily_note_format", "YYYY-MM-DD"),
        DailyFolder = reader.String("daily_folder", string.Empty),
    };

    internal TomlTable ToTable()
    {
        raw["vault"] = Vault;
        raw["daily_note_format"] = DailyNoteFormat;
        raw["daily_folder"] = DailyFolder;
        return raw;
    }
}

/// <summary><c>[integrations.youtube]</c>.</summary>
internal sealed class YoutubeConfig
{
    private TomlTable raw = new();

    /// <summary>Use the YouTube API.</summary>
    public bool UseApi { get; set; }

    internal static YoutubeConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        UseApi = reader.Bool("use_api", false),
    };

    internal TomlTable ToTable()
    {
        raw["use_api"] = UseApi;
        return raw;
    }
}

/// <summary><c>[integrations.notion]</c>.</summary>
internal sealed class NotionConfig
{
    private TomlTable raw = new();

    /// <summary>Database id.</summary>
    public string DatabaseId { get; set; } = string.Empty;

    internal static NotionConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        DatabaseId = reader.String("database_id", string.Empty),
    };

    internal TomlTable ToTable()
    {
        raw["database_id"] = DatabaseId;
        return raw;
    }
}

/// <summary><c>[[integrations.webhooks]]</c>. The URL itself lives in the keyring; only its host is here.</summary>
internal sealed class WebhookConfig
{
    private TomlTable raw = new();

    /// <summary>Display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Enabled flag.</summary>
    public bool Enabled { get; set; }

    /// <summary>Host of the secret URL; the secret is bound to it (not secret itself).</summary>
    public string Host { get; set; } = string.Empty;

    internal static WebhookConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        Name = reader.String("name", string.Empty),
        Enabled = reader.Bool("enabled", false),
        Host = reader.String("host", string.Empty),
    };

    internal TomlTable ToTable()
    {
        raw["name"] = Name;
        raw["enabled"] = Enabled;
        raw["host"] = Host;
        return raw;
    }
}

/// <summary><c>[integrations]</c>: third-party integrations. No secrets.</summary>
internal sealed class IntegrationsConfig
{
    private TomlTable raw = new();

    /// <summary>Spotify.</summary>
    public SpotifyConfig Spotify { get; set; } = new();

    /// <summary>YouTube.</summary>
    public YoutubeConfig Youtube { get; set; } = new();

    /// <summary>Obsidian.</summary>
    public ObsidianConfig Obsidian { get; set; } = new();

    /// <summary>Notion.</summary>
    public NotionConfig Notion { get; set; } = new();

    /// <summary>Webhooks.</summary>
    public List<WebhookConfig> Webhooks { get; set; } = [];

    /// <summary>Markdown capture file (empty when unset).</summary>
    public string MarkdownFile { get; set; } = string.Empty;

    internal static IntegrationsConfig From(TomlReader reader)
    {
        return new IntegrationsConfig
        {
            raw = reader.Source,
            Spotify = SpotifyConfig.From(reader.Sub("spotify")),
            Youtube = YoutubeConfig.From(reader.Sub("youtube")),
            Obsidian = ObsidianConfig.From(reader.Sub("obsidian")),
            Notion = NotionConfig.From(reader.Sub("notion")),
            Webhooks = [.. (reader.Tables("webhooks") ?? []).Select(WebhookConfig.From)],
            MarkdownFile = reader.String("markdown_file", string.Empty),
        };
    }

    internal TomlTable ToTable()
    {
        raw["spotify"] = Spotify.ToTable();
        raw["youtube"] = Youtube.ToTable();
        raw["obsidian"] = Obsidian.ToTable();
        raw["notion"] = Notion.ToTable();
        var webhooks = new TomlTableArray();
        foreach (var webhook in Webhooks)
        {
            webhooks.Add(webhook.ToTable());
        }

        // Tomlyn writes nothing for an empty table array; Windows writes `webhooks = []`, so match it.
        raw["webhooks"] = webhooks.Count == 0 ? new TomlArray() : webhooks;
        raw["markdown_file"] = MarkdownFile;
        return raw;
    }
}

/// <summary><c>[apps]</c>: installed-app and program search.</summary>
internal sealed class AppsConfig
{
    private TomlTable raw = new();

    /// <summary>Scan every fixed drive for launchable files (Windows only; kept for compatibility).</summary>
    public bool ScanPrograms { get; set; } = true;

    /// <summary>
    /// Folders excluded from the programs scan (entry forms: see <see cref="SkipRules"/>). Absent in a file means
    /// <see cref="SkipRules.Defaults"/>; an empty list means nothing is excluded.
    /// </summary>
    public List<string> Skip { get; set; } = [.. SkipRules.Defaults];

    internal static AppsConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        ScanPrograms = reader.Bool("scan_programs", true),
        Skip = reader.Strings("skip") is { } skip ? SkipRules.Sanitize(skip) : [.. SkipRules.Defaults],
    };

    internal TomlTable ToTable()
    {
        raw["scan_programs"] = ScanPrograms;
        raw["skip"] = TomlWrite.Strings(Skip);
        return raw;
    }
}
